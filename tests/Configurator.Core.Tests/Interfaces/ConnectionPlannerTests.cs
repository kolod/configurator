using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Interfaces
{
    public class ConnectionPlannerTests
    {
        private const int FullSearch = 4 * 4 * 247;

        private static readonly DeviceDescription Converter = DescriptionFixtures.Device("converter.yaml");
        private static readonly ModbusRtuConnection Settings = new ModbusRtuConnection(19200, new SerialFrame('E', 1), 3);
        private static readonly AdapterIdentity Used = new AdapterIdentity("A10XYZ12", "0403", "6001", "COM7");
        private static readonly AdapterInfo Same = new AdapterInfo("COM12", "A10XYZ12", "0403", "6001");
        private static readonly AdapterInfo Other = new AdapterInfo("COM7", "B20", "0403", "6001");

        private static ConnectionData Saved(AdapterIdentity adapter) => new ConnectionData(Converter.Interfaces[0], Settings, adapter);

        private static List<ConnectionAttempt> Plan(ConnectionData saved, params AdapterInfo[] adapters) =>
            ConnectionPlanner.GetCandidates(Converter, saved, adapters).ToList();

        /// <summary>The search for each adapter, then the network, and nothing saved.</summary>
        private static void AssertFullSearch(IReadOnlyList<ConnectionAttempt> attempts, params AdapterInfo[] adapters)
        {
            Assert.DoesNotContain(attempts, a => a.IsSaved);
            Assert.Equal(adapters.Length * FullSearch + 1, attempts.Count);
            for (var i = 0; i < adapters.Length; i++)
            {
                Assert.All(attempts.Skip(i * FullSearch).Take(FullSearch), a => Assert.Same(adapters[i], a.Adapter));
                Assert.Equal(new ModbusRtuConnection(9600, new SerialFrame('N', 1), 1), attempts[i * FullSearch].Settings);
            }

            Assert.Equal(new ModbusTcpConnection(null, 502, 1), attempts.Last().Settings);
            Assert.Null(attempts.Last().Adapter);
        }

        [Fact]
        public void SameAdapterOnAnotherPortIsFirstWithTheSavedSettings()
        {
            var attempts = Plan(Saved(Used), Other, Same);
            Assert.True(attempts[0].IsSaved);
            Assert.Same(Same, attempts[0].Adapter);
            Assert.Equal(Settings, attempts[0].Settings);
            Assert.Same(Converter.Interfaces[0], attempts[0].Interface);

            // The search follows and does not repeat the saved connection.
            Assert.Equal(1 + 2 * FullSearch - 1 + 1, attempts.Count);
            Assert.Single(attempts, a => a.Adapter == Same && a.Settings.Equals(Settings));
            Assert.Single(attempts, a => a.Adapter == Other && a.Settings.Equals(Settings));
            Assert.Same(Other, attempts[1].Adapter);
        }

        [Fact]
        public void AbsentAdapterLeadsToTheFullSearch()
        {
            AssertFullSearch(Plan(Saved(Used), Other), Other);
            AssertFullSearch(Plan(Saved(Used)));
        }

        [Theory]
        [InlineData(null, "0403", "6001")]
        [InlineData("", "0403", "6001")]
        [InlineData(" ", "0403", "6001")]
        [InlineData("A10XYZ12", null, "6001")]
        [InlineData("A10XYZ12", "0403", null)]
        public void AdapterWithAnUnknownPropertyIsNotRecognized(string serial, string vid, string pid)
        {
            var adapter = new AdapterInfo("COM7", serial, vid, pid);
            AssertFullSearch(Plan(Saved(new AdapterIdentity(serial, vid, pid, "COM7")), adapter), adapter);
        }

        [Theory]
        [InlineData("A10XYZ13", "0403", "6001")]
        [InlineData("A10XYZ12", "0404", "6001")]
        [InlineData("A10XYZ12", "0403", "6015")]
        public void AdapterWithAnotherPropertyIsNotTheSame(string serial, string vid, string pid)
        {
            var adapter = new AdapterInfo("COM7", serial, vid, pid);
            AssertFullSearch(Plan(Saved(Used), adapter), adapter);
        }

        [Fact]
        public void LetterCaseOfTheIdentifiersDoesNotMatter() =>
            Assert.True(Plan(Saved(new AdapterIdentity("a10xyz12", "1a86", "55d3", null)), new AdapterInfo("COM3", "A10XYZ12", "1A86", "55D3"))[0].IsSaved);

        [Fact]
        public void TwoEqualAdaptersCannotBeToldApart()
        {
            var twin = new AdapterInfo("COM13", "A10XYZ12", "0403", "6001");
            AssertFullSearch(Plan(Saved(Used), Same, twin), Same, twin);
        }

        [Fact]
        public void NothingSavedLeadsToTheFullSearch()
        {
            AssertFullSearch(Plan(null, Same), Same);
            AssertFullSearch(Plan(Saved(null), Same), Same);
        }

        [Fact]
        public void SavedNetworkConnectionIsFirstAndNeedsNoAdapter()
        {
            var settings = new ModbusTcpConnection("10.0.0.5", 1502, 7);
            var attempts = Plan(new ConnectionData(Converter.Interfaces[1], settings), Other);
            Assert.True(attempts[0].IsSaved);
            Assert.Null(attempts[0].Adapter);
            Assert.Equal(settings, attempts[0].Settings);
            AssertFullSearch(attempts.Skip(1).ToList(), Other);
        }

        [Fact]
        public void InterfaceThatTheDescriptionLacksIsNotUsed()
        {
            AssertFullSearch(Plan(new ConnectionData("rs232", "modbus-rtu", Settings, Used), Same), Same);
            AssertFullSearch(Plan(new ConnectionData("lan", "modbus-rtu", Settings, Used), Same), Same);
            AssertFullSearch(Plan(new ConnectionData("rs485", "oven", null, Used), Same), Same);
        }

        [Fact]
        public void WithoutIdentificationOnlyTheSavedConnectionIsOffered()
        {
            var device = DescriptionFixtures.ReadText(DescriptionFixtures.DeviceText("relay.yaml")
                .Replace("identification: { probe: \"1\" }", "identification: none")).Value;
            var saved = new ConnectionData(device.Interfaces[0], Settings, Used);
            Assert.True(Assert.Single(ConnectionPlanner.GetCandidates(device, saved, new[] { Same })).IsSaved);
            Assert.Empty(ConnectionPlanner.GetCandidates(device, null, new[] { Same }));
        }

        [Fact]
        public void AttemptsAreProducedOneByOne()
        {
            var bauds = string.Join(", ", Enumerable.Range(9600, 200000));
            var device = DescriptionFixtures.ReadText(DescriptionFixtures.DeviceText("relay.yaml").Replace("[9600]", "[" + bauds + "]")).Value;
            var watch = Stopwatch.StartNew();
            Assert.Equal(3, ConnectionPlanner.GetCandidates(device, null, new[] { Same }).Take(3).Count());
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1));
        }

        [Fact]
        public void SavedVersionLeadsBackToTheDevice()
        {
            var version = new ValueVersion(Converter, ArchiveFixtures.Time, ValueOrigin.Device, "1", ArchiveFixtures.Values(),
                connection: new ConnectionData(Converter.Interfaces[0], Settings, Other.ToIdentity()));
            var read = ArchiveFixtures.Read(ArchiveFixtures.Write(version, Converter), Converter, out _).Connection;
            var moved = new AdapterInfo("COM30", Other.Serial, Other.Vid, Other.Pid);
            var first = ConnectionPlanner.GetCandidates(Converter, read, new[] { Same, moved }).First();
            Assert.Equal(("COM30", Settings, true), (first.Adapter.Port, (ModbusRtuConnection)first.Settings, first.IsSaved));
        }
    }
}
