using System;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class DeviceSessionTests
    {
        private readonly SimulatedDevice _device = DriveFixtures.Create();

        [Fact]
        public void ReadsTheIdentityWhenOpening()
        {
            using (var session = DriveFixtures.Open(_device))
            {
                Assert.Equal(("22", "3.31", "SN-0042"), (session.Identity.Model, session.Identity.Firmware, session.Identity.Serial));
                Assert.Equal(IdentityState.Match, session.Compare(null).State);
                Assert.Equal(IdentityState.Match, session.Compare(session.Identity).State);
                Assert.Equal(IdentityState.Mismatch, session.Compare(new DeviceIdentity("22", "3.31", "SN-0043")).State);
                Assert.Equal(1, _device.OpenPorts);
            }

            Assert.Equal(0, _device.OpenPorts);
            Assert.Empty(_device.Writes);
            Assert.All(_device.Requests, r => Assert.InRange(r.Register, 0xF000, 0xF006));
        }

        [Fact]
        public void ScaleOfTheIdentityIsReadToo()
        {
            var text = DescriptionFixtures.DeviceText("drive.yaml")
                .Replace("display: { divisor: 100, decimals: 2 }, access: read }", "display: { decimals: { parameter: \"F0.06\" }, scaleByDecimals: true }, access: read }");
            var description = DescriptionFixtures.ReadText(text).Value;
            using (var session = DriveFixtures.Open(_device, description: description))
                Assert.Equal("33.1", session.Identity.Firmware);
        }

        [Fact]
        public void OtherModelIsAMismatch()
        {
            DriveFixtures.Set(_device, "F0.00", 23);
            using (var session = DriveFixtures.Open(_device))
                Assert.Equal(IdentityState.Mismatch, session.Compare(null).State);
        }

        [Fact]
        public void DeviceThatRefusesTheIdentityIsConnectedButUnknown()
        {
            for (var register = 0xF000; register < 0xF007; register++)
                _device.Registers.Remove(register);
            using (var session = DriveFixtures.Open(_device))
            {
                Assert.Null(session.Identity.Model);
                Assert.Equal(IdentityState.Unknown, session.Compare(null).State);
            }
        }

        [Fact]
        public void SilentDeviceIsAFailureAndReleasesThePort()
        {
            _device.GetFault = (n, r) => Fault.Silent;
            var result = DriveFixtures.TryOpen(_device);
            Assert.Null(result.Session);
            Assert.Equal(ExchangeKind.NoAnswer, result.Failure.Kind);
            Assert.NotEmpty(result.Frames.GetFrames());
            Assert.Equal((1, 0), (_device.OpenedPorts, _device.OpenPorts));
        }

        [Fact]
        public void PortFailuresAreResults()
        {
            _device.OpenFailure = PortFailure.FromOpening(32);
            Assert.Equal(PortFailureKind.InUse, DriveFixtures.TryOpen(_device).Failure.PortFailure.Kind);
            _device.OpenFailure = null;
            _device.RemovedAfter = 1;
            Assert.Equal(PortFailureKind.Removed, DriveFixtures.TryOpen(_device).Failure.PortFailure.Kind);
            Assert.Equal(0, _device.OpenPorts);
        }

        [Fact]
        public void CancellationReleasesThePort()
        {
            Assert.Equal(ExchangeKind.Cancelled, DriveFixtures.TryOpen(_device, token: new CancellationToken(true)).Failure.Kind);
            Assert.Empty(_device.Requests);
            using (var source = new CancellationTokenSource())
            {
                _device.BeforeAnswer = n => source.Cancel();
                _device.RefusesJointReads = true;
                Assert.Equal(ExchangeKind.Cancelled, DriveFixtures.TryOpen(_device, token: source.Token).Failure.Kind);
            }

            Assert.Equal((1, 0), (_device.OpenedPorts, _device.OpenPorts));
        }

        [Fact]
        public void PortIsReleasedWhenTheAdapterIsRemoved()
        {
            using (var session = DriveFixtures.Open(_device))
            {
                _device.RemovedAfter = _device.Requests.Count + 1;
                Assert.Equal(ReadEnd.PortError, DeviceReader.Read(session, DriveFixtures.Drive.Items).End);
                Assert.Equal(0, _device.OpenPorts);
            }
        }

        [Fact]
        public void SecondOperationAtTheSameTimeIsRefused()
        {
            using (var session = DriveFixtures.Open(_device))
            {
                var items = new[] { DriveFixtures.Drive.Find("F0.05") };
                Exception error = null;
                _device.BeforeAnswer = n => error = Record.Exception(() => DeviceReader.Read(session, items));
                Assert.Single(DeviceReader.Read(session, items).Values);
                Assert.IsType<InvalidOperationException>(error);
                _device.BeforeAnswer = n => { };
                Assert.Single(DeviceReader.Read(session, items).Values);
            }
        }

        [Fact]
        public void DisposedSessionCannotBeUsed()
        {
            var session = DriveFixtures.Open(_device);
            session.Dispose();
            session.Dispose();
            Assert.Throws<ObjectDisposedException>(() => DeviceReader.Read(session, DriveFixtures.Drive.Items));
        }

        [Fact]
        public void SecretItemsAreHiddenInTheRecord()
        {
            using (var session = DriveFixtures.Open(_device))
            {
                var outcome = DeviceReader.ReadAll(session, DateTimeOffset.Now, "1");
                Assert.Equal(0xABCD, outcome.Version.Find(DriveFixtures.Drive.Find("F0.21").Key).Integer);
                Assert.DoesNotContain(session.Frames.GetFrames(), f => f.ToString().Contains("AB CD"));
                Assert.Contains(session.Frames.GetFrames(), f => f.ToString() == "< 01 03 02 ** ** ** **");
            }
        }

        [Fact]
        public void SettingsEnteredByHandAreUsed()
        {
            var settings = new ModbusRtuConnection(57600, new SerialFrame('E', 2), 200); // outside the search of the description
            _device.Connection = settings;
            var attempt = DriveFixtures.Attempt(settings: settings);
            Assert.False(attempt.IsSaved);
            using (var session = DriveFixtures.TryOpen(_device, attempt: attempt).Session)
                Assert.Equal("22", session.Identity.Model);
        }

        [Fact]
        public void ManualAttemptRefusesWhatCannotWork()
        {
            var drive = DriveFixtures.Drive.Interfaces[0];
            var converter = DescriptionFixtures.Device("converter.yaml").Interfaces;
            void Refused(InterfaceDefinition definition, ConnectionSettings settings, AdapterInfo adapter) =>
                Assert.ThrowsAny<ArgumentException>(() => ConnectionAttempt.Manual(definition, settings, adapter));

            foreach (var address in new[] { 0, 248 })
                Refused(drive, new ModbusRtuConnection(9600, new SerialFrame('N', 1), address), DriveFixtures.Adapter);
            Refused(drive, new ModbusRtuConnection(0, new SerialFrame('N', 1), 1), DriveFixtures.Adapter);
            Refused(drive, new ModbusRtuConnection(9600, new SerialFrame('X', 1), 1), DriveFixtures.Adapter);
            Refused(drive, DriveFixtures.Settings, null);
            Refused(drive, null, DriveFixtures.Adapter);
            Refused(null, DriveFixtures.Settings, DriveFixtures.Adapter);
            Refused(converter[1], DriveFixtures.Settings, null);
            Refused(converter[1], new ModbusTcpConnection(null, 502, 1), null);
            Assert.NotNull(ConnectionAttempt.Manual(converter[1], new ModbusTcpConnection("10.0.0.5", 502, 1), null));
        }

        [Fact]
        public void OtherInterfacesAreNotSupportedYet()
        {
            var converter = DescriptionFixtures.Device("converter.yaml");
            var network = ConnectionAttempt.Manual(converter.Interfaces[1], new ModbusTcpConnection("10.0.0.5", 502, 1), null);
            Assert.Throws<ArgumentException>(() => DriveFixtures.TryOpen(_device, description: converter, attempt: network));
            Assert.Throws<ArgumentException>(() => DriveFixtures.TryOpen(_device, description: converter, attempt: DriveFixtures.Attempt()));
        }

        [Fact]
        public void OptionsHaveRanges()
        {
            foreach (var timeout in new[] { 49, 60001 })
                Assert.Throws<ArgumentOutOfRangeException>(() => new SessionOptions(timeout));
            foreach (var repetitions in new[] { -1, 11 })
                Assert.Throws<ArgumentOutOfRangeException>(() => new SessionOptions(null, repetitions));
            Assert.Equal(((int?)null, 2), (SessionOptions.Default.TimeoutMs, SessionOptions.Default.Repetitions));
        }

        [Fact]
        public void OptionsAreUsed()
        {
            _device.GetFault = (n, r) => Fault.Silent;
            DriveFixtures.TryOpen(_device, new SessionOptions(100, 0));
            Assert.True(_device.Clock.Elapsed < TimeSpan.FromSeconds(1.2), _device.Clock.Elapsed.ToString());
        }
    }
}
