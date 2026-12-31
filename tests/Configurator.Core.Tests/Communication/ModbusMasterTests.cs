using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class ModbusMasterTests
    {
        private static readonly byte[] Request = ModbusFrame.Read(1, 3, 10, 1);

        private readonly SimulatedDevice _device = new SimulatedDevice(DriveFixtures.Settings);
        private readonly FrameRecord _frames = new FrameRecord();

        public ModbusMasterTests()
        {
            for (var i = 0; i < 100; i++)
                _device.Registers[i] = (ushort)(1000 + i);
        }

        private ModbusMaster Open(int pauseMs = 0, int repetitions = 2, int? errorRegister = null)
        {
            var text = DescriptionFixtures.DeviceText("relay.yaml").Replace("type: modbus-rtu",
                $"type: modbus-rtu\n    pauseMs: {pauseMs}\n    timeoutMs: 500" + (errorRegister == null ? "" : $"\n    errorAnswer: {{ register: {errorRegister} }}"));
            var settings = (ModbusRtuSettings)DescriptionFixtures.ReadText(text).Value.Interfaces[0].Settings;
            return new ModbusMaster(new SerialLine(_device.Open("COM1", _device.Connection), _device.Clock, _device.Connection), _device.Clock, _frames, _device.Connection, settings,
                new SessionOptions(null, repetitions));
        }

        private static ExchangeResult Read(ModbusMaster master, int register, CancellationToken token = default(CancellationToken)) =>
            master.Read(3, register, 1, false, token);

        private static void AssertValue(int expected, ExchangeResult result)
        {
            Assert.Equal(ExchangeKind.Success, result.Kind);
            Assert.Equal(expected, Assert.Single(result.Registers));
        }

        [Theory]
        [InlineData(38400, 0, 1.75)]
        [InlineData(9600, 0, 4.01)]
        [InlineData(9600, 50, 50)]
        public void KeepsTheSilentIntervalAndThePause(int baudRate, int pauseMs, double expectedMs)
        {
            _device.Connection = new ModbusRtuConnection(baudRate, new SerialFrame('N', 1), 1);
            _device.AnswerMs = 0;
            var master = Open(pauseMs);
            AssertValue(1001, Read(master, 1));
            var end = _device.Clock.Elapsed;
            AssertValue(1002, Read(master, 2));
            var pause = (_device.Requests[1].Time - end).TotalMilliseconds;
            Assert.InRange(pause, expectedMs - 0.01, expectedMs + 0.1);
        }

        [Fact]
        public void SilentReadIsRepeatedAndReportedAfterTheTimeouts()
        {
            _device.GetFault = (n, r) => Fault.Silent;
            Assert.Equal(ExchangeKind.NoAnswer, Read(Open(), 1).Kind);
            Assert.Equal(3, _device.Requests.Count);
            Assert.InRange(_device.Clock.Elapsed.TotalMilliseconds, 1500, 1700);
        }

        [Fact]
        public void ReadSucceedsWhenARepetitionIsAnswered()
        {
            _device.GetFault = (n, r) => n == 1 ? Fault.Silent : n == 2 ? new Fault { Change = a => a.Take(4).ToArray() } : null;
            AssertValue(1001, Read(Open(), 1));
            Assert.Equal(3, _device.Requests.Count);
        }

        [Fact]
        public void RefusalIsNotRepeated()
        {
            var result = Read(Open(), 500);
            Assert.Equal((ExchangeKind.Refused, 2), (result.Kind, result.Code));
            Assert.Single(_device.Requests);
        }

        [Fact]
        public void InvalidAnswerKeepsItsBytes()
        {
            _device.GetFault = (n, r) => new Fault { Change = a => a.Take(4).ToArray() };
            var result = Read(Open(repetitions: 0), 1);
            Assert.Equal(ExchangeKind.InvalidAnswer, result.Kind);
            Assert.Equal(new byte[] { 1, 3, 2, 3 }, result.Answer);
        }

        [Fact]
        public void SilentWriteIsSentExactlyOnce()
        {
            var master = Open();
            Read(master, 1);
            _device.GetFault = (n, r) => Fault.Silent;
            Assert.Equal(ExchangeKind.NoAnswer, master.Write(5, 7, false, CancellationToken.None).Kind);
            Assert.Single(_device.Writes);
        }

        [Fact]
        public void DamagedAnswerToAWriteIsNotRepeatedEither()
        {
            var master = Open();
            Read(master, 1);
            _device.GetFault = (n, r) => new Fault { Change = a => a.Reverse().ToArray() };
            Assert.Equal(ExchangeKind.InvalidAnswer, master.Write(5, 7, false, CancellationToken.None).Kind);
            Assert.Single(_device.Writes);
        }

        [Theory]
        [InlineData(400)]
        [InlineData(700)]
        [InlineData(1200)]
        [InlineData(1400)]
        [InlineData(1700)]
        public void LateAnswerIsNeverTakenForAnotherRegister(int delayMs)
        {
            var master = Open();
            for (var register = 1; register <= 20; register++)
            {
                // Every other register is answered late, and the next one not at all.
                _device.GetFault = (n, r) => r.Register % 2 == 0 ? Fault.Silent : new Fault { DelayMs = delayMs };
                var result = Read(master, register);
                if (result.Kind == ExchangeKind.Success)
                    AssertValue(1000 + register, result);
            }
        }

        [Fact]
        public void LateAnswerToAReadIsNotTakenAfterAWrite()
        {
            var master = Open(repetitions: 0);
            AssertValue(1001, Read(master, 1));
            _device.GetFault = (n, r) => n == 2 ? new Fault { DelayMs = 700 } : null;
            Assert.Equal(ExchangeKind.NoAnswer, Read(master, 2).Kind);
            Assert.Equal(ExchangeKind.Success, master.Write(3, 9, false, CancellationToken.None).Kind);
            AssertValue(9, Read(master, 3));
        }

        [Fact]
        public void EchoIsFoundAndRemoved()
        {
            _device.HasEcho = true;
            var master = Open();
            Assert.Equal(EchoMode.Unknown, master.Echo);
            AssertValue(1001, Read(master, 1));
            Assert.Equal(EchoMode.Echo, master.Echo);
            AssertValue(1002, Read(master, 2));
            Assert.Equal(ExchangeKind.Success, master.Write(3, 9, false, CancellationToken.None).Kind);
            AssertValue(9, Read(master, 3));
        }

        [Fact]
        public void EchoOfAWriteIsNotASuccess()
        {
            _device.HasEcho = true;
            var master = Open();
            Read(master, 1);
            _device.GetFault = (n, r) => Fault.Silent;
            Assert.Equal(ExchangeKind.NoAnswer, master.Write(3, 9, false, CancellationToken.None).Kind);
        }

        [Fact]
        public void EchoAloneIsNoAnswerAndDoesNotDecideTheMode()
        {
            _device.HasEcho = true;
            _device.GetFault = (n, r) => Fault.Silent;
            var master = Open();
            Assert.Equal(ExchangeKind.NoAnswer, Read(master, 1).Kind);
            Assert.Equal(EchoMode.Unknown, master.Echo);
        }

        [Fact]
        public void DamagedEchoDoesNotDecideTheMode()
        {
            var isFirst = true;
            _device.GetFault = (n, r) =>
            {
                var fault = isFirst ? new Fault { Before = Request.Select((b, i) => i == 4 ? (byte)0xFF : b).ToArray() } : null;
                isFirst = false;
                return fault;
            };
            var master = Open();
            AssertValue(1010, Read(master, 10));
            Assert.Equal(EchoMode.Unknown, master.Echo);
            AssertValue(1010, Read(master, 10));
            Assert.Equal(EchoMode.None, master.Echo);
        }

        [Fact]
        public void RefusalAlsoDecidesTheEchoMode()
        {
            var master = Open();
            Read(master, 500);
            Assert.Equal(EchoMode.None, master.Echo);
        }

        [Fact]
        public void NothingIsWrittenBeforeTheEchoModeIsKnown()
        {
            var master = Open();
            Assert.Throws<InvalidOperationException>(() => master.Write(3, 9, false, CancellationToken.None));
            _device.GetFault = (n, r) => Fault.Silent;
            Read(master, 1);
            Assert.Throws<InvalidOperationException>(() => master.Write(3, 9, false, CancellationToken.None));
            Assert.Empty(_device.Writes);
        }

        [Fact]
        public void NoiseBeforeTheAnswerIsSkipped()
        {
            _device.GetFault = (n, r) => new Fault { Before = new byte[] { 0, 0xFF } };
            var master = Open();
            AssertValue(1001, Read(master, 1));
            Assert.Equal(EchoMode.None, master.Echo);
        }

        [Fact]
        public void LongAnswerAtALowSpeedHasTimeToArrive()
        {
            _device.Connection = new ModbusRtuConnection(300, new SerialFrame('E', 1), 1);
            Assert.Equal(100, Open(repetitions: 0).Read(3, 0, 100, false, CancellationToken.None).Registers.Count);
        }

        [Fact]
        public void CancellationStopsBeforeTheNextAttempt()
        {
            using (var source = new CancellationTokenSource())
            {
                _device.GetFault = (n, r) =>
                {
                    source.Cancel();
                    return Fault.Silent;
                };
                Assert.Equal(ExchangeKind.Cancelled, Read(Open(), 1, source.Token).Kind);
                Assert.Single(_device.Requests);
            }
        }

        [Fact]
        public void CancelledWriteIsNotSent()
        {
            var master = Open();
            Read(master, 1);
            Assert.Equal(ExchangeKind.Cancelled, master.Write(3, 9, false, new CancellationToken(true)).Kind);
            Assert.Empty(_device.Writes);
        }

        [Fact]
        public void RemovalReleasesThePortAndStaysAnError()
        {
            _device.RemovedAfter = 2;
            var master = Open();
            AssertValue(1001, Read(master, 1));
            for (var i = 0; i < 2; i++)
            {
                var result = Read(master, 2);
                Assert.Equal((ExchangeKind.PortError, PortFailureKind.Removed), (result.Kind, result.PortFailure.Kind));
            }

            Assert.Equal(0, _device.OpenPorts);
            Assert.Equal(2, _device.Requests.Count);
        }

        [Fact]
        public void DescribedRefusalOfAReadIsRecognized()
        {
            _device.ErrorRegister = 0x8001;
            var result = Read(Open(errorRegister: 0x8001), 500);
            Assert.Equal((ExchangeKind.Refused, 6, true), (result.Kind, result.Code, result.IsDescribedCode));
        }

        [Fact]
        public void SecretValuesAreNotRecorded()
        {
            _device.Registers[7] = 0xABCD;
            var master = Open();
            master.Read(3, 7, 1, true, CancellationToken.None);
            master.Write(7, 0x9876, true, CancellationToken.None);
            Assert.Equal(new[] { "> 01 03 00 07 00 01 35 CB", "< 01 03 02 ** ** ** **", "> 01 06 00 07 ** ** ** **", "< 01 06 00 07 ** ** ** **" },
                _frames.GetFrames().Select(f => f.ToString()));
        }

        [Fact]
        public void LateSecretAnswersAreNotRecordedEither()
        {
            _device.Registers[7] = 0xABCD;
            _device.GetFault = (n, r) => r.Register == 7 ? new Fault { DelayMs = 700 } : null;
            var master = Open(repetitions: 0);
            var result = master.Read(3, 7, 1, true, CancellationToken.None);
            AssertValue(1001, Read(master, 1));
            Assert.Null(result.Answer);
            Assert.Contains(_frames.GetFrames(), f => !f.IsSent && f.Bytes.All(b => b == null));
            Assert.DoesNotContain(_frames.GetFrames(), f => f.Bytes.Contains((byte)0xAB) || f.Bytes.Contains((byte)0xCD));
        }

        /// <summary>Register 7 of one area is not register 7 of another, whatever arrives late.</summary>
        [Theory]
        [InlineData(3, 4)]
        [InlineData(4, 3)]
        [InlineData(1, 4)]
        [InlineData(4, 1)]
        public void ALateAnswerIsNotTakenForAnotherArea(int first, int second)
        {
            var values = SetAreas();
            _device.GetFault = (n, r) => n == 1 ? new Fault { DelayMs = 700 } : null;
            var master = Open(repetitions: 0);
            Assert.Equal(ExchangeKind.NoAnswer, master.Read(first, 7, 1, false, CancellationToken.None).Kind);
            AssertValue(values[second], master.Read(second, 7, 1, false, CancellationToken.None));
        }

        /// <summary>A repeated read may use the late answer to the first attempt, as with function 03.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(4)]
        public void EveryReadIsRepeatedAndSkipsAnEcho(int function)
        {
            var values = SetAreas();
            _device.HasEcho = true;
            _device.GetFault = (n, r) => n == 1 ? Fault.Silent : null;
            var master = Open();
            AssertValue(values[function], master.Read(function, 7, 1, false, CancellationToken.None));
            Assert.Equal((EchoMode.Echo, 2), (master.Echo, _device.Requests.Count));
            Assert.Empty(_device.Writes);
        }

        private Dictionary<int, int> SetAreas()
        {
            _device.Inputs[7] = 2007;
            _device.Coils[7] = true;
            return new Dictionary<int, int> { [1] = 1, [3] = 1007, [4] = 2007 };
        }

        [Fact]
        public void RecordKeepsTheNewestFrames()
        {
            var record = new FrameRecord();
            var added = 0;
            record.Added += (sender, frame) => added++;
            for (var i = 0; i < FrameRecord.MaxFrames + 5; i++)
                record.Add(DateTimeOffset.MinValue, true, new[] { (byte)i, (byte)(i >> 8) }, 2, 2);
            Assert.Equal(FrameRecord.MaxFrames, record.GetFrames().Count);
            Assert.Equal((byte?)5, record.GetFrames()[0].Bytes[0]);
            Assert.Equal(FrameRecord.MaxFrames + 5, added);
        }

        /// <summary>FR-013 of feature 004: the network was too slow, and the device was not asked at all. That is no silence, and nothing goes on.</summary>
        [Fact]
        public void ARequestThatWasTooLateForTheRouterIsALostConnection()
        {
            var line = new LateLine();
            var settings = (ModbusRtuSettings)DescriptionFixtures.ReadText(DescriptionFixtures.DeviceText("relay.yaml")).Value.Interfaces[0].Settings;
            var master = new ModbusMaster(line, _device.Clock, _frames, _device.Connection, settings, new SessionOptions(null, 2));
            foreach (var result in new[] { Read(master, 1), Read(master, 1) })
                Assert.Equal((ExchangeKind.PortError, PortFailureKind.ConnectionLost), (result.Kind, result.PortFailure.Kind));
            Assert.Equal((1, true), (line.Exchanges, line.IsDisposed));
            Assert.Empty(_frames.GetFrames());
        }

        /// <summary>A line of a router that a request always reaches too late.</summary>
        private sealed class LateLine : ILine
        {
            public int Exchanges { get; private set; }
            public bool IsDisposed { get; private set; }

            public LineResult Exchange(Configurator.Core.Communication.LineRequest request, CancellationToken token)
            {
                Exchanges++;
                return new LineResult(LineStatus.TooLate);
            }

            public void Configure(SerialConnection settings)
            {
            }

            public void Dispose() => IsDisposed = true;
        }
    }
}
