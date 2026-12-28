using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Configurator.Core.Problems;
using Xunit;

namespace Configurator.Core.Tests.Descriptions
{
    /// <summary>Each file has one mistake; its first line names the expected code and line.</summary>
    public class BadDescriptionTests
    {
        private static string Folder => DescriptionFixtures.PathOf("BadDescriptions");

        public static IEnumerable<object[]> Files =>
            Directory.GetFiles(Folder, "*.yaml").Select(f => new object[] { Path.GetFileName(f) });

        [Theory]
        [MemberData(nameof(Files))]
        public void IsReportedOnceAtItsLine(string file)
        {
            var path = Path.Combine(Folder, file);
            var expected = Regex.Match(File.ReadLines(path).First(), @"^# expect: ([a-z-]+) @(\d+)$");
            Assert.True(expected.Success);
            var result = DescriptionFixtures.ReadFile(path);
            Assert.True(result.Problems.Count == 1, DescriptionFixtures.Describe(result));
            var problem = result.Problems[0];
            Assert.Equal(expected.Groups[1].Value, ProblemText.KeyOf(problem.Code));
            Assert.Equal(int.Parse(expected.Groups[2].Value, CultureInfo.InvariantCulture), problem.Line);
            Assert.Equal(problem.Severity == Severity.Error, result.Value == null);
            foreach (var language in ProblemText.Languages)
                Assert.DoesNotContain("?", ProblemText.Get(problem, language)); // "?" stands for a missing argument
        }
    }
}
