using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Configurator.Core.Tests.Descriptions
{
    /// <summary>People copy the example of the contract, so it must be valid as it stands there.</summary>
    public class ContractExampleTests
    {
        [Fact]
        public void SmallestDescriptionHasNoProblems()
        {
            var contract = File.ReadAllText(Path.Combine(DescriptionFixtures.OutputFolder, "contracts", "device-description.md"));
            var example = Regex.Match(contract, @"^## Smallest valid description\s+```yaml\r?\n(.*?)^```",
                RegexOptions.Multiline | RegexOptions.Singleline);
            Assert.True(example.Success);
            var result = DescriptionFixtures.ReadText(example.Groups[1].Value);
            Assert.True(result.Problems.Count == 0, DescriptionFixtures.Describe(result));
            Assert.Equal("1", Assert.Single(result.Value.Items).Key.ToString());
        }
    }
}
