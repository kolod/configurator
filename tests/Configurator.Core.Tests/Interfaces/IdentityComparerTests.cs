using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Tests.Values;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Interfaces
{
    public class IdentityComparerTests
    {
        private static readonly DeviceDescription Converter = DescriptionFixtures.Device("converter.yaml");

        /// <summary>The relay with a model and a serial number, identified only by a probe unless rules are given.</summary>
        private static DeviceDescription Relay(string identification, string firmware = "type: text, length: 20")
        {
            var yaml = ValueFixtures.Text("MODEL type: uint16, options: [ { value: 1, name: R1 }, { value: 2, name: R2 } ]", "FW " + firmware)
                .Replace("identification: { probe: \"1\" }", "identification: { " + identification + " }")
                .Replace("  verified: false", "  verified: false\n  firmware: { min: \"1.9\", max: \"2.0\" }");
            var result = DescriptionFixtures.ReadText(yaml);
            Assert.True(result.Problems.Count == 0, DescriptionFixtures.Describe(result));
            return result.Value;
        }

        private static IValueLookup Read(int model = 100, int size = 15, int firmware = 205) =>
            ValueFixtures.Values(("d00.00", model), ("d00.01", firmware), ("d00.03", size));

        private static string Failed(IdentityResult result) =>
            string.Join(" ", result.Checks.Where(c => c.State != IdentityState.Match).Select(c => $"{c.Property}:{c.State}"));

        [Fact]
        public void SameDeviceMatches()
        {
            var saved = IdentityComparer.GetIdentity(Converter, Read());
            Assert.Equal(("100", "2.05", null), (saved.Model, saved.Firmware, saved.Serial));
            var result = IdentityComparer.Compare(Converter, saved, Read());
            Assert.Equal(IdentityState.Match, result.State);
            Assert.Equal(5, result.Checks.Count);
            Assert.False(result.IsSerialConfirmed);
            Assert.Equal(IdentityState.Match, IdentityComparer.Compare(Converter, null, Read()).State);
        }

        [Fact]
        public void EveryDifferenceIsReported()
        {
            var result = IdentityComparer.Compare(Converter, new DeviceIdentity("100", "2.05", null), Read(model: 200, firmware: 300));
            Assert.Equal(IdentityState.Mismatch, result.State);
            Assert.Equal("Rule:Mismatch FirmwareRange:Mismatch Model:Mismatch Firmware:Mismatch", Failed(result));
            var rule = result.Checks[0];
            Assert.Equal(("d00.00", "200"), (rule.Rule.Item.ToString(), rule.Actual));
            var model = result.Checks.Single(c => c.Property == IdentityProperty.Model);
            Assert.Equal(("100", "200"), (model.Expected, model.Actual));
        }

        [Fact]
        public void OtherFirmwareWithinTheRangeDiffersOnlyFromTheSavedDevice()
        {
            Assert.Equal("Firmware:Mismatch", Failed(IdentityComparer.Compare(Converter, new DeviceIdentity("100", "2.05", null), Read(firmware: 210))));
            Assert.Equal("", Failed(IdentityComparer.Compare(Converter, null, Read(firmware: 210))));
        }

        [Fact]
        public void UnreadValueIsNeverAMatch()
        {
            var result = IdentityComparer.Compare(Converter, null, ValueFixtures.Values(("d00.00", 100), ("d00.01", 205)));
            Assert.Equal((IdentityState.Unknown, "Rule:Unknown"), (result.State, Failed(result)));
            Assert.Equal(IdentityState.Unknown, IdentityComparer.Compare(Converter, null, ValueLookup.Empty).State);
            // One known difference is enough.
            Assert.Equal(IdentityState.Mismatch, IdentityComparer.Compare(Converter, null, ValueFixtures.Values(("d00.00", 101))).State);
        }

        [Fact]
        public void ProbeAloneCannotTellTheModel()
        {
            var device = DescriptionFixtures.Device("relay.yaml");
            var result = IdentityComparer.Compare(device, null, ValueFixtures.Values(("1", 10)));
            Assert.Equal((IdentityState.Unknown, 0), (result.State, result.Checks.Count));
        }

        [Fact]
        public void SerialNumberTellsDevicesOfOneModelApart()
        {
            var device = Relay("probe: \"1\", model: MODEL, firmware: FW, serial: SN");
            IValueLookup Values(string serial) => ValueFixtures.Values(("MODEL", 1), ("FW", "V1.10"), ("SN", serial));
            var saved = IdentityComparer.GetIdentity(device, Values("A-17  "));
            Assert.Equal(("1", "V1.10", "A-17"), (saved.Model, saved.Firmware, saved.Serial));
            var same = IdentityComparer.Compare(device, saved, Values("A-17"));
            Assert.Equal((IdentityState.Match, true), (same.State, same.IsSerialConfirmed));
            var other = IdentityComparer.Compare(device, saved, Values("A-18"));
            Assert.Equal((IdentityState.Mismatch, "Serial:Mismatch", false), (other.State, Failed(other), other.IsSerialConfirmed));
            Assert.Equal("Serial:Unknown", Failed(IdentityComparer.Compare(device, saved, Values("  "))));
        }

        [Fact]
        public void FirmwareAloneIsNotAnIdentity()
        {
            var device = Relay("probe: \"1\", firmware: FW");
            var result = IdentityComparer.Compare(device, new DeviceIdentity(null, "1.10", null), ValueFixtures.Values(("FW", "1.10")));
            Assert.Equal((IdentityState.Unknown, ""), (result.State, Failed(result)));
        }

        [Theory]
        [InlineData("1.8", IdentityState.Mismatch)]
        [InlineData("1.9", IdentityState.Match)]
        [InlineData("1.10", IdentityState.Match)]
        [InlineData("V01.09 build 3", IdentityState.Match)]
        [InlineData("2", IdentityState.Match)]
        [InlineData("2.0.1", IdentityState.Mismatch)]
        [InlineData("beta", IdentityState.Unknown)]
        public void FirmwareRangeIsComparedPartByPart(string firmware, IdentityState expected)
        {
            var device = Relay("match: [ { parameter: MODEL, equals: 1 } ], firmware: FW");
            Assert.Equal(expected, IdentityComparer.Compare(device, null, ValueFixtures.Values(("MODEL", 1), ("FW", firmware))).State);
        }

        [Fact]
        public void NumberOfAnOptionIsNotAFirmwareVersion()
        {
            var device = Relay("match: [ { parameter: MODEL, equals: 1 } ], firmware: FW", "type: uint16, options: [ { value: 5, name: \"1.95\" } ]");
            Assert.Equal("FirmwareRange:Unknown", Failed(IdentityComparer.Compare(device, null, ValueFixtures.Values(("MODEL", 1), ("FW", 5)))));
        }

        [Theory]
        [InlineData("1.9", "1.10", -1)]
        [InlineData("1.10", "1.9", 1)]
        [InlineData("1", "1.0.0", 0)]
        [InlineData("2.05", "2.5", 0)]
        [InlineData("99999999999999999999999999", "100000000000000000000000000", -1)]
        [InlineData("", "1", null)]
        [InlineData(null, "1", null)]
        [InlineData("1", "x", null)]
        public void FirmwareOrderIsNumeric(string first, string second, int? expected)
        {
            var order = FirmwareOrder.Compare(first, second);
            Assert.Equal(expected, order == null ? (int?)null : System.Math.Sign(order.Value));
        }
    }
}
