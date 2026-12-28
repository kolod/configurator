using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>What the user may enter, and what is refused (FR-040, research R-10).</summary>
    public class ValueInputTests
    {
        private sealed class Lookup : IValueLookup
        {
            private readonly System.Collections.Generic.Dictionary<ItemKey, RawValue> _values;

            public Lookup(params (string Key, RawValue Value)[] changes) => _values = WorkspaceFixtures.PanelValues(changes);

            public RawValue Find(ItemKey key) => _values.TryGetValue(key, out var value) ? value : null;
        }

        private static InputResult Parse(string key, string text, params (string, RawValue)[] changes) =>
            new ValueInput(WorkspaceFixtures.Panel).Parse(WorkspaceFixtures.Panel.Find(key), text, new Lookup(changes));

        private static InputResult ParseDrive(string key, string text) =>
            new ValueInput(DriveFixtures.Drive).Parse(DriveFixtures.Drive.Find(key), text, ValueLookup.Empty);

        [Theory]
        [InlineData("uk-UA")]
        [InlineData("en-US")]
        [InlineData("de-DE")]
        [InlineData("fr-CH")]
        [InlineData("ar-SA")]
        public void CommaAndPointAreTheSameEverywhere(string culture)
        {
            var before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo(culture);
                foreach (var text in new[] { "20.5", "20,5", "+20,50", " 20.5 ", "0020,5000" })
                    Assert.Equal(RawValue.FromInteger(2050), Parse("B2", text).Raw);
                Assert.Equal(RawValue.FromInteger(-5000), ParseDrive("F0.12", "-50,0").Raw);
                Assert.Equal(RawValue.FromInteger(50), ParseDrive("F0.12", ",5").Raw);
                Assert.Equal(RawValue.FromInteger(100), ParseDrive("F0.12", "1.").Raw);
                Assert.Equal(RawValue.FromFloat(1.234f), ParseDrive("F0.14", "1.234").Raw);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        [Theory]
        [InlineData("1.234,5")]
        [InlineData("1,234.5")]
        [InlineData("1.2.3")]
        [InlineData("1,,2")]
        [InlineData("1 234")]
        [InlineData("1\u00A0234")]
        [InlineData("1'234")]
        [InlineData("1e2")]
        [InlineData("0x10")]
        [InlineData("20 rpm")]
        [InlineData("--1")]
        [InlineData("1-")]
        [InlineData("- 1")]
        [InlineData("-")]
        [InlineData(".")]
        [InlineData("")]
        [InlineData("  ")]
        [InlineData("abc")]
        [InlineData("٢٠")]
        public void OtherTextsAreNoNumbers(string text)
        {
            var result = Parse("B2", text);
            Assert.Equal((InputStatus.Invalid, ValueReason.MalformedNumber), (result.Status, result.Reason));
            Assert.Null(result.Raw);
            Assert.Equal(ValueReason.MalformedNumber, Parse("B1", text).Reason);
        }

        [Fact]
        public void AFewUnitsAreNotAThousand() => Assert.Equal(ValueReason.BelowMinimum, Parse("B2", "1.5").Reason);

        [Theory]
        [InlineData("20.3", ValueReason.BetweenSteps, "20.00", "20.50")]
        [InlineData("20.501", ValueReason.BetweenDeviceValues, "20.50", "21.00")]
        [InlineData("12", ValueReason.BelowMinimum, null, "12.50")]
        [InlineData("600.5", ValueReason.AboveMaximum, "600.00", null)]
        [InlineData("99999", ValueReason.OutsideDataType, "600.00", null)]
        public void LimitsAndStepsGiveTheNearestValues(string text, ValueReason reason, string lower, string upper)
        {
            var result = Parse("B2", text);
            Assert.Equal((InputStatus.Invalid, reason), (result.Status, result.Reason));
            Assert.Equal((lower, upper), (result.Lower?.Text, result.Upper?.Text));
        }

        [Theory]
        [InlineData("20.5000000000000000000000000000000001", ValueReason.BetweenDeviceValues)]
        [InlineData("99999999999999999999999999999999999999", ValueReason.OutsideDataType)]
        [InlineData("20.50000000000000000000000000000000000", ValueReason.None)]
        [InlineData("0000000000000000000000000000000000020.5", ValueReason.None)]
        public void LongNumbersAreNotRounded(string text, ValueReason reason)
        {
            Assert.Equal(reason, Parse("B2", text).Reason);
            if (reason != ValueReason.None)
                Assert.Equal(reason, ParseDrive("F0.14", text).Reason);
        }

        [Theory]
        [InlineData("Expert", 1L)]
        [InlineData("expert", 1L)]
        [InlineData("Простий", 0L)]
        [InlineData("simple", 0L)]
        [InlineData("1", 1L)]
        [InlineData("2", null)]
        [InlineData("0.5", null)]
        public void OptionsHaveNamesAndNumbers(string text, long? expected)
        {
            var result = Parse("B1", text);
            Assert.Equal(expected, result.Raw?.Integer);
            Assert.Equal(expected == null ? ValueReason.NotAnOption : ValueReason.None, result.Reason);
        }

        [Fact]
        public void TwoOptionsWithOneNameAreNotGuessed()
        {
            var device = ChangeFixtures.Changed(("{ value: 1, name: Vector }", "{ value: 1, name: V/f }"));
            var input = new ValueInput(device);
            Assert.Null(input.Parse(device.Find("F0.05"), "V/f", ValueLookup.Empty).Raw);
            Assert.Equal(1, input.Parse(device.Find("F0.05"), "1", ValueLookup.Empty).Raw.Integer);
        }

        [Fact]
        public void SpecialValuesHaveNames()
        {
            // It is outside the limits, but allowed.
            Assert.Equal(0xFFFF, Parse("B2", " off ").Raw.Integer);
            Assert.Equal(0xFFFF, Parse("B2", "655.35").Raw.Integer);
            Assert.Null(Parse("B2", "655.34").Raw);
        }

        [Fact]
        public void BooleansAreZeroOrOne()
        {
            Assert.Equal(RawValue.FromBoolean(true), ParseDrive("F0.15", "1").Raw);
            Assert.Equal(RawValue.FromBoolean(false), ParseDrive("F0.15", "0").Raw);
            Assert.Null(ParseDrive("F0.15", "2").Raw);
        }

        [Fact]
        public void TextsAreTakenAsTheyAre()
        {
            Assert.Equal(" a, b. ", ParseDrive("F0.24", " a, b. ").Raw.Text);
            Assert.Equal(ValueReason.TextTooLong, ParseDrive("F0.24", new string('x', 41)).Reason);
        }

        [Fact]
        public void WithoutTheScaleNothingCanBeEntered()
        {
            var result = Parse("B3", "5", ("B4", null));
            Assert.Equal((InputStatus.Undetermined, ValueReason.ScaleUnknown, "B4"), (result.Status, result.Reason, result.RelatedItem.Key.ToString()));
            // With it the number of decimals follows the other parameter.
            Assert.Equal(125, Parse("B3", "12.5").Raw.Integer);
            Assert.Equal(1250, Parse("B3", "12.5", ("B4", RawValue.FromInteger(2))).Raw.Integer);
        }

        [Fact]
        public void EveryShownValueCanBeEnteredAgain()
        {
            var values = new Lookup();
            var texts = new RowValues(WorkspaceFixtures.Panel) { Language = "uk", Culture = new CultureInfo("uk-UA") };
            var version = new VersionSource(WorkspaceFixtures.Version());
            // 246.9 does not fit the step of B2.
            foreach (var item in WorkspaceFixtures.Panel.Items.Where(i => i.Access == Access.ReadWrite && i.Key.ToString() != "B2" && !i.Flags.HasFlag(ItemFlags.Secret) && values.Find(i.Key) != null))
                Assert.Equal(values.Find(item.Key), new ValueInput(WorkspaceFixtures.Panel).Parse(item, texts.CreateOffer(item, version).Text, values).Raw);
        }

        [Fact]
        public void NothingIsGivenForNothing()
        {
            Assert.Throws<ArgumentNullException>(() => new ValueInput(null));
            Assert.Throws<ArgumentNullException>(() => new ValueInput(WorkspaceFixtures.Panel).Parse(null, "1", ValueLookup.Empty));
            Assert.Equal(ValueReason.MalformedNumber, Parse("B2", null).Reason);
        }
    }
}
