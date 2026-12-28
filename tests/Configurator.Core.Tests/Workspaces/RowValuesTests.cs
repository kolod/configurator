using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Workspaces
{
    public class RowValuesTests
    {
        private sealed class Source : IRowSource
        {
            private readonly Dictionary<ItemKey, RawValue> _values;

            public Source(Dictionary<ItemKey, RawValue> values) => _values = values;

            public string Waiting { get; set; }
            public string Edited { get; set; }
            public string Unread { get; set; }
            public bool AreOld { get; set; }

            public RawValue Find(ItemKey key) => _values.TryGetValue(key, out var value) ? value : null;
            public UnreadReason? FindUnread(ItemKey key) => key.ToString() == Unread ? UnreadReason.Timeout : (UnreadReason?)null;
            public bool IsUnread(ItemKey key) => FindUnread(key) != null;
            public bool IsWaiting(ItemKey key) => key.ToString() == Waiting;
            public bool IsOld(ItemKey key) => AreOld;
            public bool IsEdited(ItemKey key) => key.ToString() == Edited;
        }

        private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

        private static Source Values(params (string Key, RawValue Value)[] changes) => new Source(WorkspaceFixtures.PanelValues(changes));

        private static RowValues Create(IRowSource source, string language = "en") =>
            new RowValues(WorkspaceFixtures.Panel) { Source = source, Language = language, Culture = CultureInfo.InvariantCulture };

        private static Row Find(string name, params string[] unknown)
        {
            var tree = new RowTree(WorkspaceFixtures.Panel);
            tree.SetValues(ValueLookup.Empty, unknown.Select(ArchiveFixtures.Key));
            tree.OpenAll();
            return tree.Rows.Single(r => r.ToString() == name);
        }

        private static void Check(RowValue value, RowState state, string text, string unit = "")
        {
            Assert.Equal(state, value.State);
            Assert.Equal(text, value.Text);
            Assert.Equal(unit, value.Unit);
        }

        private static string Detail(RowValues values, string row, DetailKind kind) =>
            values.GetDetails(Find(row)).SingleOrDefault(d => d.Kind == kind)?.Text;

        [Fact]
        public void ShowsValuesAsTheDescriptionDefines()
        {
            var values = Create(Values());
            Check(values.Get(Find("B1")), RowState.Normal, "Expert");
            Check(values.Get(Find("B2")), RowState.Normal, "246.90", "rpm");
            Check(values.Get(Find("B3")), RowState.Normal, "12.5", "rpm");
            Check(values.Get(Find("M1[2]")), RowState.Normal, "3.4", "A");
            Check(values.Get(Find("T")), RowState.Normal, "21.5");
            Check(Create(Values(("B2", WorkspaceFixtures.Number(0xFFFF)))).Get(Find("B2")), RowState.Normal, "Off");
            Check(Create(Values(("RST", RawValue.FromBoolean(true)))).Get(Find("RST")), RowState.Normal, "1");
        }

        [Fact]
        public void UsesTheLanguageForNamesAndTheRegionalSettingsForNumbers()
        {
            var values = Create(Values(("B2", WorkspaceFixtures.Number(60000)), ("B1", WorkspaceFixtures.Number(0))), "uk");
            values.Culture = German;
            Check(values.Get(Find("B2")), RowState.Normal, "600,00", "об/хв");
            Check(values.Get(Find("B1")), RowState.Normal, "Простий");
        }

        [Theory]
        [InlineData("de-DE", "6553500,0")]
        [InlineData("en-US", "6553500.0")]
        [InlineData("uk-UA", "6553500,0")]
        public void ThousandsAreNotSeparated(string culture, string expected)
        {
            var yaml = WorkspaceFixtures.Yaml.Replace("divisor: 10, decimals: 1", "multiplier: 100, decimals: 1");
            var description = Descriptions.DescriptionFixtures.ReadText(yaml).Value;
            var tree = new RowTree(description);
            tree.OpenAll();
            var values = new RowValues(description) { Source = Values(("M1[1]", WorkspaceFixtures.Number(65535))), Culture = CultureInfo.GetCultureInfo(culture) };
            Assert.Equal(expected, values.Get(tree.Rows.Single(r => r.ToString() == "M1[1]")).Text);
        }

        [Fact]
        public void AValueWithoutMeaningIsShownRawWithTheReason()
        {
            var option = Create(Values(("B1", WorkspaceFixtures.Number(7)))).Get(Find("B1"));
            Check(option, RowState.RawOnly, "7");
            Assert.Equal("The parameter has no such option.", option.Reason);

            // The unit would be wrong for the raw value.
            var unscaled = Create(Values(("B4", null)), "uk").Get(Find("B3"));
            Check(unscaled, RowState.RawOnly, "125");
            Assert.Contains("B4", unscaled.Reason);

            Check(Create(Values(("OLD", RawValue.FromFloat(1.5f)))).Get(Find("OLD", "OLD")), RowState.RawOnly, "1.5");
        }

        [Fact]
        public void MissingValuesAreToldApart()
        {
            var source = Values(("B4", null), ("M1[1]", null), ("LIM", null));
            source.Waiting = "B4";
            source.Unread = "M1[1]";
            var values = Create(source, "uk");
            Check(values.Get(Find("B4")), RowState.Waiting, "…");
            Check(values.Get(Find("M1[1]")), RowState.Unread, "немає відповіді");
            Check(values.Get(Find("LIM")), RowState.NotRead, "");
            Check(Create(null).Get(Find("B2")), RowState.NotRead, "", "rpm");
        }

        [Fact]
        public void HeadingsHaveNoValue()
        {
            var values = Create(Values());
            foreach (var row in new[] { "Motor", "M1", "Group" })
                Check(values.Get(Find(row)), RowState.NoValue, "");
        }

        [Fact]
        public void OldValuesAreMarked()
        {
            var source = Values(("B1", WorkspaceFixtures.Number(7)));
            source.AreOld = true;
            var values = Create(source);
            Check(values.Get(Find("B2")), RowState.Old, "246.90", "rpm");
            Check(values.Get(Find("B1")), RowState.Old, "7");
            Assert.NotNull(values.Get(Find("B1")).Reason);
        }

        [Fact]
        public void MarksRows()
        {
            var source = Values();
            source.Edited = "M1[1]";
            var values = Create(source);
            Assert.Equal(RowMarks.Edited | RowMarks.Dangerous, values.Get(Find("M1[1]")).Marks);
            Assert.Equal(RowMarks.ReadOnly, values.Get(Find("B3")).Marks);
            Assert.Equal(RowMarks.None, values.Get(Find("B1")).Marks);
        }

        [Fact]
        public void ASecretValueAppearsInNoText()
        {
            foreach (var isOld in new[] { false, true })
            {
                var source = Values();
                source.AreOld = isOld;
                var values = Create(source);
                Check(values.Get(Find("CODE")), RowState.Masked, "•••");
                var tree = new RowTree(WorkspaceFixtures.Panel);
                tree.OpenAll();
                var texts = tree.Rows.SelectMany(r => values.GetDetails(r).Select(d => d.Text).Concat(new[] { values.Get(r).Text, values.Get(r).Reason ?? "" }));
                Assert.All(texts, t => Assert.DoesNotContain(WorkspaceFixtures.SecretValue.ToString(), t));
                Assert.Null(Detail(values, "CODE", DetailKind.RawValue));
                Assert.Equal("••• (CODE)", Detail(values, "LIM", DetailKind.Maximum));
            }

            // A secret that does not fit its parameter is not shown raw.
            Check(Create(Values(("CODE", RawValue.FromText("hidden")))).Get(Find("CODE")), RowState.Masked, "•••");
        }

        [Fact]
        public void DetailsExplainTheRow()
        {
            var values = Create(Values(), "en");
            values.Culture = German;
            Assert.Equal("Highest speed of the shaft", Detail(values, "B2", DetailKind.Description));
            Assert.Equal("24690", Detail(values, "B2", DetailKind.RawValue));
            Assert.Equal("12,5 rpm (B3)", Detail(values, "B2", DetailKind.Minimum));
            Assert.Equal("600 rpm", Detail(values, "B2", DetailKind.Maximum));
            Assert.Equal("0,5 rpm", Detail(values, "B2", DetailKind.Step));
            Assert.Equal("50 rpm", Detail(values, "B2", DetailKind.Default));
            Assert.Equal("65535 – Off", Detail(values, "B2", DetailKind.SpecialValues));
            Assert.Equal("Only for experts", Detail(values, "B2", DetailKind.VisibleIf));
            Assert.Equal("0 – Simple" + Environment.NewLine + "1 – Expert", Detail(values, "B1", DetailKind.Options));
            Assert.Equal("Simple", Detail(values, "B1", DetailKind.Default));
            Assert.Equal("3 – Stop", Detail(values, "IO", DetailKind.BitsSet));
            Assert.Null(Detail(values, "B1", DetailKind.Minimum));
            Assert.Empty(values.GetDetails(Find("Motor")));
            Assert.Equal("? (B3)", Detail(Create(null), "B2", DetailKind.Minimum));
        }
    }
}
