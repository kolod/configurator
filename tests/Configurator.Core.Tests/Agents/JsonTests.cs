using System;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Configurator.Core.Agents;
using Xunit;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>JSON from agents and for them (research R-9 of specs/008-mcp-server).</summary>
    public class JsonTests
    {
        private static JsonTree Parse(string json) => JsonTree.Parse(Encoding.UTF8.GetBytes(json));

        [Theory]
        [InlineData("\"a\\\"\\\\\\/\\b\\f\\n\\r\\tz\"", "a\"\\/\b\f\n\r\tz")]
        [InlineData("\"\\u0416\\u00e9\"", "Жé")]
        [InlineData("\"\\ud83d\\ude00\"", "😀")]
        [InlineData("\"😀 Ж\"", "😀 Ж")]
        [InlineData("\"\\u0000\\u001f\"", "\0\u001f")]
        [InlineData("\"\\u2028\"", "\u2028")]
        [InlineData("\"\"", "")]
        [InlineData("\" <a> & ]]> \"", " <a> & ]]> ")]
        public void ReadsTexts(string json, string expected)
        {
            var tree = Parse(json);
            Assert.Equal((JsonKind.Text, expected), (tree.Kind, tree.Text));
            Assert.Equal(expected, Parse(tree.ToString()).Text);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-12.5e+3")]
        [InlineData("123456789012345678901234567890")]
        public void KeepsNumbersAsTheyAre(string json)
        {
            var tree = Parse(json);
            Assert.Equal((JsonKind.Number, json), (tree.Kind, tree.Text));
            Assert.Equal(json, tree.ToString());
        }

        [Fact]
        public void ReadsObjectsAndLists()
        {
            var tree = Parse(" { \"a b\" : [ 1 , \"x\" , null , true , false , { } , [ ] ] , \"\" : 2, \"a:item\": 3, \"Ж\" : { \"item\" : {\"type\":\"object\"} } } ");
            Assert.Equal(new[] { "a b", "", "a:item", "Ж" }, tree.Members.Select(m => m.Key));
            Assert.Equal(new[] { JsonKind.Number, JsonKind.Text, JsonKind.Null, JsonKind.Boolean, JsonKind.Boolean, JsonKind.Object, JsonKind.List }, tree["a b"].Items.Select(i => i.Kind));
            Assert.Equal((true, false), (tree["a b"].Items[3].IsTrue, tree["a b"].Items[4].IsTrue));
            Assert.Equal("object", tree["Ж"]["item"]["type"].Text);
            Assert.Null(tree["c"]);
            Assert.Equal("{\"a b\":[1,\"x\",null,true,false,{},[]],\"\":2,\"a:item\":3,\"Ж\":{\"item\":{\"type\":\"object\"}}}", tree.ToString());
        }

        [Theory]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("{")]
        [InlineData("{\"a\":1")]
        [InlineData("{\"a\":1}}")]
        [InlineData("{\"a\":1} {}")]
        [InlineData("{\"a\":1} x")]
        [InlineData("{\"a\":1,}")]
        [InlineData("{\"a\" 1}")]
        [InlineData("{a:1}")]
        [InlineData("{'a':1}")]
        [InlineData("[1,]")]
        [InlineData("[1 2]")]
        [InlineData("01")]
        [InlineData("+1")]
        [InlineData("1.")]
        [InlineData(".5")]
        [InlineData("1.2.3")]
        [InlineData("-")]
        [InlineData("NaN")]
        [InlineData("tru")]
        [InlineData("True")]
        [InlineData("undefined")]
        [InlineData("\"\\x\"")]
        [InlineData("\"\\u12\"")]
        [InlineData("\"a")]
        [InlineData("{\"a\":1,\"a\":2}")]
        [InlineData("{\"b\":{\"x y\":1,\"\\u0078 y\":2}}")]
        [InlineData("\"\\u 12a\"")]
        [InlineData("\"a\tb\"")]
        [InlineData("\0")]
        [InlineData("1\0")]
        [InlineData("\"a\0")]
        [InlineData("\uFEFF{}")]
        [InlineData("\u00A01")]
        public void RefusesWhatIsNoJson(string json) => Assert.Throws<FormatException>(() => Parse(json));

        [Fact]
        public void RefusesWhatIsNoText()
        {
            Assert.Throws<FormatException>(() => JsonTree.Parse(new byte[] { 0x22, 0xFF, 0xFE, 0x22 }));
            Assert.Throws<FormatException>(() => JsonTree.Parse(new byte[] { 0x22, 0xC3, 0x22 }));
        }

        [Fact]
        public void HasLimits()
        {
            string Nest(int depth) => string.Concat(Enumerable.Repeat("[", depth)) + string.Concat(Enumerable.Repeat("]", depth));
            Assert.Equal(JsonKind.List, Parse(Nest(JsonTree.MaxDepth)).Kind);
            Assert.Throws<FormatException>(() => Parse(Nest(JsonTree.MaxDepth + 1)));
            Assert.Throws<FormatException>(() => Parse(Nest(200000)));
            string List(int count) => "[" + string.Join(",", Enumerable.Repeat("1", count)) + "]";
            Assert.Equal(JsonTree.MaxValues - 1, Parse(List(JsonTree.MaxValues - 1)).Items.Count);
            Assert.Throws<FormatException>(() => Parse(List(JsonTree.MaxValues)));
            Assert.Equal(1000000, Parse("\"" + new string('x', 1000000) + "\"").Text.Length);
            Assert.Throws<FormatException>(() => Parse("\"" + new string('x', JsonTree.MaxBytes) + "\""));
        }

        /// <summary>Whatever comes, there is a tree or this one exception.</summary>
        [Fact]
        public void DamagedBytesAreOnlyRefused()
        {
            var random = new Random(8);
            var good = Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":17,\"method\":\"tools/call\",\"params\":{\"name\":\"read_parameters\",\"arguments\":{\"numbers\":[\"P1\",\"\\ud83d\\ude00\"],\"x\":[-1.5e3,true,null,{}]}}}");
            for (var i = 0; i < 20000; i++)
            {
                byte[] bytes;
                if (i % 4 == 0)
                    random.NextBytes(bytes = new byte[random.Next(40)]);
                else
                {
                    bytes = (byte[])good.Clone();
                    for (var n = random.Next(4); n >= 0; n--)
                        bytes[random.Next(bytes.Length)] = i % 2 == 0 ? (byte)random.Next(256) : (byte)"{}[]\",:\\u0-. e"[random.Next(14)];
                    if (i % 3 == 0)
                        bytes = bytes.Take(random.Next(bytes.Length)).ToArray();
                }

                try
                {
                    var text = JsonTree.Parse(bytes).ToString();
                    Assert.Equal(text, Parse(text).ToString());
                }
                catch (FormatException)
                {
                    // As it should be.
                }
            }
        }

        /// <summary>Checked by another reader; one line, because an event stream and the log need that.</summary>
        [Fact]
        public void WritesOneLine()
        {
            var tree = new JsonTree { { "text", "a\r\n\u2028\u0085\t\"\\ \ud83d\ude00 \ud83d" }, { "nothing", (string)null }, { "yes", true }, { "number", -5L }, { "real", 0.5 }, { "list", JsonTree.List(new[] { "a", "b" }) },
                { "empty", new JsonTree() } };
            var json = tree.ToString();
            Assert.DoesNotContain(json, c => char.IsControl(c) || c == '\u2028' || c == '\u2029');
            var read = new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string, object>>(json);
            Assert.Equal("a\r\n\u2028\u0085\t\"\\ \ud83d\ude00 \ufffd", read["text"]);
            Assert.Equal((null, true, -5, 0.5m), (read["nothing"], read["yes"], read["number"], read["real"]));
            Assert.Equal("{\"text\":", json.Substring(0, 8));
            Assert.EndsWith("\"list\":[\"a\",\"b\"],\"empty\":{}}", json);
        }
    }
}
