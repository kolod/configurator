using System.Collections.Generic;
using Configurator.Core.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Descriptions
{
    public class LocalizedTextTests
    {
        private static LocalizedText Text(params string[] pairs)
        {
            var list = new List<KeyValuePair<string, string>>();
            for (var i = 0; i < pairs.Length; i += 2)
                list.Add(new KeyValuePair<string, string>(pairs[i], pairs[i + 1]));
            return new LocalizedText(list);
        }

        [Theory]
        [InlineData("uk", "Двигун")]
        [InlineData("uk-UA", "Двигун")]
        [InlineData("de", "Motor")]
        [InlineData(null, "Motor")]
        public void PrefersLanguageThenEnglish(string language, string expected) =>
            Assert.Equal(expected, Text("uk", "Двигун", "en", "Motor").Get(language));

        [Fact]
        public void WithoutEnglishUsesTheFirstLanguage() =>
            Assert.Equal("Двигун", Text("uk", "Двигун", "de", "Motor").Get("fr"));

        [Fact]
        public void OneTextIsUsedForEveryLanguage() =>
            Assert.Equal("Motor", new LocalizedText("Motor").Get("ja"));
    }
}
