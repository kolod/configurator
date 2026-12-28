using System.Globalization;
using Configurator.Core.Descriptions;

namespace Configurator.Core.Values
{
    public enum DisplayKind
    {
        Number,
        Boolean,
        Text,
        Option,
        Special,

        /// <summary>Only the raw value can be shown, and it must be marked; see <see cref="DisplayValue.Reason"/>.</summary>
        Unknown
    }

    /// <summary>A raw value as the user sees it.</summary>
    public sealed class DisplayValue
    {
        internal DisplayValue(DisplayKind kind, RawValue raw, decimal? number = null, int decimals = 0,
            LocalizedText name = null, LocalizedText unit = null, ValueReason reason = ValueReason.None)
        {
            Kind = kind;
            Raw = raw;
            Number = number;
            Decimals = decimals;
            Name = name;
            Unit = unit;
            Reason = reason;
        }

        public DisplayKind Kind { get; }
        public RawValue Raw { get; }

        /// <summary>The number in displayed units; only for <see cref="DisplayKind.Number"/>.</summary>
        public decimal? Number { get; }

        public int Decimals { get; }

        /// <summary>Name of the option or special value.</summary>
        public LocalizedText Name { get; }

        /// <summary>Unit of a number, or null.</summary>
        public LocalizedText Unit { get; }

        /// <summary>Why the value is <see cref="DisplayKind.Unknown"/>.</summary>
        public ValueReason Reason { get; }

        /// <summary>The value without name and unit, with a decimal point in every culture.</summary>
        public string Text => Number?.ToString("F" + Decimals, CultureInfo.InvariantCulture) ?? Raw.ToString();

        /// <summary>The name, or the value with its unit.</summary>
        public string GetText(string language) =>
            Name != null ? Name.Get(language) : Unit != null ? Text + " " + Unit.Get(language) : Text;

        public override string ToString() => GetText("en");
    }
}
