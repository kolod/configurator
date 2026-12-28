using System.Linq;
using System.Text;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Values
{
    public class ConditionEvaluatorTests
    {
        private const string Items =
            "N type: int16, display: { divisor: 10, decimals: 1 }, special: [ { value: 999, name: Off } ]|" +
            "B type: bool|T type: text, length: 8|W type: bits16, bits: { 0: Run }|F type: float32, display: { decimals: 1 }|" +
            "R type: int16, display: { divisor: { parameter: \"N\" }, decimals: 9 }";

        private static ConditionState Evaluate(string condition, params (string, object)[] values)
        {
            var device = ValueFixtures.Device(Items.Split('|').Concat(new[] { "X type: int16, visibleIf: " + condition }).ToArray());
            return new ConditionEvaluator(device).Evaluate(device.Find("X").VisibleIf, ValueFixtures.Values(values)).State;
        }

        [Theory]
        [InlineData("equals: 5", ConditionState.False, ConditionState.True, ConditionState.False)]
        [InlineData("notEquals: 5", ConditionState.True, ConditionState.False, ConditionState.True)]
        [InlineData("less: 5", ConditionState.True, ConditionState.False, ConditionState.False)]
        [InlineData("lessOrEqual: 5.0", ConditionState.True, ConditionState.True, ConditionState.False)]
        [InlineData("greater: 5", ConditionState.False, ConditionState.False, ConditionState.True)]
        [InlineData("greaterOrEqual: 5", ConditionState.False, ConditionState.True, ConditionState.True)]
        [InlineData("in: [4.9, 5.1]", ConditionState.True, ConditionState.False, ConditionState.True)]
        public void OperatorsUseDisplayedUnits(string comparison, ConditionState below, ConditionState same, ConditionState above)
        {
            var condition = "{ parameter: \"N\", " + comparison + " }";
            Assert.Equal(below, Evaluate(condition, ("N", 49)));
            Assert.Equal(same, Evaluate(condition, ("N", 50)));
            Assert.Equal(above, Evaluate(condition, ("N", 51)));
            Assert.Equal(ConditionState.Unknown, Evaluate(condition));
        }

        [Fact]
        public void OtherDataTypes()
        {
            Assert.Equal(ConditionState.True, Evaluate("{ parameter: \"B\", equals: true }", ("B", true)));
            Assert.Equal(ConditionState.False, Evaluate("{ parameter: \"B\", notEquals: true }", ("B", true)));
            Assert.Equal(ConditionState.True, Evaluate("{ parameter: \"T\", equals: 010 }", ("T", "010")));
            Assert.Equal(ConditionState.False, Evaluate("{ parameter: \"T\", in: [a, b] }", ("T", "A")));
            Assert.Equal(ConditionState.True, Evaluate("{ parameter: \"F\", equals: 0.1 }", ("F", 0.1f)));
            Assert.Equal(ConditionState.True, Evaluate("{ parameter: \"W\", bit: 15, equals: 1 }", ("W", 0x8000)));
            Assert.Equal(ConditionState.False, Evaluate("{ parameter: \"W\", bit: 14, equals: 1 }", ("W", 0x8000)));
            Assert.Equal(ConditionState.True, Evaluate("{ parameter: \"N\", bit: 15, equals: 1 }", ("N", -1)));
        }

        [Fact]
        public void WhatCannotBeComparedIsUnknown()
        {
            Assert.Equal(ConditionState.Unknown, Evaluate("{ parameter: \"T\", less: b }", ("T", "a")));
            Assert.Equal(ConditionState.Unknown, Evaluate("{ parameter: \"B\", less: true }", ("B", false)));
            Assert.Equal(ConditionState.Unknown, Evaluate("{ parameter: \"F\", notEquals: 1 }", ("F", float.NaN)));
            Assert.Equal(ConditionState.Unknown, Evaluate("{ parameter: \"R\", notEquals: 1 }", ("R", 5)));
            Assert.Equal(ConditionState.Unknown, Evaluate("{ parameter: \"N\", notEquals: 1 }", ("N", 70000)));
            // "Off" is not a large number.
            Assert.Equal(ConditionState.Unknown, Evaluate("{ parameter: \"N\", greater: 10 }", ("N", 999)));
            Assert.Equal(ConditionState.True, Evaluate("{ parameter: \"N\", equals: 99.9 }", ("N", 999)));
        }

        [Theory]
        [InlineData("all", 1, 1, ConditionState.True)]
        [InlineData("all", 1, 0, ConditionState.False)]
        [InlineData("all", 1, null, ConditionState.Unknown)]
        [InlineData("all", 0, null, ConditionState.False)]
        [InlineData("any", 1, null, ConditionState.True)]
        [InlineData("any", 0, null, ConditionState.Unknown)]
        [InlineData("any", 0, 0, ConditionState.False)]
        public void Groups(string kind, int first, int? second, ConditionState expected)
        {
            var condition = "{ " + kind + ": [ { parameter: \"W\", equals: 1 }, { parameter: \"2\", equals: 1 } ] }";
            var values = second == null
                ? new (string, object)[] { ("W", first) }
                : new (string, object)[] { ("W", first), ("2", second.Value) };
            Assert.Equal(expected, Evaluate(condition, values));
            var inverted = expected == ConditionState.True ? ConditionState.False :
                expected == ConditionState.False ? ConditionState.True : ConditionState.Unknown;
            Assert.Equal(inverted, Evaluate("{ not: " + condition + " }", values));
        }

        [Fact]
        public void RunningStateDecidesWritingWhileStopped()
        {
            var device = DescriptionFixtures.Device("converter.yaml");
            var evaluator = new ConditionEvaluator(device);
            var condition = device.Find("P00.03").WriteIf;
            Assert.Equal(ConditionState.True, evaluator.Evaluate(condition, ValueFixtures.Values(("d00.02", 2))).State);
            var running = evaluator.Evaluate(condition, ValueFixtures.Values(("d00.02", 3)));
            Assert.Equal(ConditionState.False, running.State);
            Assert.Equal("Лише коли привід зупинено", running.Explanation.Get("uk"));
            Assert.Equal(ConditionState.Unknown, evaluator.Evaluate(condition, ValueLookup.Empty).State);
        }

        [Fact]
        public void NoConditionIsTrue()
        {
            var device = DescriptionFixtures.Device("converter.yaml");
            var result = new ConditionEvaluator(device).Evaluate(null, ValueLookup.Empty);
            Assert.Equal(ConditionState.True, result.State);
            Assert.Null(result.Explanation);
        }

        [Fact]
        public void SharedConditionsAreEvaluatedOnce()
        {
            var conditions = new StringBuilder("\n  c0: { parameter: \"2\", equals: 1 }\n");
            for (var i = 1; i <= 30; i++)
                conditions.Append($"  c{i}: {{ all: [c{i - 1}, c{i - 1}, c{i - 1}] }}\n");
            var yaml = DescriptionFixtures.DeviceText("relay.yaml").Replace("\r\n", "\n")
                .Replace("\n\nparameters:", conditions + "\nparameters:").Replace("visibleIf: {", "visibleIf: c30 #");
            var device = DescriptionFixtures.ReadText(yaml).Value;
            Assert.Equal(ConditionState.Unknown,
                new ConditionEvaluator(device).Evaluate(device.Find("T-low").VisibleIf, ValueLookup.Empty).State);
        }
    }
}
