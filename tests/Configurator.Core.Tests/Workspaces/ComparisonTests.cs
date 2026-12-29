using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>"Comparison result of a row" in data-model.md.</summary>
    public class ComparisonTests
    {
        private static readonly Item Item = WorkspaceFixtures.Panel.Find("B4");

        private static readonly ComparisonMode[] Modes = { ComparisonMode.Settings, ComparisonMode.Everything };

        /// <summary>A number is a value; null means no entry, otherwise there is a reason.</summary>
        private static IRowSource Version(string content) => new VersionSource(WorkspaceFixtures.Version(
            values: WorkspaceFixtures.PanelValues(("B4", int.TryParse(content, out var n) ? WorkspaceFixtures.Number(n) : null)),
            unread: content == "reason" ? new[] { ("B4", UnreadReason.Timeout) } : new (string, UnreadReason)[0]));

        private static IRowSource Device(string content)
        {
            var result = new OnlineValues();
            result.Connect(false);
            if (int.TryParse(content, out var n))
                result.Set(new ItemValues(new Dictionary<ItemKey, RawValue> { [Item.Key] = WorkspaceFixtures.Number(n) }, new Dictionary<ItemKey, UnreadReason>(), ReadEnd.Finished, null));
            else if (content == "reason")
                result.Set(new ItemValues(new Dictionary<ItemKey, RawValue>(), new Dictionary<ItemKey, UnreadReason> { [Item.Key] = UnreadReason.Rejected }, ReadEnd.Finished, null));
            return result;
        }

        [Theory]
        [InlineData("1", "1", RowResult.Equal)]
        [InlineData("1", "2", RowResult.Different)]
        [InlineData("1", null, RowResult.OnlyFirst)]
        [InlineData(null, "1", RowResult.OnlySecond)]
        [InlineData("1", "reason", RowResult.NotComparable)]
        [InlineData(null, "reason", RowResult.NotComparable)]
        [InlineData("reason", "reason", RowResult.NotComparable)]
        [InlineData("reason", "1", RowResult.NotComparable)]
        [InlineData("reason", null, RowResult.NotComparable)]
        [InlineData(null, null, RowResult.None)]
        public void ComparesTwoVersions(string first, string second, RowResult expected) =>
            Assert.All(Modes, mode => Assert.Equal(expected, Comparison.Compare(Item.Key, Item, Version(first), Version(second), mode)));

        [Theory]
        [InlineData("1", "1", RowResult.Equal)]
        [InlineData("1", "2", RowResult.Different)]
        [InlineData(null, "1", RowResult.OnlySecond)]
        [InlineData("1", "reason", RowResult.NotComparable)]
        [InlineData("1", "not read yet", RowResult.NotComparable)]
        [InlineData(null, "not read yet", RowResult.NotComparable)]
        [InlineData("reason", "1", RowResult.NotComparable)]
        public void ComparesAVersionWithTheDevice(string first, string second, RowResult expected) =>
            Assert.All(Modes, mode => Assert.Equal(expected, Comparison.Compare(Item.Key, Item, Version(first), Device(second), mode)));

        [Fact]
        public void AValueThatIsReadAgainIsNotCompared()
        {
            var device = (OnlineValues)Device("1");
            device.SetVisible(new[] { Item.Key });
            Assert.Equal(RowResult.Equal, Comparison.Compare(Item.Key, Item, Version("1"), device, ComparisonMode.Settings));
            device.ReadAgain();
            Assert.Equal(RowResult.NotComparable, Comparison.Compare(Item.Key, Item, Version("1"), device, ComparisonMode.Settings));
        }

        [Theory]
        [InlineData("SET", true)]
        [InlineData("READ", false)]
        [InlineData("MEAS", false)]
        [InlineData("BOTH", false)]
        [InlineData("SECR", false)]
        [InlineData("GONE", true)]
        public void DiagnosticValuesHaveAResultOnlyWithEverything(string name, bool isSetting)
        {
            var key = ArchiveFixtures.Key(name);
            var item = WorkspaceFixtures.WithDiagnostics.Find(key);
            foreach (var (first, second, expected) in new[]
            {
                (Of(1), Of(1), RowResult.Equal), (Of(1), Of(2), RowResult.Different), (Of(1), Of(null), RowResult.OnlyFirst), (Of(null), Of(1), RowResult.OnlySecond),
                (Of(1), Of(null, UnreadReason.Timeout), RowResult.NotComparable), (Of(null), Of(null), RowResult.None)
            })
            {
                Assert.Equal(expected, Comparison.Compare(key, item, first, second, ComparisonMode.Everything));
                Assert.Equal(isSetting ? expected : RowResult.None, Comparison.Compare(key, item, first, second, ComparisonMode.Settings));
            }

            IRowSource Of(int? value, UnreadReason? reason = null)
            {
                var values = new Dictionary<ItemKey, RawValue>();
                var unread = new Dictionary<ItemKey, UnreadReason>();
                if (value != null)
                    values[key] = WorkspaceFixtures.Number(value.Value);
                if (reason != null)
                    unread[key] = reason.Value;
                return new VersionSource(new ValueVersion(WorkspaceFixtures.WithDiagnostics, ArchiveFixtures.Time, ValueOrigin.Device, "1", values, unread));
            }
        }

        [Fact]
        public void TheRowHasBothValues()
        {
            var tree = new RowTree(WorkspaceFixtures.Panel);
            var values = new RowValues(WorkspaceFixtures.Panel) { Source = Version("1"), SecondSource = Device("2") };
            var value = values.Get(tree.Rows.Single(r => r.ToString() == "B4"));
            Assert.Equal(("1", "2", RowResult.Different), (value.Text, value.Second.Text, value.Result));
            Assert.Null(values.Get(tree.Rows.Single(r => r.ToString() == "Motor")).Second);
            // The secret values differ, but none of them is shown.
            value = values.Get(tree.Rows.Single(r => r.ToString() == "CODE"));
            Assert.Equal(RowValues.Mask, value.Text);
            values.SecondSource = null;
            Assert.Null(values.Get(tree.Rows.Single(r => r.ToString() == "B4")).Second);
        }

        /// <summary>Random versions: what the row says is what the comparison of versions says.</summary>
        [Theory]
        [InlineData(ComparisonMode.Settings)]
        [InlineData(ComparisonMode.Everything)]
        public void AgreesWithTheComparisonOfVersions(ComparisonMode mode)
        {
            var random = new Random(7);
            var keys = WorkspaceFixtures.PanelValues().Keys.Concat(new[] { ArchiveFixtures.Key("OLD.9") }).ToList();
            var seen = new HashSet<RowResult>();
            for (var round = 0; round < 50; round++)
            {
                var (first, second) = (Create(), Create());
                var differences = VersionComparer.Compare(WorkspaceFixtures.Panel, first, second, mode).ToDictionary(d => d.Key, d => d.Kind);
                foreach (var key in keys)
                {
                    var result = Comparison.Compare(key, WorkspaceFixtures.Panel.Find(key), new VersionSource(first), new VersionSource(second), mode);
                    if (mode == ComparisonMode.Settings && WorkspaceFixtures.Panel.Find(key)?.IsDiagnostic == true)
                        Assert.Equal(RowResult.None, result);
                    seen.Add(result);
                    var expected = !differences.TryGetValue(key, out var kind) ? (RowResult?)null :
                        kind == DifferenceKind.Different ? RowResult.Different :
                        kind == DifferenceKind.OnlyInFirst ? RowResult.OnlyFirst :
                        kind == DifferenceKind.OnlyInSecond ? RowResult.OnlySecond : RowResult.NotComparable;
                    if (expected != null)
                        Assert.Equal(expected, result);
                    else
                        // Without any value there is no difference, but it is not said that both are equal.
                        Assert.Contains(result, first.Find(key) == null ? new[] { RowResult.None, RowResult.NotComparable } : new[] { RowResult.Equal, WorkspaceFixtures.Panel.Find(key)?.IsDiagnostic == true && mode == ComparisonMode.Settings ? RowResult.None : RowResult.Equal });
                }
            }

            Assert.Equal(Enum.GetValues(typeof(RowResult)).Length, seen.Count);

            ValueVersion Create()
            {
                var values = new Dictionary<ItemKey, RawValue>();
                var unread = new List<(string, UnreadReason)>();
                foreach (var key in keys)
                {
                    var what = random.Next(4);
                    if (what < 2)
                        values[key] = key.ToString() == "T" ? RawValue.FromFloat(what) : WorkspaceFixtures.Number(what);
                    else if (what == 2)
                        unread.Add((key.ToString(), UnreadReason.Timeout));
                }

                return WorkspaceFixtures.Version(values: values, unread: unread.ToArray());
            }
        }

        /// <summary>The background, with one value and with two, in both modes.</summary>
        [Theory]
        [InlineData("1", "1", false)]
        [InlineData("1", "2", true)]
        [InlineData(null, "1", true)]
        [InlineData("1", "reason", false)]
        [InlineData("1", "not read yet", false)]
        [InlineData(null, "not read yet", false)]
        [InlineData("reason", "1", false)]
        public void ADifferentRowIsEmphasised(string file, string device, bool expected)
        {
            var row = new RowTree(WorkspaceFixtures.Panel).Rows.Single(r => r.ToString() == "B4");
            var value = new RowValues(WorkspaceFixtures.Panel) { Source = Device(device), FileSource = Version(file) }.Get(row);
            Assert.Equal((expected, expected, RowResult.None), (value.IsDifferent, value.FileValue != null, value.Result));
            Assert.Null(value.Second);
            if (expected)
                Assert.Equal(file ?? "", value.FileValue.Text);
            foreach (var mode in Modes)
            {
                value = new RowValues(WorkspaceFixtures.Panel) { Source = Version(file), SecondSource = Device(device), Mode = mode }.Get(row);
                Assert.Equal((expected, true), (value.IsDifferent, value.FileValue == null));
            }

            Assert.False(new RowValues(WorkspaceFixtures.Panel) { Source = Device(device) }.Get(row).IsDifferent);
        }

        [Fact]
        public void DiagnosticAndSecretRowsThatDiffer()
        {
            var tree = new RowTree(WorkspaceFixtures.Panel);
            var file = new VersionSource(WorkspaceFixtures.Version());
            var device = new VersionSource(WorkspaceFixtures.Version(values: WorkspaceFixtures.PanelValues(
                ("IO", WorkspaceFixtures.Number(9)), ("T", RawValue.FromFloat(3)), ("CODE", WorkspaceFixtures.Number(1)))));
            Assert.Equal("CODE", Different(new RowValues(WorkspaceFixtures.Panel) { Source = device, FileSource = file }));
            Assert.Equal("CODE", Different(new RowValues(WorkspaceFixtures.Panel) { Source = file, SecondSource = device }));
            Assert.Equal("CODE IO T", Different(new RowValues(WorkspaceFixtures.Panel) { Source = file, SecondSource = device, Mode = ComparisonMode.Everything }));
            // One value follows the settings in any case.
            Assert.Equal("CODE", Different(new RowValues(WorkspaceFixtures.Panel) { Source = device, FileSource = file, Mode = ComparisonMode.Everything }));

            string Different(RowValues values)
            {
                var found = tree.Rows.Where(r => values.Get(r).IsDifferent).ToList();
                Assert.All(found, r => Assert.DoesNotContain(WorkspaceFixtures.SecretValue.ToString(), values.Get(r).FileValue?.Text ?? ""));
                Assert.All(found.Where(r => values.Get(r).FileValue != null), r => Assert.Equal(RowValues.Mask, values.Get(r).FileValue.Text));
                return string.Join(" ", found.OrderBy(r => r.ToString()));
            }
        }
    }
}
