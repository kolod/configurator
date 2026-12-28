using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>"Comparison result of a row" in data-model.md.</summary>
    public class ComparisonTests
    {
        private static readonly Item Item = WorkspaceFixtures.Panel.Find("B4");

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
            Assert.Equal(expected, Comparison.Compare(Item.Key, Item, Version(first), Version(second)));

        [Theory]
        [InlineData("1", "1", RowResult.Equal)]
        [InlineData("1", "2", RowResult.Different)]
        [InlineData(null, "1", RowResult.OnlySecond)]
        [InlineData("1", "reason", RowResult.NotComparable)]
        [InlineData("1", "not read yet", RowResult.NotComparable)]
        [InlineData(null, "not read yet", RowResult.NotComparable)]
        [InlineData("reason", "1", RowResult.NotComparable)]
        public void ComparesAVersionWithTheDevice(string first, string second, RowResult expected) =>
            Assert.Equal(expected, Comparison.Compare(Item.Key, Item, Version(first), Device(second)));

        [Fact]
        public void AValueThatIsReadAgainIsNotCompared()
        {
            var device = (OnlineValues)Device("1");
            device.SetVisible(new[] { Item.Key });
            Assert.Equal(RowResult.Equal, Comparison.Compare(Item.Key, Item, Version("1"), device));
            device.ReadAgain();
            Assert.Equal(RowResult.NotComparable, Comparison.Compare(Item.Key, Item, Version("1"), device));
        }

        [Fact]
        public void MeasuredValuesHaveNoResult()
        {
            var item = WorkspaceFixtures.Panel.Find("T");
            Assert.Equal(RowResult.None, Comparison.Compare(item.Key, item, Version("1"), Device("1")));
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
        [Fact]
        public void AgreesWithTheComparisonOfVersions()
        {
            var random = new Random(7);
            var keys = WorkspaceFixtures.PanelValues().Keys.ToList();
            var seen = new HashSet<RowResult>();
            for (var round = 0; round < 50; round++)
            {
                var (first, second) = (Create(), Create());
                var differences = VersionComparer.Compare(WorkspaceFixtures.Panel, first, second).ToDictionary(d => d.Key, d => d.Kind);
                foreach (var key in keys)
                {
                    var result = Comparison.Compare(key, WorkspaceFixtures.Panel.Find(key), new VersionSource(first), new VersionSource(second));
                    seen.Add(result);
                    var expected = !differences.TryGetValue(key, out var kind) ? (RowResult?)null :
                        kind == DifferenceKind.Different ? RowResult.Different :
                        kind == DifferenceKind.OnlyInFirst ? RowResult.OnlyFirst :
                        kind == DifferenceKind.OnlyInSecond ? RowResult.OnlySecond : RowResult.NotComparable;
                    if (expected != null)
                        Assert.Equal(expected, result);
                    else
                        // Without any value there is no difference, but it is not said that both are equal.
                        Assert.Contains(result, first.Find(key) == null ? new[] { RowResult.None, RowResult.NotComparable } : new[] { RowResult.Equal, RowResult.None });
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
    }
}
