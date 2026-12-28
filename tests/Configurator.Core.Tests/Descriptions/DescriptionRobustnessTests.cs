using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Xunit;

namespace Configurator.Core.Tests.Descriptions
{
    /// <summary>No content may cause an exception or take unreasonably long (SC-006).</summary>
    public class DescriptionRobustnessTests
    {
        private static readonly string[] Fragments =
        {
            "[", "]", "{", "}", ":", ",", "\"", "- ", "\n", "  ", "\t", "#", "&a ", "*a", "!t ", "|", "0", "-1", "0xFFFFFFFF",
            "99999999999999999999999999999999", "true", "null", "~", "running", "P00.03", "[1]", "id: ", "bits32", "text", "float32", "[*]", "sub: ", "count: 9"
        };

        [Theory]
        [InlineData("relay.yaml", 1)]
        [InlineData("converter.yaml", 2)]
        [InlineData("block.yaml", 3)]
        public void RandomDamageIsOnlyReported(string file, int seed)
        {
            var random = new Random(seed);
            var original = DescriptionFixtures.DeviceText(file).Replace("\r\n", "\n");
            var lines = original.Split('\n');
            for (var i = 0; i < 1500; i++)
            {
                var text = new StringBuilder(original);
                for (var n = random.Next(1, 4); n > 0; n--)
                {
                    var position = random.Next(text.Length);
                    switch (random.Next(4))
                    {
                        case 0:
                            text.Remove(position, Math.Min(random.Next(1, 30), text.Length - position));
                            break;
                        case 1:
                            text.Insert(position, Fragments[random.Next(Fragments.Length)]);
                            break;
                        case 2:
                            text.Insert(position, "\n" + lines[random.Next(lines.Length)] + "\n");
                            break;
                        default:
                            text.Replace(": ", ": " + Fragments[random.Next(Fragments.Length)], position, Math.Min(40, text.Length - position));
                            break;
                    }
                }

                var yaml = text.ToString();
                ReadResult<DeviceDescription> result;
                try
                {
                    result = DescriptionFixtures.ReadText(yaml);
                }
                catch (Exception e)
                {
                    throw new InvalidDataException(e + Environment.NewLine + yaml);
                }

                Assert.Equal(result.Value == null, result.Problems.Any(p => p.Severity == Severity.Error));
                foreach (var problem in result.Problems)
                    Assert.NotEmpty(problem.ToString());
            }
        }

