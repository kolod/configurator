using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Xunit;
using Request = Configurator.Core.Communication.LineRequest;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>The part at the line, which runs in the main program or in the router ("Passing on" in contracts/router-exchange.md).</summary>
    public class SerialLineTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(500);

        private readonly SimulatedDevice _device = new SimulatedDevice(DriveFixtures.Settings);

        public SerialLineTests()
        {
            for (var i = 0; i < 200; i++)
                _device.Registers[i] = (ushort)(1000 + i);
        }

        private int Address => _device.Connection.Address;

        private SerialLine Open() => new SerialLine(_device.Open("COM1", _device.Connection), _device.Clock, _device.Connection);

        private static Request Pass(byte[] frame, EchoMode echo = EchoMode.None, double pauseMs = 0, TimeSpan? validUntil = null) =>
            new Request(frame, echo, Timeout, Milliseconds.ToTime(pauseMs), ModbusFrame.GetAnswerLength(frame), validUntil);

        private Request Read(int register, EchoMode echo = EchoMode.None, double pauseMs = 0, int count = 1, TimeSpan? validUntil = null) =>
            Pass(ModbusFrame.Read(Address, 3, register, count), echo, pauseMs, validUntil);

        private static LineResult Exchange(ILine line, Request request, bool isWithdrawn = false) => line.Exchange(request, new CancellationToken(isWithdrawn));

        private byte[] Answer(int value) => SimulatedDevice.Seal(new byte[] { (byte)Address, 3, 2, (byte)(value >> 8), (byte)value });

        [Fact]
        public void PassesTheFrameAndTheAnswerOnUnchanged()
        {
            var request = Read(1);
            var result = Exchange(Open(), request);
            Assert.Equal(LineStatus.Done, result.Status);
            Assert.Equal(request.Frame, Assert.Single(_device.Requests).Frame);
            Assert.Equal(Answer(1001), result.Received);
            Assert.Empty(result.Late);
            Assert.Null(result.Failure);
        }

        [Theory]
        [InlineData(38400, 0, 1.75)]
        [InlineData(9600, 0, 4.01)]
        [InlineData(9600, 50, 50)]
        public void KeepsTheSilentIntervalAndThePause(int baudRate, int pauseMs, double expectedMs)
        {
            _device.Connection = new ModbusRtuConnection(baudRate, new SerialFrame('N', 1), 1);
            _device.AnswerMs = 0;
            var line = Open();
            Exchange(line, Read(1, pauseMs: pauseMs));
            var end = _device.Clock.Elapsed;
            Exchange(line, Read(2, pauseMs: pauseMs));
            Assert.InRange((_device.Requests[1].Time - end).TotalMilliseconds, expectedMs - 0.01, expectedMs + 0.1);
        }

        [Fact]
        public void NothingIsRepeated()
        {
            _device.GetFault = (n, r) => Fault.Silent;
            var result = Exchange(Open(), Read(1));
            Assert.Equal((LineStatus.Done, 0), (result.Status, result.Received.Length));
            Assert.Single(_device.Requests);
            Assert.InRange(_device.Clock.Elapsed.TotalMilliseconds, 500, 560);
        }

        [Fact]
        public void ACompleteAnswerIsNoticedAtOnce()
        {
            Exchange(Open(), Read(1));
            Assert.InRange(_device.Clock.Elapsed.TotalMilliseconds, 5, 60);
            var before = _device.Clock.Elapsed;
            Exchange(Open(), Read(9999));
            Assert.InRange((_device.Clock.Elapsed - before).TotalMilliseconds, 5, 60);
        }

        /// <summary>The router does not know the description: functions that this program does not use are passed on too.</summary>
        [Theory]
        [InlineData("01 04 00 01 00 01", "01 04 02 12 34")]
        [InlineData("01 01 00 01 00 03", "01 01 01 05")]
        [InlineData("01 05 00 01 FF 00", "01 05 00 01 FF 00")]
        [InlineData("01 10 00 01 00 01 02 12 34", "01 10 00 01 00 01")]
        [InlineData("01 10 00 01 00 01 02 12 34", "01 90 03")]
        public void AnswersOfOtherFunctionsAreNoticedAtOnce(string request, string answer)
        {
            var bytes = SimulatedDevice.Seal(Bytes(answer));
            _device.GetFault = (n, r) => new Fault { Change = a => bytes };
            _device.Connection = new ModbusRtuConnection(9600, new SerialFrame('E', 1), 1);
            var result = Exchange(Open(), new Request(SimulatedDevice.Seal(Bytes(request)), EchoMode.None, Timeout, TimeSpan.Zero, 0));
            Assert.Equal(bytes, result.Received);
            Assert.InRange(_device.Clock.Elapsed.TotalMilliseconds, 5, 100);
        }

        private static IEnumerable<byte> Bytes(string text) => text.Split(' ').Select(b => Convert.ToByte(b, 16));

        [Fact]
        public void LongAnswerAtALowSpeedHasTimeToArrive()
        {
            _device.Connection = new ModbusRtuConnection(300, new SerialFrame('E', 1), 1);
            Assert.Equal(205, Exchange(Open(), Read(0, count: 100)).Received.Length);
        }

        [Fact]
        public void AnEchoOfTheAdapterIsNotTheAnswer()
        {
            _device.HasEcho = true;
            foreach (var echo in new[] { EchoMode.Unknown, EchoMode.Echo })
            {
                var request = Read(1, echo);
                Assert.Equal(request.Frame.Concat(Answer(1001)), Exchange(Open(), request).Received);
            }

            // The answer to a write equals the request.
            var write = Pass(ModbusFrame.Write(Address, 5, 7), EchoMode.Echo);
            Assert.Equal(write.Frame.Concat(write.Frame), Exchange(Open(), write).Received);
            _device.GetFault = (n, r) => Fault.Silent;
            var before = _device.Clock.Elapsed;
            Assert.Equal(write.Frame, Exchange(Open(), write).Received);
            Assert.True(_device.Clock.Elapsed - before >= Timeout);
        }

        [Fact]
        public void ALateAnswerIsTakenAwayBeforeAnotherRequest()
        {
            _device.GetFault = (n, r) => n == 1 ? new Fault { DelayMs = 700 } : null;
            var line = Open();
            Assert.Empty(Exchange(line, Read(1)).Received);
            var result = Exchange(line, Read(2));
            Assert.Equal(Answer(1001), result.Late);
            Assert.Equal(Answer(1002), result.Received);
        }

        [Fact]
        public void TheSameReadDoesNotWaitForALateAnswer()
        {
            _device.GetFault = (n, r) => n == 1 ? Fault.Silent : null;
            var line = Open();
            Exchange(line, Read(1));
            var before = _device.Clock.Elapsed;
            Assert.Equal(Answer(1001), Exchange(line, Read(1)).Received);
            Assert.True(_device.Clock.Elapsed - before < Timeout);
        }

        /// <summary>A late answer names its address; otherwise a search would take twice as long.</summary>
        [Fact]
        public void AnotherAddressDoesNotWaitForALateAnswer()
        {
            var line = Open();
            for (var address = 100; address < 110; address++)
                Exchange(line, Pass(ModbusFrame.Read(address, 3, 1, 1)));
            Assert.InRange(_device.Clock.Elapsed.TotalMilliseconds, 5000, 5700);
            // But when it is asked again, its answer may still be on the way.
            Exchange(line, Pass(ModbusFrame.Read(100, 3, 2, 1)));
            Assert.InRange(_device.Clock.Elapsed.TotalMilliseconds, 6000, 6700);
        }

        [Fact]
        public void ALateRequestIsNotSent()
        {
            var line = Open();
            _device.Clock.Wait(TimeSpan.FromSeconds(1));
            Assert.Equal(LineStatus.TooLate, Exchange(line, Read(1, validUntil: TimeSpan.FromMilliseconds(999))).Status);
            Assert.Empty(_device.Requests);
            Assert.Equal(LineStatus.Done, Exchange(line, Read(1, validUntil: TimeSpan.FromMilliseconds(1100))).Status);
        }

        [Theory]
        [InlineData(true, 0)]
        [InlineData(false, 300)]
        public void TimeThatPassesBeforeSendingCounts(bool isUnanswered, int pauseMs)
        {
            var line = Open();
            if (isUnanswered)
                _device.GetFault = (n, r) => Fault.Silent;
            Exchange(line, Read(1));
            var result = Exchange(line, Read(2, pauseMs: pauseMs, validUntil: _device.Clock.Elapsed + TimeSpan.FromMilliseconds(200)));
            Assert.Equal((LineStatus.TooLate, (TimeSpan?)null), (result.Status, result.SentAt));
            Assert.Single(_device.Requests);
        }

        [Fact]
        public void AWithdrawnRequestIsNotSent()
        {
            var line = Open();
            Assert.Equal(LineStatus.Withdrawn, Exchange(line, Read(1), true).Status);
            Assert.Empty(_device.Requests);
        }

        [Fact]
        public void ARequestOnTheLineIsFinished()
        {
            using (var source = new CancellationTokenSource())
            {
                _device.OnRequest = n => source.Cancel();
                Assert.Equal(Answer(1001), Open().Exchange(Read(1), source.Token).Received);
            }
        }

        [Fact]
        public void AnUnpluggedAdapterIsAFailure()
        {
            _device.RemovedAfter = 1;
            var result = Exchange(Open(), Read(1));
            Assert.Equal((LineStatus.PortFailed, PortFailureKind.Removed), (result.Status, result.Failure.Kind));
            Assert.NotNull(result.SentAt);
            result = Exchange(new SerialLine(new BrokenChannel(), _device.Clock, _device.Connection), Read(1));
            Assert.Equal((LineStatus.PortFailed, (TimeSpan?)null), (result.Status, result.SentAt));
        }

        [Fact]
        public void OtherSettingsForgetWhatWasBefore()
        {
            _device.GetFault = (n, r) => Fault.Silent;
            var line = Open();
            Exchange(line, Read(1));
            line.Configure(_device.Connection);
            var before = _device.Clock.Elapsed;
            Exchange(line, Read(2));
            Assert.InRange((_device.Clock.Elapsed - before).TotalMilliseconds, 500, 560);
        }

        /// <summary>See "LineRequest" in data-model.md.</summary>
        [Fact]
        public void OnlyFramesForOneDeviceAreAccepted()
        {
            foreach (var frame in new[]
            {
                new byte[0], new byte[] { 1, 3, 4 }, new byte[] { 1, 3, 0, 1, 0, 1, 0, 0 }, SimulatedDevice.Seal(new byte[] { 0, 6, 0, 1, 0, 1 }),
                SimulatedDevice.Seal(new byte[] { 248, 6, 0, 1, 0, 1 }), SimulatedDevice.Seal(new byte[255].Select(b => (byte)1))
            })
                Assert.Throws<ArgumentException>(() => new Request(frame, EchoMode.None, Timeout, TimeSpan.Zero, 0));
            Pass(SimulatedDevice.Seal(new byte[] { 247, 7 }));
            Pass(SimulatedDevice.Seal(new byte[254].Select(b => (byte)1)));
        }

        private sealed class BrokenChannel : IByteChannel
        {
            public void Write(byte[] data) => throw new PortException(PortFailure.FromUse(22));
            public int Read(byte[] buffer) => 0;
            public void Configure(SerialConnection settings) { }
            public void DiscardInput() { }
            public void Dispose() { }
        }
    }
}
