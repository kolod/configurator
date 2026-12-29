using System;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Interfaces
{
    public class ConnectionPlannerTests
    {
        private static readonly DeviceDescription Converter = DescriptionFixtures.Device("converter.yaml");
        private static readonly ModbusRtuConnection Settings = new ModbusRtuConnection(19200, new SerialFrame('E', 1), 3);
        private static readonly AdapterIdentity Used = new AdapterIdentity("A10XYZ12", "0403", "6001", "COM7");
        private static readonly AdapterInfo Same = new AdapterInfo("COM12", "A10XYZ12", "0403", "6001");
        private static readonly AdapterInfo Other = new AdapterInfo("COM7", "B20", "0403", "6001");

        private static ConnectionData Saved(AdapterIdentity adapter) => new ConnectionData(Converter.Interfaces[0], Settings, adapter);

        private static ConnectionAttempt Find(ConnectionData saved, params AdapterInfo[] adapters) => ConnectionPlanner.FindSaved(Converter, saved, adapters);

        [Fact]
        public void SameAdapterOnAnotherPortIsRecognized()
        {
            var attempt = Find(Saved(Used), Other, Same);
            Assert.True(attempt.IsSaved);
            Assert.Same(Same, attempt.Adapter);
            Assert.Equal(Settings, attempt.Settings);
            Assert.Same(Converter.Interfaces[0], attempt.Interface);
        }

        [Fact]
        public void AbsentAdapterIsNotReplaced()
        {
            Assert.Null(Find(Saved(Used), Other));
            Assert.Null(Find(Saved(Used)));
        }

        [Theory]
        [InlineData(null, "0403", "6001")]
        [InlineData("", "0403", "6001")]
        [InlineData(" ", "0403", "6001")]
        [InlineData("A10XYZ12", null, "6001")]
        [InlineData("A10XYZ12", "0403", null)]
        public void AdapterWithAnUnknownPropertyIsNotRecognized(string serial, string vid, string pid) =>
            Assert.Null(Find(Saved(new AdapterIdentity(serial, vid, pid, "COM7")), new AdapterInfo("COM7", serial, vid, pid)));

        [Theory]
        [InlineData("A10XYZ13", "0403", "6001")]
        [InlineData("A10XYZ12", "0404", "6001")]
        [InlineData("A10XYZ12", "0403", "6015")]
        public void AdapterWithAnotherPropertyIsNotTheSame(string serial, string vid, string pid) =>
            Assert.Null(Find(Saved(Used), new AdapterInfo("COM7", serial, vid, pid)));

        [Fact]
        public void LetterCaseOfTheIdentifiersDoesNotMatter() =>
            Assert.NotNull(Find(Saved(new AdapterIdentity("a10xyz12", "1a86", "55d3", null)), new AdapterInfo("COM3", "A10XYZ12", "1A86", "55D3")));

        [Fact]
        public void TwoEqualAdaptersCannotBeToldApart() =>
            Assert.Null(Find(Saved(Used), Same, new AdapterInfo("COM13", "A10XYZ12", "0403", "6001")));

        [Fact]
        public void NothingSavedGivesNothing()
        {
            Assert.Null(Find(null, Same));
            Assert.Null(Find(Saved(null), Same));
            Assert.Throws<ArgumentNullException>(() => ConnectionPlanner.FindSaved(null, Saved(Used), new[] { Same }));
            Assert.Throws<ArgumentNullException>(() => ConnectionPlanner.FindSaved(Converter, Saved(Used), null));
        }

        [Fact]
        public void SavedNetworkConnectionNeedsNoAdapter()
        {
            var settings = new ModbusTcpConnection("10.0.0.5", 1502, 7);
            var attempt = Find(new ConnectionData(Converter.Interfaces[1], settings), Other);
            Assert.True(attempt.IsSaved);
            Assert.Null(attempt.Adapter);
            Assert.Equal(settings, attempt.Settings);
        }

        [Fact]
        public void InterfaceThatTheDescriptionLacksIsNotUsed()
        {
            Assert.Null(Find(new ConnectionData("rs232", "modbus-rtu", Settings, Used), Same));
            Assert.Null(Find(new ConnectionData("lan", "modbus-rtu", Settings, Used), Same));
            Assert.Null(Find(new ConnectionData("rs485", "oven", null, Used), Same));
        }

        [Fact]
        public void SavedVersionLeadsBackToTheDevice()
        {
            var version = new ValueVersion(Converter, ArchiveFixtures.Time, ValueOrigin.Device, "1", ArchiveFixtures.Values(),
                connection: new ConnectionData(Converter.Interfaces[0], Settings, Other.ToIdentity()));
            var read = ArchiveFixtures.Read(ArchiveFixtures.Write(version, Converter), Converter, out _).Connection;
            var found = Find(read, Same, new AdapterInfo("COM30", Other.Serial, Other.Vid, Other.Pid));
            Assert.Equal(("COM30", Settings, true), (found.Adapter.Port, (ModbusRtuConnection)found.Settings, found.IsSaved));
        }
    }
}
