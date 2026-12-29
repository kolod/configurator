using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Archives
{
    public class VersionComparerTests
    {
        private static readonly DeviceDescription Relay = DescriptionFixtures.Device("relay.yaml");

        private static ValueVersion Version((string, RawValue)[] values, params (string Key, UnreadReason Reason)[] unread) =>
            new ValueVersion(Relay, ArchiveFixtures.Time, ValueOrigin.Device, "1", ArchiveFixtures.Values(values),
                unread.ToDictionary(u => ArchiveFixtures.Key(u.Key), u => u.Reason));

        private static string Compare(ValueVersion first, ValueVersion second, ComparisonMode mode = ComparisonMode.Everything) =>
            string.Join("; ", VersionComparer.Compare(Relay, first, second, mode)
                .Select(d => $"{d.Key} {d.Kind} {d.First}/{d.Second} {d.UnreadReason}".TrimEnd()));

        [Fact]
        public void EveryKindInDisplayOrder()
        {
            var one = RawValue.FromInteger(1);
            var two = RawValue.FromInteger(2);
            var first = Version(new[] { ("Z", one), ("ALM", RawValue.FromBoolean(true)), ("T-low", one), ("2", one), ("1", one) }, ("SN", UnreadReason.Timeout));
            var second = Version(new[] { ("B", two), ("SN", RawValue.FromText("x")), ("T-low", one), ("1", two), ("1-20", RawValue.FromBoolean(false)) }, ("2", UnreadReason.Rejected));
            Assert.Equal("1 Different 1/2; 2 UnreadInSecond 1/ Rejected; 1-20 OnlyInSecond /false; SN UnreadInFirst /x Timeout; " +
                         "ALM OnlyInFirst true/; B OnlyInSecond /2; Z OnlyInFirst 1/", Compare(first, second));
            // The serial number is read-only. What the description does not have counts as a setting.
            Assert.Equal("1 Different 1/2; 2 UnreadInSecond 1/ Rejected; 1-20 OnlyInSecond /false; " +
                         "ALM OnlyInFirst true/; B OnlyInSecond /2; Z OnlyInFirst 1/", Compare(first, second, ComparisonMode.Settings));
        }

        [Fact]
        public void EqualVersionsHaveNoDifferences()
        {
            var version = ArchiveFixtures.RelayVersion(Relay);
            Assert.Empty(VersionComparer.Compare(Relay, version, ArchiveFixtures.RelayVersion(Relay), ComparisonMode.Everything));
        }

        [Fact]
        public void ItemsWithoutAValueInBothAreNotADifference() =>
            Assert.Equal("", Compare(Version(new (string, RawValue)[0], ("1", UnreadReason.Timeout), ("2", UnreadReason.Timeout)),
                Version(new (string, RawValue)[0], ("1", UnreadReason.Secret))));

        [Theory]
        [InlineData("SET", true)]
        [InlineData("READ", false)]
        [InlineData("MEAS", false)]
        [InlineData("BOTH", false)]
        [InlineData("SECR", false)]
        [InlineData("GONE", true)]
        public void DiagnosticValuesAreComparedOnlyWithEverything(string key, bool isSetting)
        {
            var one = Of(1);
            foreach (var (other, kind) in new[] { (Of(2), DifferenceKind.Different), (Of(null), DifferenceKind.OnlyInFirst), (Of(null, UnreadReason.Timeout), DifferenceKind.UnreadInSecond) })
            {
                Assert.Equal((key, kind), Describe(Assert.Single(VersionComparer.Compare(WorkspaceFixtures.WithDiagnostics, one, other, ComparisonMode.Everything))));
                var settings = VersionComparer.Compare(WorkspaceFixtures.WithDiagnostics, one, other, ComparisonMode.Settings);
                Assert.Equal(isSetting ? new[] { (key, kind) } : new (string, DifferenceKind)[0], settings.Select(Describe));
            }

            (string, DifferenceKind) Describe(VersionDifference difference) => (difference.Key.ToString(), difference.Kind);

            ValueVersion Of(int? value, UnreadReason? reason = null)
            {
                var values = new Dictionary<ItemKey, RawValue>();
                var unread = new Dictionary<ItemKey, UnreadReason>();
                if (value != null)
                    values[ArchiveFixtures.Key(key)] = RawValue.FromInteger(value.Value);
                if (reason != null)
                    unread[ArchiveFixtures.Key(key)] = reason.Value;
                return new ValueVersion(WorkspaceFixtures.WithDiagnostics, ArchiveFixtures.Time, ValueOrigin.Device, "1", values, unread);
            }
        }

        [Fact]
        public void HexValuesAreComparedExactly()
        {
            var device = Tests.Values.ValueFixtures.Device("F type: float32", "T type: text, length: 4");
            ValueVersion Of(uint bits, byte[] text) => new ValueVersion(device, ArchiveFixtures.Time, ValueOrigin.Device, "1",
                new Dictionary<ItemKey, RawValue> { [ArchiveFixtures.Key("F")] = RawValue.FromFloatBits(bits), [ArchiveFixtures.Key("T")] = RawValue.FromBytes(text) });
            Assert.Empty(VersionComparer.Compare(device, Of(0x7FC00001, new byte[] { 255 }), Of(0x7FC00001, new byte[] { 255 }), ComparisonMode.Settings));
            Assert.Equal(new[] { "F", "T" }, VersionComparer.Compare(device, Of(0x7FC00001, new byte[] { 255 }), Of(0x7FC00002, new byte[] { 254 }), ComparisonMode.Settings).Select(d => d.Key.ToString()));
            Assert.Single(VersionComparer.Compare(device, Of(0, new byte[] { 255 }), Of(0x80000000, new byte[] { 255 }), ComparisonMode.Settings));
        }
    }
}
