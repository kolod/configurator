using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Values
{
    /// <summary>Numbers that carry their own decimal point (FR-006 to FR-008 of feature 005).</summary>
    public class DecimalTests
    {
        private static readonly DeviceDescription Controller = OvenFixtures.Controller;

        private static RawValue Raw(string text) => RawValue.FromDecimal(decimal.Parse(text, CultureInfo.InvariantCulture));

        private static InputResult Parse(string key, string text) => new ValueInput(Controller).Parse(Controller.Find(key), text, ValueLookup.Empty);

        [Theory]
        [InlineData("155", 155, 0)]
        [InlineData("155.0", 1550, 1)]
        [InlineData("-0.05", -5, 2)]
        [InlineData("0.000", 0, 3)]
        [InlineData("1048575", 1048575, 0)]
        [InlineData("0.1048575", 1048575, 7)]
        public void KeepsTheDecimalPoint(string text, long mantissa, int decimals)
        {
            var value = Raw(text);
            Assert.Equal((mantissa, decimals, text), (value.Mantissa, value.DecimalPlaces, value.ToString()));
            Assert.Equal(value, RawValue.FromDecimal(mantissa, decimals));
            Assert.Equal(value.GetHashCode(), RawValue.FromDecimal(mantissa, decimals).GetHashCode());
        }

        [Fact]
        public void AnotherDecimalPointIsAnotherValue()
        {
            Assert.NotEqual(Raw("155"), Raw("155.0"));
            Assert.NotEqual(Raw("0"), Raw("0.0"));
            Assert.NotEqual(Raw("155"), RawValue.FromInteger(155));
            // The minus of a zero has no meaning.
            Assert.Equal(Raw("0.0"), Raw("-0.0"));
            Assert.Equal("0.0", Raw("-0.0").ToString());
        }

        [Theory]
        [InlineData("1048576")]
        [InlineData("104857.6")]
        [InlineData("0.00000001")]
        [InlineData("79228162514264337593543950335")]
        public void WhatTheProtocolCannotCarryIsNoValue(string text) => Assert.Null(Raw(text));

        [Theory]
        [InlineData("C.SP[1]", "155.0", "155.0")]
        [InlineData("C.SP[1]", "155,0", "155.0")]
        [InlineData("C.SP[1]", "155", "155")]
        [InlineData("C.SP[1]", "0155.", "155")]
        [InlineData("C.SP[1]", "0", "0")]
        [InlineData("C.SP[1]", "0.00", "0.00")]
        [InlineData("C.SP[1]", "9999", "9999")]
        [InlineData("C.SP[1]", "1234.0", "1234")] // only zeros have no place
        [InlineData("C.SP[1]", "1.50000000000", "1.5")]
        [InlineData("C.SP[1]", "-999", "-999")]
        [InlineData("C.SP[1]", "-1.25", "-1.25")]
        [InlineData("HYSt[1]", "0.001", "0.001")]
        [InlineData("in.SL[1]", "1", "1.000")] // the device keeps three decimal places
        [InlineData("in.SL[1]", "0.95", "0.950")]
        public void EntryDecidesTheDecimalPoint(string key, string text, string expected)
        {
            var result = Parse(key, text);
            Assert.Equal((InputStatus.Valid, expected), (result.Status, result.Raw?.ToString()));
        }

        [Theory]
        [InlineData("C.SP[1]", "1234.5", "1234", "1235")]
        [InlineData("C.SP[1]", "123.45", "123.4", "123.5")]
        [InlineData("C.SP[1]", "-1.234", "-1.24", "-1.23")]
        [InlineData("C.SP[1]", "0.0004", "0.000", "0.001")]
        [InlineData("in.SL[1]", "1.0005", "1.000", "1.001")]
        public void NothingIsRounded(string key, string text, string lower, string upper)
        {
            var result = Parse(key, text);
            Assert.NotEqual(InputStatus.Valid, result.Status);
            Assert.Null(result.Raw);
            Assert.Equal((lower, upper), (result.Lower?.Raw.ToString(), result.Upper?.Raw.ToString()));
        }

        [Theory]
        [InlineData("C.SP[1]", "-1000")]
        [InlineData("C.SP[1]", "10000")]
        [InlineData("HYSt[1]", "0")]
        [InlineData("HYSt[1]", "0.0")]
        [InlineData("in.FG[1]", "100.1")]
        [InlineData("in.SL[1]", "1.2")]
        [InlineData("C.SP[1]", "abc")]
        public void LimitsCompareTheNumber(string key, string text) => Assert.NotEqual(InputStatus.Valid, Parse(key, text).Status);

        [Theory]
        [InlineData("155.0")]
        [InlineData("155")]
        [InlineData("-0.50")]
        [InlineData("0.000")]
        public void IsShownAsTheDeviceShowsIt(string text)
        {
            var shown = new ValueConverter(Controller).ToDisplay(Controller.Find("C.SP[1]"), Raw(text), ValueLookup.Empty);
            Assert.Equal((DisplayKind.Number, decimal.Parse(text, CultureInfo.InvariantCulture)), (shown.Kind, shown.Number));
            Assert.Equal(text.Contains(".") ? text.Length - text.IndexOf('.') - 1 : 0, shown.Decimals);
        }

        [Fact]
        public void ArchiveKeepsTheDecimalPoint()
        {
            var texts = new[] { "155.0", "155", "-0.50", "0.000", "0", "-999", "9999", "0.001" };
            var values = texts.Select((t, i) => (Key: ArchiveFixtures.Key($"C.SP[{i + 1}]"), Value: Raw(t))).ToDictionary(v => v.Key, v => v.Value);
            var version = new ValueVersion(Controller, ArchiveFixtures.Time, ValueOrigin.Device, "1", values,
                connection: new ConnectionData(Controller.Interfaces[0], OvenFixtures.Connection(0)));
            var json = ArchiveFixtures.Write(version, Controller);
            Assert.Contains("155.0,", json);
            var read = ArchiveFixtures.Read(json, Controller, out var problems);
            Assert.Empty(problems);
            Assert.Equal(values.OrderBy(v => v.Key.ToString()), read.Values.OrderBy(v => v.Key.ToString()));
            Assert.Equal(OvenFixtures.Connection(0), read.Connection.Settings);

            values[ArchiveFixtures.Key("C.SP[1]")] = Raw("155");
            var other = new ValueVersion(Controller, ArchiveFixtures.Time, ValueOrigin.Device, "1", values);
            Assert.Equal("C.SP[1]", Assert.Single(VersionComparer.Compare(Controller, version, other, ComparisonMode.Settings)).Key.ToString());
        }
    }
}
