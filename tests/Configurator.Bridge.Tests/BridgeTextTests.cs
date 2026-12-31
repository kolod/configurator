using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Configurator.App.Localization;
using Configurator.Core.Bridging;
using Configurator.Core.Resources;
using Configurator.Core.Tests.Bridging;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Bridge.Tests
{
    /// <summary>The texts of the bridge program (FR-035).</summary>
    [Collection(nameof(AppText))]
    public class BridgeTextTests
    {
        public static IEnumerable<object[]> Languages => TextTables.Languages.Select(l => new object[] { l });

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
                Assert.Equal(Find(english[key], @"\{\d\}"), Find(table[key], @"\{\d\}"));
                // The arguments are not translated.
                Assert.Equal(Find(english[key], @"--[a-z-]+"), Find(table[key], @"--[a-z-]+"));
                Assert.Equal(english[key].Contains("&"), table[key].Contains("&"));
                Assert.Equal(english[key].Count(c => c == '\n'), table[key].Count(c => c == '\n'));
            }
        }

        private static IEnumerable<string> Find(string text, string pattern) =>
            Regex.Matches(text, pattern).Cast<Match>().Select(m => m.Value).OrderBy(m => m, StringComparer.Ordinal);

        private static IEnumerable<string> ReadSources() =>
            Directory.GetFiles(Path.Combine(DescriptionFixtures.OutputFolder, "Sources"), "*.cs").Select(f => Regex.Replace(File.ReadAllText(f), @"^\s*//.*$", "", RegexOptions.Multiline));

        [Fact]
        public void EveryTextIsUsed()
        {
            var sources = string.Concat(ReadSources());
            Assert.Equal("", string.Join(" ", AppText.GetTable("en").Keys.Where(k => !sources.Contains("\"" + k + "\""))));
        }

        /// <summary>A literal with letters must be the name of a text; arguments, formats and libraries of Windows do not depend on the language.</summary>
        [Fact]
        public void NoTextStandsInTheCode()
        {
            var keys = AppText.GetTable("en").Keys;
            var literals = ReadSources().SelectMany(s => Regex.Matches(s, "\"((?:[^\"\\\\]|\\\\.)*)\"").Cast<Match>()).Select(m => m.Groups[1].Value).ToList();
            Assert.True(literals.Count > 30);
            Assert.DoesNotContain(literals, l => l.Any(char.IsLetter) && !keys.Contains(l) && !l.StartsWith("--", StringComparison.Ordinal) && !new[] { "yyyy-MM-dd HH:mm:ss ", "HH:mm:ss", "kernel32.dll" }.Contains(l));
        }

        /// <summary>The window names the values for another agent in its language, the command line in English.</summary>
        [Fact]
        public void EveryGeneralValueHasItsName()
        {
            var settings = LocalBridge.CreateSettings();
            var names = AgentSettings.GetGeneral(settings).Select(v => v.Key).ToList();
            var texts = AppText.GetTable("en").Where(t => t.Key.StartsWith("General_", StringComparison.Ordinal)).ToDictionary(t => t.Key.Substring(8), t => t.Value.TrimEnd(':'));
            Assert.Equal(new[] { "Address", "HeaderField", "HeaderValue", "Token", "Certificate", "Fingerprint" }.Select(k => texts[k]), names);
            Assert.Equal(names.Count, texts.Count);
        }

        /// <summary>A console of Windows has 120 columns without being changed.</summary>
        [Theory]
        [MemberData(nameof(Languages))]
        public void TheExplanationIsShort(string language) =>
            Assert.All(AppText.GetTable(language)["Usage"].Split('\n'), l => Assert.InRange(l.TrimEnd().Length, 0, 120));
    }
}
