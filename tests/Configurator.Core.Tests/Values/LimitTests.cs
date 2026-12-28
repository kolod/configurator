using System.Globalization;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Values
{
    public class LimitTests
    {
        private static InputResult Enter(DeviceDescription device, string item, string number, IValueLookup values = null) =>
            new ValueConverter(device).ToRaw(device.Find(item), decimal.Parse(number, CultureInfo.InvariantCulture), values ?? ValueLookup.Empty);

        [Fact]
        public void ReferencedMaximumIsNamedWithItsValue()
        {
            var device = DescriptionFixtures.Device("converter.yaml");
            var values = ValueFixtures.Values(("P00.03", 5000));
            var result = Enter(device, "P00.04", "60.00", values);
            Assert.Equal(InputStatus.Invalid, result.Status);
            Assert.Equal(ValueReason.AboveMaximum, result.Reason);
            Assert.Equal("Maximum frequency", result.RelatedItem.Name.Get("en"));
            Assert.Equal(50m, result.Limit);
            Assert.Equal("50.00 Hz", result.Lower.GetText("en"));
            Assert.Null(result.Upper);
            Assert.Equal(5000, Enter(device, "P00.04", "50", values).Raw.Integer);
        }

        [Fact]
        public void ConstantLimitsHaveNoRelatedItem()
        {
            var result = Enter(DescriptionFixtures.Device("converter.yaml"), "P02.01", "20.1");
            Assert.Equal(ValueReason.AboveMaximum, result.Reason);
            Assert.Null(result.RelatedItem);
            Assert.Equal(20m, result.Limit);
        }

        [Fact]
        public void UnreadLimitIsUndeterminedAndNotAbsent()
        {
            var result = Enter(DescriptionFixtures.Device("converter.yaml"), "P00.04", "60");
            Assert.Equal(InputStatus.Undetermined, result.Status);
            Assert.Equal(ValueReason.LimitUnknown, result.Reason);
            Assert.Equal("P00.03", result.RelatedItem.Key.ToString());
            Assert.Null(result.Raw);
        }

        [Fact]
        public void KnownLimitIsCheckedWhenTheOtherIsUnread()
        {
            var device = ValueFixtures.Device("H type: int16", "X type: int16, min: 5, max: { parameter: \"H\" }");
            Assert.Equal(ValueReason.BelowMinimum, Enter(device, "X", "4").Reason);
            Assert.Equal(ValueReason.LimitUnknown, Enter(device, "X", "6").Reason);
        }

        [Fact]
        public void LimitWithASpecialValueIsUndetermined()
        {
            var device = ValueFixtures.Device("H type: int16, special: [ { value: 0, name: No limit } ]",
                "X type: int16, max: { parameter: \"H\" }");
            Assert.Equal(ValueReason.LimitUnknown, Enter(device, "X", "-1", ValueFixtures.Values(("H", 0))).Reason);
        }

        [Fact]
        public void MinimumAboveMaximumIsRefused()
        {
            var device = ValueFixtures.Device("H type: int16", "X type: int16, min: 5, max: { parameter: \"H\" }");
            foreach (var number in new[] { "4", "5", "3" })
            {
                var result = Enter(device, "X", number, ValueFixtures.Values(("H", 3)));
                Assert.Equal(InputStatus.Invalid, result.Status);
                Assert.Equal(ValueReason.LimitsContradict, result.Reason);
                Assert.Equal("H", result.RelatedItem.Key.ToString());
                Assert.Null(result.Lower);
                Assert.Null(result.Upper);
            }
        }

        [Fact]
        public void MutualLimits()
        {
            var device = ValueFixtures.Device("A type: int16, max: { parameter: \"B\" }", "B type: int16, min: { parameter: \"A\" }");
            var values = ValueFixtures.Values(("A", 10), ("B", 20));
            Assert.Equal(InputStatus.Valid, Enter(device, "A", "20", values).Status);
            Assert.Equal(ValueReason.AboveMaximum, Enter(device, "A", "21", values).Reason);
            Assert.Equal(ValueReason.BelowMinimum, Enter(device, "B", "9", values).Reason);
        }

        [Fact]
        public void LimitsAreComparedInDisplayedUnits()
        {
            var device = ValueFixtures.Device("H type: float32, display: { decimals: 1 }",
                "X type: uint16, display: { divisor: 10, decimals: 1 }, max: { parameter: \"H\" }");
            var values = ValueFixtures.Values(("H", 0.1f));
            Assert.Equal(1, Enter(device, "X", "0.1", values).Raw.Integer);
            Assert.Equal(ValueReason.AboveMaximum, Enter(device, "X", "0.2", values).Reason);
        }

        [Fact]
        public void OrderOfChecks()
        {
            // Every value breaks its own rule and all later ones.
            var device = ValueFixtures.Device("X type: uint8, step: 5, min: 0, max: 50, special: [ { value: 253, name: Off } ]");
            Assert.Equal(InputStatus.Valid, Enter(device, "X", "253").Status);
            Assert.Equal(ValueReason.OutsideDataType, Enter(device, "X", "256.5").Reason);
            Assert.Equal(ValueReason.BetweenDeviceValues, Enter(device, "X", "200.5").Reason);
            Assert.Equal(ValueReason.BetweenSteps, Enter(device, "X", "201").Reason);
            Assert.Equal(ValueReason.AboveMaximum, Enter(device, "X", "200").Reason);
        }

        [Fact]
        public void RawValueWithoutLimitsDoesNotNeedTheScale()
        {
            var device = DescriptionFixtures.Device("converter.yaml");
            Assert.Equal(InputStatus.Valid, new ValueConverter(device)
                .Check(device.Find("P05.02"), RawValue.FromInteger(5), ValueLookup.Empty).Status);
        }
    }
}
