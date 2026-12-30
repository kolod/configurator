using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Values;

namespace Configurator.Core.Descriptions
{
    public enum ByteOrder { Big, Little }

    /// <summary>A named raw value: an option or a special value.</summary>
    public sealed class NamedValue
    {
        internal NamedValue(RawValue value, LocalizedText name, SourcePosition position)
        {
            Value = value;
            Name = name;
            Position = position;
        }

        public RawValue Value { get; }
        public LocalizedText Name { get; }
        internal SourcePosition Position { get; }
    }

    public sealed class OptionList
    {
        internal static readonly OptionList Empty = new OptionList(null, new NamedValue[0]);

        private readonly Dictionary<RawValue, NamedValue> _byValue;

        internal OptionList(string id, IReadOnlyList<NamedValue> values, bool isBroken = false)
        {
            Id = id;
            Values = values;
            IsBroken = isBroken;
            _byValue = values.ToDictionary(v => v.Value);
        }

        /// <summary>Null for a list that belongs to one parameter.</summary>
        public string Id { get; }

        public IReadOnlyList<NamedValue> Values { get; }

        /// <summary>Some options were refused while reading, so a missing one is not a new mistake.</summary>
        internal bool IsBroken { get; }

        /// <summary>The option of a raw value (0 and 1 for a boolean), or null.</summary>
        public NamedValue Find(RawValue raw)
        {
            var key = raw.Kind == RawValueKind.Boolean ? RawValue.FromInteger(raw.Boolean ? 1 : 0) : raw;
            return _byValue.TryGetValue(key, out var option) ? option : null;
        }
    }

    /// <summary>displayed = raw * multiplier / divisor + offset, shown with the given decimals.</summary>
    public sealed class DisplayFormat
    {
        internal static readonly DisplayFormat Default = new DisplayFormat(null, null, 0, null, false);

        internal DisplayFormat(NumberOrReference multiplier, NumberOrReference divisor, decimal offset,
            NumberOrReference decimals, bool scaleByDecimals)
        {
            Multiplier = multiplier ?? new NumberOrReference(1);
            Divisor = divisor ?? new NumberOrReference(1);
            Offset = offset;
            Decimals = decimals ?? new NumberOrReference(0);
            ScaleByDecimals = scaleByDecimals;
        }

        public NumberOrReference Multiplier { get; }
        public NumberOrReference Divisor { get; }
        public decimal Offset { get; }
        public NumberOrReference Decimals { get; }

        /// <summary>The value is additionally divided by 10 to the power of the decimals.</summary>
        public bool ScaleByDecimals { get; }
    }

    /// <summary>A constant in displayed units, or a raw special value.</summary>
    public sealed class DefaultValue
    {
        internal DefaultValue(ScalarConstant constant, RawValue special, SourcePosition position)
        {
            Constant = constant;
            Special = special;
            Position = position;
        }

        public ScalarConstant Constant { get; }
        public RawValue Special { get; }
        internal SourcePosition Position { get; }
    }

    /// <summary>How a raw value is encoded, shown and limited. At most one of unit, options and bits is set.</summary>
    public sealed class Representation
    {
        private readonly OptionList _special;

        internal Representation(ItemProperties p, DataType? type, ByteOrder byteOrder, ByteOrder wordOrder)
        {
            TypeOrNull = type;
            Length = p.Length ?? 0;
            ByteOrder = byteOrder;
            WordOrder = wordOrder;
            Unit = p.Unit;
            Options = p.Options;
            Bits = p.Bits;
            _special = p.Special ?? OptionList.Empty;
            Display = p.Display ?? DisplayFormat.Default;
            FixedDecimals = type == DataType.Decimal && p.DisplayNames.ContainsKey("decimals") ? (int?)Display.Decimals.Constant : null;
            Digits = p.Digits ?? DecimalLine.MaxDigits;
            Min = p.Min;
            Max = p.Max;
            Step = p.Step;
            Default = p.Default;
            IsBroken = p.IsRepresentationBroken || p.Options?.IsBroken == true;
        }

        public DataType Type => TypeOrNull.GetValueOrDefault();

        /// <summary>Null only while a description with errors is being checked.</summary>
        internal DataType? TypeOrNull { get; }

        /// <summary>Length of a text in bytes.</summary>
        public int Length { get; }

        public ByteOrder ByteOrder { get; }
        public ByteOrder WordOrder { get; }
        public LocalizedText Unit { get; }
        public OptionList Options { get; }
        public IReadOnlyDictionary<int, LocalizedText> Bits { get; }
        public IReadOnlyList<NamedValue> Special => _special.Values;
        public DisplayFormat Display { get; }

        /// <summary>How many decimal places every value of a number with its own decimal point has; null if each has its own.</summary>
        internal int? FixedDecimals { get; }

        /// <summary>How many digits such a number can have.</summary>
        internal int Digits { get; }

        public NumberOrReference Min { get; }
        public NumberOrReference Max { get; }
        public decimal? Step { get; }
        public DefaultValue Default { get; }

        /// <summary>A part was refused while reading; checks that need all parts are skipped.</summary>
        internal bool IsBroken { get; }

        /// <summary>The special value with this raw value, or null.</summary>
        public NamedValue FindSpecial(RawValue raw) => _special.Find(raw);
    }
}
