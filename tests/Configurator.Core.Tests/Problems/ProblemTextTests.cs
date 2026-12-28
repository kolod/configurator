using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Configurator.Core.Problems;
using Xunit;

namespace Configurator.Core.Tests.Problems
{
    public class ProblemTextTests
    {
        public static IEnumerable<object[]> Languages => ProblemText.Languages.Select(l => new object[] { l });

        [Fact]
        public void HasSixLanguages() =>
            Assert.Equal(new[] { "de", "en", "es", "fr", "ja", "uk" }, ProblemText.Languages.OrderBy(l => l));

        [Theory]
        [MemberData(nameof(Languages))]
        public void EveryCodeAndTermHasTextWithTheSamePlaceholders(string language)
        {
            var table = ProblemText.GetTable(language);
            var english = ProblemText.GetTable("en");
            var expected = Enum.GetValues(typeof(ProblemCode)).Cast<ProblemCode>().Select(ProblemText.KeyOf)
                .Concat(Enum.GetValues(typeof(Term)).Cast<Term>().Select(ProblemText.KeyOf))
                .OrderBy(k => k, StringComparer.Ordinal);
            Assert.Equal(expected, table.Keys.OrderBy(k => k, StringComparer.Ordinal));
            foreach (var key in table.Keys)
            {
                Assert.False(string.IsNullOrWhiteSpace(table[key]), key);
                Assert.True(Placeholders(english[key]).SetEquals(Placeholders(table[key])), key);
            }
        }

        private static HashSet<string> Placeholders(string text) =>
            new HashSet<string>(Regex.Matches(text, @"\{\d\}").Cast<Match>().Select(m => m.Value));

        [Fact]
        public void FormatsArgumentsAndTermsInTheLanguage()
        {
            var problem = new Problem(Severity.Error, ProblemCode.WrongType, "f.yaml", 3, 5, "P1", "min", Term.Number);
            Assert.Contains("min", ProblemText.Get(problem, "uk"));
            Assert.Contains(ProblemText.GetTable("uk")[ProblemText.KeyOf(Term.Number)], ProblemText.Get(problem, "uk"));
            Assert.Contains(ProblemText.GetTable("en")[ProblemText.KeyOf(Term.Number)], ProblemText.Get(problem, "en"));
        }

        [Fact]
        public void FallsBackToEnglish()
        {
            var problem = new Problem(Severity.Error, ProblemCode.NoVersions, "f", null, null, null);
            Assert.Equal(ProblemText.Get(problem, "en"), ProblemText.Get(problem, "it"));
            Assert.Equal(ProblemText.Get(problem, "uk"), ProblemText.Get(problem, "uk-UA"));
        }

        [Fact]
        public void MissingArgumentsDoNotThrow() =>
            Assert.NotEmpty(ProblemText.Get(new Problem(Severity.Error, ProblemCode.OutOfRange, "f", null, null, null), "en"));

        [Fact]
        public void ListIsLimitedButRemembersErrors()
        {
            var list = new ProblemList("f");
            for (var i = 1; i <= 300; i++)
                list.Add(Severity.Warning, ProblemCode.SameAddress, i, 1, null);
            list.Add(Severity.Error, ProblemCode.Syntax, 1, 1, null);
            Assert.Equal(ProblemList.MaxItems, list.Items.Count);
            Assert.True(list.HasErrors);
        }

        [Fact]
        public void TheSameMistakeAtOnePlaceIsListedOnce()
        {
            var list = new ProblemList("f");
            list.Add(Severity.Error, ProblemCode.UnknownField, 1, 1, "P[1]", "x");
            list.Add(Severity.Error, ProblemCode.UnknownField, 1, 1, "P[2]", "x");
            Assert.Equal("P[1]", Assert.Single(list.Items).Subject);
            Assert.Equal(2, list.ErrorCount);
            list.Add(Severity.Error, ProblemCode.UnknownField, 1, 1, "P[2]", "y");
            list.Add(Severity.Error, ProblemCode.UnknownField, 1, 2, "P[2]", "x");
            Assert.Equal(3, list.Items.Count);
        }

        [Fact]
        public void ProblemsWithoutAPositionAreAllListed()
        {
            var list = new ProblemList("f");
            list.Add(Severity.Error, ProblemCode.NoVersions, null, null, "a");
            list.Add(Severity.Error, ProblemCode.NoVersions, null, null, "b");
            Assert.Equal(2, list.Items.Count);
        }
    }
}
