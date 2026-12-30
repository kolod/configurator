using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Routing;
using Xunit;

namespace Configurator.Core.Tests.Routing
{
    public class RouterKeyTests
    {
        private const string Characters = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

        private static bool IsKey(string text) => RouterKey.TryParse(text, out _);

        [Fact]
        public void NewKeysAreRandomAndReadable()
        {
            var keys = Enumerable.Range(0, 1000).Select(i => RouterKey.Create().Text).ToList();
            Assert.All(keys, k => Assert.Matches("^([0-9A-HJKMNP-TV-Z]{4}-){4}[0-9A-HJKMNP-TV-Z]{4}$", k));
            Assert.Equal(1000, keys.Distinct().Count());
            Assert.All(keys, k => Assert.True(IsKey(k)));
            for (var i = 0; i < 24; i++)
                if (i % 5 != 4)
                    Assert.Equal(Characters, string.Concat(keys.Select(k => k[i]).Distinct().OrderBy(c => c)));
        }

        [Fact]
        public void TheWayOfWritingDoesNotMatter()
        {
            var key = Find(k => k.Contains("1") && k.Contains("0"));
            foreach (var text in new[]
            {
                key.Text.ToLowerInvariant(), key.Text.Replace("-", ""), " " + key.Text.Replace('-', ' ') + " ", key.Text.Replace('1', 'I'), key.Text.Replace('1', 'l'),
                key.Text.Replace('0', 'O'), key.Text.Replace('0', 'o'), key.Text.Replace("-", " - ")
            })
            {
                Assert.True(RouterKey.TryParse(text, out var read), text);
                Assert.Equal((key.Text, key.Password), (read.Text, read.Password));
            }

            Assert.Equal(key.Text.Replace("-", ""), key.Password);
        }

        private static RouterKey Find(Func<string, bool> condition) =>
            Enumerable.Range(0, 100000).Select(i => RouterKey.Create()).First(k => condition(k.Text));

        /// <summary>A key is read out by phone; one wrong or two exchanged characters are noticed at once.</summary>
        [Fact]
        public void TypingMistakesAreNoticed()
        {
            var key = RouterKey.Create().Password;
            for (var i = 0; i < key.Length; i++)
            {
                foreach (var other in Characters.Where(c => c != key[i]))
                    Assert.False(IsKey(key.Substring(0, i) + other + key.Substring(i + 1)));
                for (var j = i + 1; j < key.Length; j++)
                    if (key[i] != key[j])
                        Assert.False(IsKey(key.Substring(0, i) + key[j] + key.Substring(i + 1, j - i - 1) + key[i] + key.Substring(j + 1)));
            }
        }

        public static IEnumerable<object[]> Others => new[] { null, "", "password", "0000", "U", new string('A', 19), new string('0', 21), new string('Ä', 20), "٠٠٠٠٠٠٠٠٠٠٠٠٠٠٠٠٠٠٠٠" }.Select(t => new object[] { t });

        [Theory]
        [MemberData(nameof(Others))]
        public void OtherTextsAreNoKeys(string text) => Assert.False(IsKey(text));

        /// <summary>For builders of other routers (research R-2).</summary>
        [Fact]
        public void TheCheckCharacterIsAsDocumented() => Assert.True(IsKey("0123-4567-89AB-CDEF-GHJT"));

        /// <summary>It would come into messages and records otherwise (FR-017a).</summary>
        [Fact]
        public void TheKeyIsNotInItsDescription()
        {
            var key = RouterKey.Create();
            Assert.DoesNotContain(key.Text, key.ToString());
            Assert.DoesNotContain(key.Password, key.ToString());
        }
    }
}
