using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Configurator.App.Localization;
using Configurator.Core.Resources;
using Xunit;

namespace Configurator.Router.Tests
{
    /// <summary>The texts of the router program (FR-027).</summary>
    [Collection(nameof(AppText))]
    public class RouterTextTests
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

        /// <summary>A console of Windows has 120 columns without being changed.</summary>
        [Theory]
        [MemberData(nameof(Languages))]
        public void TheExplanationIsShort(string language) =>
            Assert.All(AppText.GetTable(language)["Usage"].Split('\n'), l => Assert.InRange(l.TrimEnd().Length, 0, 120));
    }
}
