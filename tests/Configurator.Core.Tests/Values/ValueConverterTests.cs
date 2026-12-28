using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Values
{
    public class ValueConverterTests
    {
        private static decimal D(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);

        private static InputResult Enter(DeviceDescription device, string item, string number, IValueLookup values = null) =>
            new ValueConverter(device).ToRaw(device.Find(item), D(number), values ?? ValueLookup.Empty);

        private static DisplayValue Show(DeviceDescription device, string item, object raw, IValueLookup values = null) =>
            new ValueConverter(device).ToDisplay(device.Find(item), ValueFixtures.Raw(raw), values ?? ValueLookup.Empty);

        [Theory]
        [InlineData("en-US")]
        [InlineData("uk-UA")]
        [InlineData("ja-JP")]
        [InlineData("de-DE")]
        public void TenthsOfAnAmpereInEveryCulture(string culture)
        {
            var before = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = new CultureInfo(culture);
            try
            {
                var device = DescriptionFixtures.Device("converter.yaml");
                var shown = Show(device, "P02.01", 50);
                Assert.Equal(DisplayKind.Number, shown.Kind);
                Assert.Equal("5.0 A", shown.GetText(culture));
                Assert.Equal("5.0", shown.Text);
                Assert.Equal(50, Enter(device, "P02.01", "5.0").Raw.Integer);
                Assert.Equal(50, Enter(device, "P02.01", "5").Raw.Integer);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        [Theory]
        [InlineData("type: int16, display: { divisor: 10, decimals: 1, offset: -40 }", 0, "-40.0")]
        [InlineData("type: int16, display: { divisor: 10, decimals: 1, offset: -40 }", -5, "-40.5")]
        [InlineData("type: int16, display: { divisor: 10, decimals: 1, offset: -40 }", 401, "0.1")]
        [InlineData("type: int16, display: { multiplier: -0.5, decimals: 1 }", 3, "-1.5")]
        [InlineData("type: int8, display: { divisor: 3, decimals: 1 }", 1, "0.3")]
        [InlineData("type: int8, display: { divisor: 3, decimals: 1 }", -128, "-42.7")]
        [InlineData("type: uint16, display: { offset: 0.5 }", 1, "2")]
        [InlineData("type: int16, display: { offset: -0.5 }", 0, "-1")]
        [InlineData("type: uint32, display: { multiplier: 1000000000, divisor: 0.000000001 }", 4294967295L, "4294967295000000000000000000")]
        [InlineData("type: uint32, display: { divisor: 1000000000, decimals: 9 }", 4294967295L, "4.294967295")]
        [InlineData("type: bits16, bits: { 0: Running }", 0x8001, "32769")]
        public void ConvertsInBothDirections(string fields, long raw, string shown)
        {
            var device = ValueFixtures.Device("X " + fields);
            Assert.Equal(shown, Show(device, "X", raw).Text);
            var entered = Enter(device, "X", shown);
            Assert.Equal(InputStatus.Valid, entered.Status);
            Assert.Equal(raw, entered.Raw.Integer);
        }

        [Fact]
        public void ValueBetweenStepsNamesItsNeighbours()
        {
            var result = Enter(DescriptionFixtures.Device("converter.yaml"), "P02.01", "5.03");
            Assert.Equal(InputStatus.Invalid, result.Status);
            Assert.Null(result.Raw);
            Assert.Equal(ValueReason.BetweenDeviceValues, result.Reason);
            Assert.Equal("5.0 A", result.Lower.GetText("en"));
            Assert.Equal("5.1 A", result.Upper.GetText("en"));
        }

        [Theory]
        [InlineData("step: 0.5, display: { divisor: 10, decimals: 1 }", "1.2", ValueReason.BetweenSteps, "1.0", "1.5")]
        [InlineData("step: 0.3, display: { divisor: 5, decimals: 1 }", "0.4", ValueReason.BetweenSteps, "0.0", "0.6")]
        [InlineData("step: 0.07, display: { divisor: 10, decimals: 2 }", "1", ValueReason.BetweenSteps, "0.70", "1.40")]
        [InlineData("min: 1, max: 5, display: { divisor: 10, decimals: 1 }", "9.99", ValueReason.BetweenDeviceValues, "5.0", null)]
        [InlineData("min: 1, max: 5, display: { divisor: 10, decimals: 1 }", "0.2", ValueReason.BelowMinimum, null, "1.0")]
        [InlineData("min: 0.25, max: 5, display: { divisor: 10, decimals: 1 }", "0.2", ValueReason.BelowMinimum, null, "0.3")]
        [InlineData("display: { divisor: 10, decimals: 1 }", "-1", ValueReason.OutsideDataType, null, "0.0")]
        [InlineData("display: { divisor: 10, decimals: 1 }", "79228162514264337593543950335", ValueReason.OutsideDataType, "6553.5", null)]
        [InlineData("display: { multiplier: -1 }", "-1.5", ValueReason.BetweenDeviceValues, "-2", "-1")]
        [InlineData("special: [ { value: 0, name: Off } ], step: 1", "0.5", ValueReason.BetweenDeviceValues, null, "1")]
        public void NeighboursAreValidValues(string fields, string entered, ValueReason reason, string lower, string upper)
        {
            var result = Enter(ValueFixtures.Device("X type: uint16, " + fields), "X", entered);
            Assert.Equal(reason, result.Reason);
            Assert.Equal(lower, result.Lower?.Text);
            Assert.Equal(upper, result.Upper?.Text);
        }

        [Fact]
        public void SpecialValuesHaveANameAndIgnoreLimits()
        {
            var device = DescriptionFixtures.Device("converter.yaml");
            var shown = Show(device, "P00.04", 0xFFFF);
            Assert.Equal(DisplayKind.Special, shown.Kind);
            Assert.Equal("Без обмеження", shown.GetText("uk"));
            // The maximum, P00.03, is not known here.
            Assert.Equal(InputStatus.Valid, new ValueConverter(device).Check(device.Find("P00.04"), shown.Raw, ValueLookup.Empty).Status);
            Assert.Equal(0xFFFF, Enter(device, "P00.04", "655.35").Raw.Integer);
        }

        [Fact]
        public void OptionsAreShownByNameAndUnknownOnesAreMarked()
        {
            var device = DescriptionFixtures.Device("converter.yaml");
            Assert.Equal("Векторне", Show(device, "P05.00", 2).GetText("uk"));
            var unknown = Show(device, "P05.00", 7);
            Assert.Equal(DisplayKind.Unknown, unknown.Kind);
            Assert.Equal(ValueReason.NotAnOption, unknown.Reason);
            Assert.Equal("7", unknown.GetText("uk"));
            Assert.Equal(7, unknown.Raw.Integer);
            Assert.Equal(2, Enter(device, "P05.00", "2").Raw.Integer);
            Assert.Equal(ValueReason.NotAnOption, Enter(device, "P05.00", "1").Reason);
            Assert.Equal(ValueReason.NotAnOption, Enter(device, "P05.00", "0.5").Reason);
        }

        [Fact]
        public void BooleansAndTexts()
        {
            var device = DescriptionFixtures.Device("relay.yaml");
            var converter = new ValueConverter(device);
            Assert.Equal("Closed", Show(device, "ALM", true).GetText("en"));
            Assert.True(Enter(device, "ALM", "1").Raw.Boolean);
            Assert.Equal(DisplayKind.Boolean, Show(device, "1-20", false).Kind);
            Assert.Equal(ValueReason.OutsideDataType, Enter(device, "1-20", "2").Reason);
            Assert.Equal("AB 1", Show(device, "SN", "AB 1").Text);
            Assert.Equal("AB", converter.ToRaw(device.Find("SN"), "AB", ValueLookup.Empty).Raw.Text);
            Assert.Equal(ValueReason.TextTooLong, converter.ToRaw(device.Find("SN"), "1234567890123", ValueLookup.Empty).Reason);
            Assert.Equal(ValueReason.WrongKind, converter.ToRaw(device.Find("1"), "5", ValueLookup.Empty).Reason);
            Assert.Equal(ValueReason.WrongKind, Enter(device, "SN", "5").Reason);
        }

        [Fact]
        public void DecimalPointFromAnotherParameterMovesOnlyTheDisplay()
        {
            var device = DescriptionFixtures.Device("converter.yaml");
            for (var decimals = 0; decimals <= 3; decimals++)
            {
                var values = ValueFixtures.Values(("P05.01", decimals));
                var shown = Show(device, "P05.02", -1234, values);
                Assert.Equal(new[] { "-1234", "-123.4", "-12.34", "-1.234" }[decimals], shown.Text);
                Assert.Equal(-1234, shown.Raw.Integer);
                Assert.Equal(-1234, Enter(device, "P05.02", shown.Text, values).Raw.Integer);
            }
        }

        [Theory]
        [InlineData("divisor: { parameter: \"S\" }, decimals: 2", null, ValueReason.ScaleUnknown)]
        [InlineData("divisor: { parameter: \"S\" }, decimals: 2", 0L, ValueReason.ScaleUnusable)]
        [InlineData("multiplier: { parameter: \"S\" }, decimals: 2", 0L, ValueReason.ScaleUnusable)]
        [InlineData("divisor: { parameter: \"S\" }, decimals: 2", 101L, ValueReason.ScaleUnusable)]
        [InlineData("multiplier: { parameter: \"S\" }, decimals: 2", 2000000000L, ValueReason.ScaleUnusable)]
        [InlineData("decimals: { parameter: \"S\" }", 10L, ValueReason.ScaleUnusable)]
        [InlineData("decimals: { parameter: \"S\" }", -1L, ValueReason.ScaleUnusable)]
        [InlineData("divisor: { parameter: \"S\" }, decimals: 2", 77L, ValueReason.ScaleUnknown)]
        public void UnusableReferencedScaleShowsTheRawValue(string display, long? scale, ValueReason reason)
        {
            var device = ValueFixtures.Device("S type: int32, special: [ { value: 77, name: Auto } ]",
                "X type: uint16, min: 0, max: 5, display: { " + display + " }");
            var values = scale == null ? ValueLookup.Empty : ValueFixtures.Values(("S", scale.Value));
            var shown = Show(device, "X", 300, values);
            Assert.Equal(DisplayKind.Unknown, shown.Kind);
            Assert.Equal(reason, shown.Reason);
            Assert.Equal("300", shown.Text);
            var entered = Enter(device, "X", "3", values);
            Assert.Equal(InputStatus.Undetermined, entered.Status);
            Assert.Equal(reason, entered.Reason);
            Assert.Equal("S", entered.RelatedItem.Key.ToString());
        }

        [Fact]
        public void UsableReferencedScale()
        {
            var device = ValueFixtures.Device("S type: float32, display: { decimals: 2 }",
                "X type: uint16, display: { multiplier: { parameter: \"S\" }, decimals: 2 }");
            Assert.Equal("0.75", Show(device, "X", 3, ValueFixtures.Values(("S", 0.25f))).Text);
            Assert.Equal(ValueReason.ScaleUnknown, Show(device, "X", 3, ValueFixtures.Values(("S", float.NaN))).Reason);
        }

        [Theory]
        [InlineData("5.03", "5.03")]
        [InlineData("-0.1", "-0.10")]
        [InlineData("16777216", "16777216.00")]
        [InlineData("0", "0.00")]
        public void FloatsAreShownWithoutScale(string entered, string shown)
        {
            var device = ValueFixtures.Device("X type: float32, display: { decimals: 2 }");
            var result = Enter(device, "X", entered);
            Assert.Equal(float.Parse(entered, CultureInfo.InvariantCulture), result.Raw.Float);
            Assert.Equal(shown, Show(device, "X", result.Raw.Float).Text);
        }

        [Theory]
        [InlineData(2, "5.037", "5.03", "5.04")]
        [InlineData(0, "16777217", "16777216", "16777218")]
        [InlineData(0, "1000000000000000000001", "999999949672133165056", "1000000020040877342720")]
        public void FloatsAreNeverRoundedSilently(int decimals, string entered, string lower, string upper)
        {
            var result = Enter(ValueFixtures.Device($"X type: float32, display: {{ decimals: {decimals} }}"), "X", entered);
            Assert.Equal(ValueReason.BetweenDeviceValues, result.Reason);
            Assert.Equal(lower, result.Lower.Text);
            Assert.Equal(upper, result.Upper.Text);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.NegativeInfinity)]
        [InlineData(float.MaxValue)]
        public void FloatWithoutADecimalNumberIsMarked(float value)
        {
            var device = ValueFixtures.Device("X type: float32");
            var shown = Show(device, "X", value);
            Assert.Equal(DisplayKind.Unknown, shown.Kind);
            Assert.Equal(ValueReason.NotANumber, shown.Reason);
            Assert.Equal(RawValue.FromFloat(value), shown.Raw);
            Assert.Equal(ValueReason.NotANumber, new ValueConverter(device).Check(device.Find("X"), shown.Raw, ValueLookup.Empty).Reason);
        }

        [Fact]
        public void HugeEnteredNumbersDoNotFail()
        {
            var device = ValueFixtures.Device("F type: float32, step: 0.1", "G type: float32, step: 50000000000000000000000000000", "I type: int32, step: 0.0000000000000000000000000001");
            foreach (var item in new[] { "F", "G", "I" })
            foreach (var number in new[] { decimal.MaxValue, decimal.MinValue, 0.0000000000000000000000000001m })
                Assert.NotEqual(InputStatus.Valid, new ValueConverter(device).ToRaw(device.Find(item), number, ValueLookup.Empty).Status);
        }

        public static IEnumerable<object[]> SixteenBitItems =>
            from file in new[] { "relay.yaml", "converter.yaml" }
            from item in DescriptionFixtures.ReadText(DescriptionFixtures.DeviceText(file)).Value.Items
            where item.Representation.Type == DataType.UInt16 || item.Representation.Type == DataType.Int16
            select new object[] { file, item.Key.ToString() };

        [Theory]
        [MemberData(nameof(SixteenBitItems))]
        public void EveryRawValueReturnsUnchanged(string file, string key)
        {
            // Limits, steps and options are left out: they restrict what may be entered, not the conversion.
            var yaml = string.Join("\n", DescriptionFixtures.DeviceText(file).Replace("\r\n", "\n").Split('\n')
                .Where(l => !new[] { "    min:", "    max:", "    step:", "    default:" }.Any(l.StartsWith)));
            var device = DescriptionFixtures.ReadText(yaml).Value;
            var item = device.Find(key);
            var converter = new ValueConverter(device);
            var type = item.Representation.Type;
            var numbers = 0;
            for (var raw = type.MinValue(); raw <= type.MaxValue(); raw++)
            {
                var shown = converter.ToDisplay(item, RawValue.FromInteger(raw), ValueLookup.Empty);
                Assert.Equal(raw, shown.Raw.Integer);
                if (shown.Kind != DisplayKind.Number)
                    continue;
                numbers++;
                Assert.Equal(raw, converter.ToRaw(item, D(shown.Text), ValueLookup.Empty).Raw.Integer);
            }

            // Everything else is a special value or belongs to an item with options.
            Assert.True(item.Representation.Options != null || numbers >= 65535, numbers.ToString());
        }

        [Fact]
        public void EveryScaleReturnsTheRawValue()
        {
            var random = new Random(5);
            for (var i = 0; i < 60; i++)
            {
                var decimals = random.Next(0, 5);
                var multiplier = random.Next(1, 200) * (random.Next(2) == 0 ? 1 : -1);
                var divisor = Math.Max(1, random.Next(1, Math.Abs(multiplier) * (int)Math.Pow(10, decimals) + 1));
                var device = ValueFixtures.Device($"X type: int8, display: {{ multiplier: {multiplier}, divisor: {divisor}, " +
                    $"offset: {(random.Next(-1000, 1000) / 7m).ToString(CultureInfo.InvariantCulture)}, decimals: {decimals} }}");
                for (var raw = -128; raw <= 127; raw++)
                    Assert.Equal(raw, Enter(device, "X", Show(device, "X", raw).Text).Raw.Integer);
            }
        }

        [Fact]
        public void RawValueOfAnotherKindIsMarkedAndRefused()
        {
            var device = DescriptionFixtures.Device("converter.yaml");
            Assert.Equal(ValueReason.WrongKind, Show(device, "P02.01", "text").Reason);
            Assert.Equal(ValueReason.OutsideDataType, Show(device, "P02.01", 70000).Reason);
            var converter = new ValueConverter(device);
            Assert.Equal(ValueReason.WrongKind, converter.Check(device.Find("P02.01"), RawValue.FromText("5"), ValueLookup.Empty).Reason);
            Assert.Equal(ValueReason.OutsideDataType, converter.Check(device.Find("P02.01"), RawValue.FromInteger(-1), ValueLookup.Empty).Reason);
            Assert.Equal(ValueReason.AboveMaximum, converter.Check(device.Find("P02.01"), RawValue.FromInteger(201), ValueLookup.Empty).Reason);
        }

        [Fact]
        public void WideReferenceChainsAreResolvedOnce()
        {
            // Each item takes three numbers from the one before; without remembering them this needs 3^30 steps.
            var parameters = new List<string> { "L0 type: uint16" };
            for (var i = 1; i <= 30; i++)
                parameters.Add(string.Format("L{0} type: uint16, display: {{ multiplier: {{ parameter: \"L{1}\" }}, divisor: {{ parameter: \"L{1}\" }}, decimals: {{ parameter: \"L{1}\" }} }}", i, i - 1));
            var device = ValueFixtures.Device(parameters.ToArray());
            var values = ValueFixtures.Values(Enumerable.Range(0, 31).Select(i => ("L" + i, (object)1)).ToArray());
            Assert.Equal("1.0", Show(device, "L30", 1, values).Text);
        }
    }
}