        [Theory]
        [InlineData("options")]
        [InlineData("conditions")]
        [InlineData("chain")]
        [InlineData("cycles")]
        [InlineData("groups")]
        public void LargeFilesAreReadInReasonableTime(string kind)
        {
            const int count = 10000;
            var head = new StringBuilder();
            string extra;
            switch (kind)
            {
                case "options":
                    head.Append("options:\n  big: [").Append(string.Join(", ", Enumerable.Range(0, 60000).Select(i => $"{{ value: {i}, name: N }}"))).Append("]\n");
                    extra = "options: big, default: 59999";
                    break;
                case "conditions":
                    head.Append("  many: { text: T, any: [").Append(string.Join(", ", Enumerable.Range(0, 60000).Select(i => "{ parameter: \"2\", equals: 1 }"))).Append("] }\n");
                    extra = "visibleIf: many, writeIf: many";
                    break;
                case "chain":
                    head.Append(string.Concat(Enumerable.Range(0, 60000).Select(i => $"  c{i}: c{i + 1}\n"))).Append("  c60000: delayMode\n");
                    extra = "visibleIf: c0, writeIf: c0";
                    break;
                case "cycles":
                    extra = "visibleIf: { any: [ { parameter: \"N0\", equals: 1 }, { parameter: \"N{1}\", equals: 1 } ] }";
                    break;
                default:
                    head.Append("groups: [").Append(string.Join(", ", Enumerable.Range(0, 60000).Select(i => $"{{ id: g{i}, name: N }}"))).Append("]\n");
                    extra = "group: g59999";
                    break;
            }

            var item = "  - { id: \"N{0}\", name: N, address: { modbus: { area: holding, register: 7 } }, type: uint16, access: read-write, " + extra + " }\n";
            var items = string.Concat(Enumerable.Range(0, count).Select(i => item.Replace("{0}", i.ToString()).Replace("{1}", ((i + 1) % count).ToString())));
            var source = DescriptionFixtures.DeviceText("relay.yaml").Replace("\r\n", "\n");
            var isCondition = kind == "conditions" || kind == "chain";
            var yaml = (isCondition ? source.Replace("\nparameters:", "\n" + head + "\nparameters:") : source.Replace("\nparameters:", "\n" + head + "parameters:")) + items;
            if (isCondition)
                yaml = yaml.Replace("Only in the delay mode }\n\n", "Only in the delay mode }\n");

            var watch = Stopwatch.StartNew();
            var result = DescriptionFixtures.ReadText(yaml);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), watch.Elapsed.ToString());
            Assert.DoesNotContain(result.Problems, p => p.Code == ProblemCode.Syntax);
            Assert.Equal(kind == "chain" || kind == "cycles", result.Value == null);
        }

        /// <summary>Subparameters repeat what is written once, so a small file must not become endless work.</summary>
        [Theory]
        [InlineData("options")]
        [InlineData("special")]
        [InlineData("text")]
        [InlineData("condition")]
        [InlineData("missing")]
        [InlineData("fields")]
        [InlineData("display")]
        [InlineData("individual special")]
        [InlineData("individual text")]
        [InlineData("many containers")]
        [InlineData("duplicates")]
        public void InheritedContentIsReadInReasonableTime(string kind)
        {
            var isIndividual = kind.StartsWith("individual", StringComparison.Ordinal);
            var sub = isIndividual
                ? "[" + string.Join(", ", Enumerable.Range(0, 19000).Select(i => $"{{ id: \"{i}\", order: 1 }}")) + "]"
                : "{ count: 19000, addressStep: 1 }";
            var list = string.Join(", ", Enumerable.Range(0, 100000).Select(i => $"{{ value: {i}, name: N }}"));
            string content;
            switch (kind.Replace("individual ", ""))
            {
                case "options":
                    content = $"type: uint32, options: [{list}], default: 99999";
                    break;
                case "special":
                    content = $"type: uint32, special: [{list}], default: {{ special: 99999 }}";
                    break;
                case "text":
                    content = "type: text, length: 9, default: \"" + new string('x', 4000000) + "\"";
                    break;
                case "condition":
                    content = "type: uint16, visibleIf: { any: [" + string.Join(", ", Enumerable.Repeat("{ parameter: \"X0[*]\", equals: 1 }", 60000)) + "] }";
                    break;
                case "missing":
                    content = "type: uint16, visibleIf: { any: [" + string.Join(", ", Enumerable.Repeat("{ parameter: \"Y[*]\", equals: 1 }", 90)) + "] }";
                    break;
                case "fields":
                    content = "type: uint16, " + string.Join(", ", Enumerable.Range(0, 200000).Select(i => $"f{i}: 1"));
                    break;
                case "display":
                    content = "type: float32, display: { " + string.Join(", ", Enumerable.Range(0, 200000).Select(i => $"f{i}: 1")) + " }";
                    break;
                default:
                    content = "type: uint16";
                    break;
            }

            var count = kind == "many containers" || kind == "duplicates" ? 40000 : 1;
            var yaml = DescriptionFixtures.DeviceText("relay.yaml") + string.Concat(Enumerable.Range(0, count).Select(i =>
                $"  - {{ id: \"X{(kind == "duplicates" ? 0 : i)}\", name: N, address: {{ modbus: {{ area: holding, register: 1000 }} }}, access: read-write, {content}, sub: {sub} }}\n"));
            Assert.True(yaml.Length < 8 * 1024 * 1024);

            var watch = Stopwatch.StartNew();
            var result = DescriptionFixtures.ReadText(yaml);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), watch.Elapsed.ToString());
            Assert.DoesNotContain(result.Problems, p => p.Code == ProblemCode.Syntax);
            Assert.Equal(kind == "options" || kind == "special" || kind == "individual special", result.Value != null);
        }
    }
}
