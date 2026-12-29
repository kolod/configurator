using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Values;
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

        private static readonly DeviceDescription WithDefaults = ValueFixtures.Device(
            "NUM type: uint16, display: { divisor: 10, decimals: 1 }, default: 5",
            "DEC type: uint16",
            "REF type: uint16, display: { decimals: { parameter: \"DEC\" }, scaleByDecimals: true }, default: 1.5",
            "OPT type: uint16, options: [ { value: 3, name: A }, { value: 4, name: B } ], default: 3",
            "SPEC type: uint16, special: [ { value: 0xFFFF, name: Off } ], default: { special: 0xFFFF }",
            "BOOL type: bool, default: true",
            "BOPT type: bool, options: [ { value: 0, name: No }, { value: 1, name: Yes } ], default: 1",
            "BITS type: bits16, bits: { 0: Start }, default: 5",
            "TEXT type: text, length: 4, default: ab",
            "FLT type: float32, display: { decimals: 2 }, default: 1.5",
            "NONE type: uint16",
            "LIM type: uint16, max: 10, default: 5",
            "CODE type: uint16, flags: [secret], default: 5",
            "MEAS type: uint16, flags: [volatile], default: 5");

        private static Row FindIn(DeviceDescription description, string name)
        {
            var tree = new RowTree(description);
            tree.OpenAll();
            return tree.Rows.Single(r => r.ToString() == name);
        }

        private static RowValues WithSource(params (string Key, object Value)[] values) =>
            new RowValues(WithDefaults) { Source = SourceOf(values), Culture = CultureInfo.InvariantCulture };

        private static Source SourceOf(params (string Key, object Value)[] values) =>
            new Source(values.ToDictionary(v => ArchiveFixtures.Key(v.Key), v => ValueFixtures.Raw(v.Value)));

        [Theory]
        [InlineData("NUM", 50, 51)]
        [InlineData("OPT", 3, 4)]
        [InlineData("OPT", 3, 9)] // no option
        [InlineData("SPEC", 0xFFFF, 1)]
        [InlineData("BOOL", true, false)]
        [InlineData("BOPT", true, false)]
        [InlineData("BITS", 5, 4)]
        [InlineData("TEXT", "ab", "abc")]
        [InlineData("FLT", 1.5f, 1.25f)]
        public void AValueThatIsNotTheDefaultOne(string name, object same, object other)
        {
            var row = FindIn(WithDefaults, name);
            Assert.False(WithSource((name, same)).Get(row).IsNotDefault);
            Assert.True(WithSource((name, other)).Get(row).IsNotDefault);
            Assert.False(WithSource().Get(row).IsNotDefault);

            // Each of two values for itself.
            var values = WithSource((name, same));
            values.SecondSource = SourceOf((name, other));
            Assert.Equal((false, true), (values.Get(row).IsNotDefault, values.Get(row).Second.IsNotDefault));
            (values.Source, values.SecondSource) = (values.SecondSource, values.Source);
            Assert.Equal((true, false), (values.Get(row).IsNotDefault, values.Get(row).Second.IsNotDefault));
        }

        [Fact]
        public void TheScaleOfADefaultValueIsThatOfTheSameSource()
        {
            var row = FindIn(WithDefaults, "REF");
            Assert.False(WithSource(("REF", 15), ("DEC", 1)).Get(row).IsNotDefault);
            Assert.True(WithSource(("REF", 15), ("DEC", 2)).Get(row).IsNotDefault);
            Assert.False(WithSource(("REF", 150), ("DEC", 2)).Get(row).IsNotDefault);
            var values = WithSource(("REF", 15), ("DEC", 1));
            values.SecondSource = SourceOf(("REF", 15), ("DEC", 2));
            Assert.Equal((false, true), (values.Get(row).IsNotDefault, values.Get(row).Second.IsNotDefault));
            // Neither an unknown scale nor one that cannot express the default value says anything.
            Assert.False(WithSource(("REF", 16)).Get(row).IsNotDefault);
            Assert.False(WithSource(("REF", 16), ("DEC", 0)).Get(row).IsNotDefault);
        }

        [Fact]
        public void NothingIsSaidAboutTheDefaultOfOtherValues()
        {
            foreach (var name in new[] { "NONE", "CODE", "MEAS" })
                Assert.False(WithSource((name, 7)).Get(FindIn(WithDefaults, name)).IsNotDefault, name);
            var readOnly = Descriptions.DescriptionFixtures.ReadText(ValueFixtures.Text("RO type: uint16, default: 5").Replace("access: read-write, type: uint16, default: 5", "access: read, type: uint16, default: 5")).Value;
            Assert.True(readOnly.Find("RO").IsDiagnostic);
            Assert.False(new RowValues(readOnly) { Source = SourceOf(("RO", 7)) }.Get(FindIn(readOnly, "RO")).IsNotDefault);

            var row = FindIn(WithDefaults, "NUM");
            var source = SourceOf(("NUM", 7));
            var values = new RowValues(WithDefaults) { Source = source };
            source.AreOld = true;
            Assert.Equal((RowState.Old, true), (values.Get(row).State, values.Get(row).IsNotDefault));
            source.Waiting = "NUM";
            Assert.Equal((RowState.Waiting, false), (values.Get(row).State, values.Get(row).IsNotDefault));
        }

        [Fact]
        public void AnEntryThatIsNotSavedIsComparedToo()
        {
            var version = new ValueVersion(WithDefaults, ArchiveFixtures.Time, ValueOrigin.Device, "1", new Dictionary<ItemKey, RawValue>
            {
                [ArchiveFixtures.Key("LIM")] = RawValue.FromInteger(5)
            });
            var edits = new OfflineEdits(version);
            var values = new RowValues(WithDefaults) { Source = edits };
            var row = FindIn(WithDefaults, "LIM");
            Assert.False(values.Get(row).IsNotDefault);
            edits.Set(row.Key, RawValue.FromInteger(6));
            Assert.Equal((RowMarks.Edited, true), (values.Get(row).Marks, values.Get(row).IsNotDefault));
            edits.Set(row.Key, RawValue.FromInteger(11));
            Assert.Equal((RowMarks.Edited | RowMarks.Invalid, true), (values.Get(row).Marks, values.Get(row).IsNotDefault));
        }

        [Fact]
        public void TheAccessOfEveryKindOfRow()
        {
            var yaml = WorkspaceFixtures.Yaml.Replace("name: Decimals, ", "name: Decimals, writeIf: expert, ").Replace("name: Motor data, ", "name: Motor data, writeIf: expert, ");
            var result = Descriptions.DescriptionFixtures.ReadText(yaml);
            Assert.Empty(result.Problems);
            var tree = new RowTree(result.Value);
            tree.SetValues(ValueLookup.Empty, new[] { ArchiveFixtures.Key("OLD") });
            tree.OpenAll();
            var expected = new Dictionary<string, RowAccess>
            {
                ["B3"] = RowAccess.ReadOnly, ["IO"] = RowAccess.ReadOnly, ["T"] = RowAccess.ReadOnly,
                ["B4"] = RowAccess.Restricted, ["M2[1]"] = RowAccess.Restricted, ["M2[2]"] = RowAccess.Restricted
            };
            Assert.All(tree.Rows, r => Assert.Equal((r.ToString(), expected.TryGetValue(r.ToString(), out var access) ? access : RowAccess.Usual), (r.ToString(), r.Access)));
            Assert.Contains(tree.Rows, r => r.ToString() == "OLD");
            Assert.Contains(tree.Rows, r => r.ToString() == "M2");
        }
    }
}
