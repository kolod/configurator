using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Configurator.App.Localization;
using Configurator.Core.Agents;
using Configurator.Core.Archives;
using Configurator.Core.Interfaces;
using Configurator.Core.Resources;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.App.Tests
{
    [Collection(nameof(WindowTests))]
    public class AppTextTests
    {
        public static IEnumerable<object[]> Languages => TextTables.Languages.Select(l => new object[] { l });

        /// <summary>The codes that have a text; for a code without one the window has another text or none.</summary>
        private static readonly Enum[] Codes = Enum.GetValues(typeof(ValueOrigin)).Cast<Enum>()
            .Concat(Enum.GetValues(typeof(DetailKind)).Cast<Enum>())
            .Concat(Enum.GetValues(typeof(MissingStep)).Cast<Enum>().Where(m => !m.Equals(MissingStep.None)))
            .Concat(Enum.GetValues(typeof(RowResult)).Cast<Enum>().Where(r => !r.Equals(RowResult.None)))
            .Concat(new[] { typeof(ConnectionState), typeof(WorkspaceDisplay), typeof(ComparisonMode), typeof(IdentityProperty), typeof(IdentityState), typeof(DeviceKind) }.SelectMany(t => Enum.GetValues(t).Cast<Enum>()))
            .Concat(Enum.GetValues(typeof(WorkspaceOperation)).Cast<Enum>().Where(o => !o.Equals(WorkspaceOperation.None)))
            .Concat(Enum.GetValues(typeof(RouteKind)).Cast<Enum>().Where(k => !k.Equals(RouteKind.Router)))
            .Concat(new Enum[] { DescriptionPlace.Shipped, AccessFailureKind.PortInUse, AccessFailureKind.AddressNotAvailable, AccessFailureKind.Other })
            .Concat(new[] { typeof(AccessState), typeof(AgentWorkKind) }.SelectMany(t => Enum.GetValues(t).Cast<Enum>()))
            .Concat(Enum.GetValues(typeof(AgentFunctions)).Cast<Enum>().Where(f => !f.Equals(AgentFunctions.None) && !f.Equals(AgentFunctions.All)))
            .Concat(Enum.GetValues(typeof(EditObstacle)).Cast<Enum>().Where(o => !o.Equals(EditObstacle.None)))
            .Concat(Enum.GetValues(typeof(SaveTarget)).Cast<Enum>())
            .Concat(Enum.GetValues(typeof(RowState)).Cast<Enum>().Where(s => !s.Equals(RowState.Normal) && !s.Equals(RowState.NoValue))).ToArray();

        /// <summary>Not texts of a language: formats of times, frames as in "8N1", the folder next to the program.</summary>
        private static readonly string[] Literals = { "g", "HH:mm:ss.fff", "8N1", "8E1", "8O1", "8N2", "8E2", "8O2", "devices", "UpdateLast_Loss_" };

        [Theory]
        [MemberData(nameof(Languages))]
        public void EveryLanguageHasTheSameTextsAndPlaces(string language)
        {
            var table = AppText.GetTable(language);
            var english = AppText.GetTable("en");
            Assert.Equal(english.Keys.OrderBy(k => k, StringComparer.Ordinal), table.Keys.OrderBy(k => k, StringComparer.Ordinal));
            foreach (var key in table.Keys)
            {
                Assert.False(string.IsNullOrWhiteSpace(table[key]), key);
                Assert.Equal(Places(english[key]), Places(table[key]));
                Assert.Equal(english[key].Contains("&"), table[key].Contains("&"));
                Assert.Equal(english[key].Count(c => c == '\n'), table[key].Count(c => c == '\n'));
            }
        }

        /// <summary>The line ends of the tables depend on how git has checked them out.</summary>
        [Theory]
        [MemberData(nameof(Languages))]
        public void LineEndsAreThoseOfWindows(string language)
        {
            var texts = AppText.GetTable(language).Values.Where(t => t.Contains("\n")).ToList();
            Assert.NotEmpty(texts);
            Assert.All(texts, t => Assert.DoesNotMatch("(?<!\r)\n|\r\r", t));
        }

        private static IEnumerable<string> Places(string text) =>
            Regex.Matches(text, @"\{\d\}").Cast<Match>().Select(m => m.Value).OrderBy(m => m);

        [Fact]
        public void EveryCodeHasAText()
        {
            AppText.SetLanguage("en");
            Assert.All(Codes, c => Assert.NotEmpty(AppText.Get(c)));
        }

        [Fact]
        public void EveryTextIsUsed()
        {
            var sources = string.Concat(ReadSources().Select(s => s.Text));
            var codes = new HashSet<string>(Codes.Select(c => c.GetType().Name + "_" + c)
                .Concat(Enum.GetNames(typeof(ValueOrigin)).Select(o => "UpdateLast_Loss_" + o)));
            Assert.All(codes, c => Assert.True(AppText.GetTable("en").ContainsKey(c), c));
            var unused = AppText.GetTable("en").Keys.Where(k => !codes.Contains(k) && !sources.Contains("\"" + k + "\"") && !k.StartsWith("ItemFlags_", StringComparison.Ordinal));
            Assert.Equal("", string.Join(" ", unused));
        }

        [WindowFact]
        public void TheAuthorIsNamed() => WindowThread.Run(() =>
        {
            using (var dialog = new Forms.AboutDialog())
                Assert.Contains("Oleksandr Kolodkin", dialog.Heading);
        });

        [Fact]
        public void LanguagesHaveNames() => Assert.Equal(TextTables.Languages, AppText.Languages.Select(l => l.Key));

        [Theory]
        [InlineData("uk", "uk")]
        [InlineData("ja-JP", "ja")]
        [InlineData("it-IT", "en")]
        [InlineData("", "en")]
        public void OtherLanguagesGiveEnglish(string requested, string expected)
        {
            AppText.SetLanguage(expected == "en" ? "de" : "en");
            var changes = 0;
            EventHandler handler = (sender, e) => changes++;
            AppText.Changed += handler;
            AppText.SetLanguage(requested);
            AppText.SetLanguage(requested);
            AppText.Changed -= handler;
            Assert.Equal(expected, AppText.Language);
            Assert.Equal(1, changes);
        }

        /// <summary>A literal with letters in a window must be the name of a text.</summary>
        [Fact]
        public void NoTextStandsInTheCodeOfWindows()
        {
            var keys = AppText.GetTable("en").Keys;
            var sources = ReadSources().ToList();
            Assert.True(sources.Count > 5);
            var found = new List<string>();
            foreach (var (name, text) in sources)
            {
                foreach (Match match in Regex.Matches(text, "(\\$?)\"((?:[^\"\\\\]|\\\\.)*)\""))
                {
                    var literal = match.Groups[2].Value;
                    // Without places and escape sequences.
                    var words = Regex.Replace(match.Groups[1].Value == "$" ? Regex.Replace(literal, @"\{[^}]*\}", "") : literal, @"\\.", "");
                    if (!Literals.Contains(words) && words.Any(char.IsLetter) && !keys.Contains(literal))
                        found.Add(name + ": " + literal);
                }
            }

            Assert.Empty(found);
        }

        private static IEnumerable<(string Name, string Text)> ReadSources() =>
            Directory.GetFiles(Path.Combine(DescriptionFixtures.OutputFolder, "Sources"), "*.cs")
                .Select(f => (Path.GetFileName(f), Regex.Replace(File.ReadAllText(f), @"^\s*//.*$", "", RegexOptions.Multiline)));
    }
}
