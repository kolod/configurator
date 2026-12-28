using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class DeviceFinderTests
    {
        private static readonly AdapterInfo Known = new AdapterInfo("COM12", "A10XYZ12", "0403", "6001");
        private static readonly AdapterInfo Other = new AdapterInfo("COM3", null, "1A86", "7523");

        private readonly SimulatedDevice _device = DriveFixtures.Create();
        private readonly Dictionary<string, PortFailure> _failures = new Dictionary<string, PortFailure>();
        private readonly List<string> _opened = new List<string>();
        private readonly List<OperationProgress> _progress = new List<OperationProgress>();
        private string _port = "COM12";
        private Action<OperationProgress> _onProgress = p => { };

        /// <summary>The device is on one port; the other ports have an adapter without a device.</summary>
        private IByteChannel Open(string port, ModbusRtuConnection settings)
        {
            _opened.Add(port);
            if (_failures.TryGetValue(port, out var failure))
                throw new PortException(failure);
            return port == _port ? _device.Open(port, settings) : new SimulatedDevice(_device.Connection, _device.Clock) { IsAbsent = true }.Open(port, settings);
        }

        private FindResult Find(ConnectionData saved, AdapterInfo[] adapters, DeviceDescription description = null, CancellationToken token = default(CancellationToken))
        {
            var result = DeviceFinder.Find(description ?? DriveFixtures.Drive, saved, adapters, null, new Recorder(this), token, Open, _device.Clock);
            Assert.Empty(_device.Writes);
            Assert.Equal(result.End == FindEnd.Found, result.Session != null);
            result.Session?.Dispose();
            Assert.Equal(0, _device.OpenPorts);
            return result;
        }

        private FindResult FindAt(int baudRate, char parity, int address)
        {
            _device.Connection = new ModbusRtuConnection(baudRate, new SerialFrame(parity, 1), address);
            return Find(null, new[] { Known });
        }

        private static ConnectionData Saved(ModbusRtuConnection settings) =>
            new ConnectionData(DriveFixtures.Drive.Interfaces[0], settings, new AdapterIdentity("A10XYZ12", "0403", "6001", "COM7"));

        [Fact]
        public void SavedConnectionIsFoundAtTheFirstAttempt()
        {
            _device.Connection = new ModbusRtuConnection(19200, new SerialFrame('E', 1), 17);
            var result = Find(Saved(_device.Connection), new[] { Other, Known });
            Assert.Equal((FindEnd.Found, 1, true), (result.End, result.AttemptCount, result.Session.Attempt.IsSaved));
            Assert.Equal(("COM12", "SN-0042"), (result.Session.Attempt.Adapter.Port, result.Session.Identity.Serial));
            Assert.Equal(new[] { "COM12" }, _opened);
        }

        [Fact]
        public void FactorySettingsAreFoundWithinFiveSeconds()
        {
            var result = FindAt(38400, 'N', 1);
            Assert.Equal((FindEnd.Found, 1), (result.End, result.AttemptCount));
            Assert.True(_device.Clock.Elapsed < TimeSpan.FromSeconds(5));

            // The saved connection does not answer: the next attempt is the search.
            result = Find(Saved(new ModbusRtuConnection(9600, new SerialFrame('N', 1), 5)), new[] { Known });
            Assert.Equal((FindEnd.Found, 2, false), (result.End, result.AttemptCount, result.Session.Attempt.IsSaved));
        }

        [Fact]
        public void OtherSettingsAreFoundInTheOrderOfTheDescription()
        {
            var result = FindAt(9600, 'E', 3);
            var expected = SearchPlan.GetAttempts(DriveFixtures.Drive, DriveFixtures.Drive.Interfaces[0]).ToList();
            var number = expected.FindIndex(s => s.Equals(_device.Connection)) + 1;
            Assert.Equal((FindEnd.Found, number, _device.Connection), (result.End, result.AttemptCount, result.Session.Attempt.Settings));
            Assert.Equal(expected.Take(number), _progress.Select(p => p.Attempt.Settings));
            Assert.Equal(Enumerable.Range(0, number), _progress.Select(p => p.Done));
            Assert.All(_progress, p => Assert.Equal((expected.Count, null), (p.Total, p.Item)));

            // One request for each attempt, always the same harmless read, and the port is opened once.
            var requests = _device.Requests.Take(number).ToList();
            Assert.Equal(expected.Take(number).Select(s => ((ModbusRtuConnection)s).Address), requests.Select(r => (int)r.Frame[0]));
            Assert.All(requests, r => Assert.Equal((3, 0xF000, 1), (r.Function, r.Register, r.Value)));
            Assert.Single(_opened);
        }

        [Fact]
        public void OnlyIdentificationItemsAreRead()
        {
            FindAt(9600, 'N', 2);
            Assert.All(_device.Requests, r => Assert.True(r.Function == 3 && r.Register >= 0xF000 && r.Register + r.Value <= 0xF007));
        }

        [Fact]
        public void ProbeIsPreferred()
        {
            var description = ChangeFixtures.Changed(("identification:\n", "identification:\n  probe: \"F0.09\"\n"));
            Assert.Equal(FindEnd.Found, Find(null, new[] { Known }, description).End);
            Assert.Equal(0xF00B, _device.Requests[0].Register);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(0x8001)]
        public void RefusalMeansAPresentDevice(int? errorRegister)
        {
            _device.ErrorRegister = errorRegister;
            _device.Registers.Clear();
            var result = FindAt(38400, 'N', 4);
            Assert.Equal((FindEnd.Found, 4), (result.End, result.AttemptCount));
            Assert.Equal(IdentityState.Unknown, result.Session.Compare(null).State);
        }

        [Fact]
        public void OtherDeviceIsFoundAndTheDifferenceIsKnown()
        {
            DriveFixtures.Set(_device, "F0.00", 23);
            Assert.Equal(IdentityState.Mismatch, FindAt(38400, 'N', 1).Session.Compare(null).State);
            DriveFixtures.Set(_device, "F0.00", 22);
            var checks = FindAt(38400, 'N', 1).Session.Compare(new DeviceIdentity("22", "3.31", "SN-0001")).Checks;
            Assert.Equal(IdentityProperty.Serial, checks.Single(c => c.State == IdentityState.Mismatch).Property);
        }

        [Fact]
        public void EchoOfTheAdapterIsNotADevice()
        {
            _device.HasEcho = true;
            Assert.Equal((FindEnd.Found, 6), (FindAt(38400, 'N', 6).End, _progress.Count));
        }

        [Fact]
        public void UnusablePortsAreSkipped()
        {
            _failures["COM3"] = PortFailure.FromOpening(5);
            var result = Find(null, new[] { Other, Known });
            Assert.Equal((FindEnd.Found, "COM12"), (result.End, result.Session.Attempt.Adapter.Port));
            Assert.Equal(new[] { "COM3", "COM12" }, _opened); // the port is not tried for every setting
            Assert.Equal((Other, PortFailureKind.AccessDenied), (result.UnusablePorts.Single().Adapter, result.UnusablePorts.Single().Failure.Kind));
        }

        [Fact]
        public void RemovedAdapterDoesNotEndTheSearch()
        {
            _port = "COM3";
            _device.Connection = new ModbusRtuConnection(9600, new SerialFrame('N', 1), 1);
            _device.RemovedAfter = 3;
            var result = Find(null, new[] { Other, Known });
            Assert.Equal((FindEnd.NotFound, PortFailureKind.Removed), (result.End, result.UnusablePorts.Single().Failure.Kind));
            Assert.Equal(new[] { "COM3", "COM12" }, _opened);
        }

        [Fact]
        public void SettingsThatAnAdapterRefusesAreLeftOut()
        {
            _device.RefusedBaudRate = 38400;
            var result = FindAt(9600, 'N', 2);
            Assert.Equal((FindEnd.Found, 9600), (result.End, ((ModbusRtuConnection)result.Session.Attempt.Settings).BaudRate));
            Assert.Equal(2, _device.Requests.Take(2).Last().Frame[0]);
            Assert.Equal(PortFailureKind.Other, result.UnusablePorts.Single().Failure.Kind);
        }

        [Fact]
        public void EndsWithoutADevice()
        {
            _device.IsAbsent = true;
            var result = Find(null, new[] { Known });
            Assert.Equal((FindEnd.NotFound, 2 * 3 * 247), (result.End, result.AttemptCount));
            Assert.Equal(FindEnd.NoPort, Find(null, new AdapterInfo[0]).End);
            _failures["COM12"] = PortFailure.FromOpening(32);
            result = Find(null, new[] { Known });
            Assert.Equal((FindEnd.NoPort, 0), (result.End, result.AttemptCount));
        }

        [Fact]
        public void NothingIsReadWithoutPermission()
        {
            var description = ChangeFixtures.Changed(
                ("identification:\n  match: [ { parameter: \"F0.00\", equals: 22 } ]\n  model: \"F0.00\"\n  firmware: \"F0.01\"\n  serial: \"F0.02\"\n", "identification: none\n"),
                ("  firmware: { min: \"1.00\", max: \"4.99\" }\n", ""));
            Assert.Equal(FindEnd.NotSearchable, Find(Saved(DriveFixtures.Settings), new[] { Known }, description).End);
            Assert.Empty(_opened);
        }

        [Fact]
        public void CancellationTakesEffectBeforeAnyRequest()
        {
            _device.Connection = new ModbusRtuConnection(38400, new SerialFrame('N', 1), 5);
            var total = 0;
            for (var stop = 1; total == 0; stop++)
            {
                using (var source = new CancellationTokenSource())
                {
                    var last = _device.Requests.Count + stop;
                    var cancelled = TimeSpan.MaxValue;
                    _device.OnRequest = number =>
                    {
                        if (number != last)
                            return;
                        source.Cancel();
                        cancelled = _device.Clock.Elapsed;
                    };
                    var result = Find(null, new[] { Known }, token: source.Token);
                    if (result.End == FindEnd.Found)
                    {
                        total = stop;
                        continue;
                    }

                    Assert.Equal((FindEnd.Cancelled, last), (result.End, _device.Requests.Count));
                    Assert.True(_device.Clock.Elapsed - cancelled < TimeSpan.FromSeconds(2));
                }
            }

            Assert.True(total > 5);
            Assert.Equal(FindEnd.Cancelled, Find(null, new[] { Known }, token: new CancellationToken(true)).End);
        }

        [Fact]
        public void DeviceOnTheSecondPortIsFound()
        {
            var result = Find(null, new[] { Other, Known });
            Assert.Equal((FindEnd.Found, 1482 + 1, "COM12"), (result.End, result.AttemptCount, result.Session.Attempt.Adapter.Port));
            Assert.Equal(new[] { "COM3", "COM12" }, _opened);
            Assert.Empty(result.UnusablePorts);
        }

        [Fact]
        public void CancelledAttemptIsNotCounted()
        {
            _device.IsAbsent = true;
            using (var source = new CancellationTokenSource())
            {
                _onProgress = p =>
                {
                    if (p.Done == 2)
                        source.Cancel();
                };
                var result = Find(null, new[] { Known }, token: source.Token);
                Assert.Equal((FindEnd.Cancelled, 2, 2), (result.End, result.AttemptCount, _device.Requests.Count));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FoundDeviceCanStillBeLostWhileItIsIdentified(bool isRemoved)
        {
            var last = (ModbusRtuConnection)SearchPlan.GetAttempts(DriveFixtures.Drive, DriveFixtures.Drive.Interfaces[0]).Last();
            using (var source = new CancellationTokenSource())
            {
                // Either in the last attempt, or in the first one with many others to follow.
                _device.Connection = isRemoved ? DriveFixtures.Settings : last;
                if (isRemoved)
                    _device.RemovedAfter = 2;
                else
                    _device.OnRequest = number =>
                    {
                        if (number == 1482)
                            source.Cancel();
                    };
                var result = Find(null, new[] { Known }, token: source.Token);
                Assert.Equal(isRemoved ? FindEnd.NotFound : FindEnd.Cancelled, result.End);
                Assert.Equal(isRemoved ? 1 : 0, result.UnusablePorts.Count);
                Assert.Single(_opened);
            }
        }

        private sealed class Recorder : IProgress<OperationProgress>
        {
            private readonly DeviceFinderTests _test;

            public Recorder(DeviceFinderTests test) => _test = test;

            public void Report(OperationProgress value)
            {
                _test._progress.Add(value);
                _test._onProgress(value);
            }
        }
    }
}
