using System.Collections.Generic;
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
        internal OptionList(string id, IReadOnlyList<NamedValue> values)
        {
            Id = id;
            Values = values;
        }

        /// <summary>Null for a list that belongs to one parameter.</summary>
        public string Id { get; }

        public IReadOnlyList<NamedValue> Values { get; }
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
        internal Representation(ItemProperties p, DataType? type, ByteOrder byteOrder, ByteOrder wordOrder)
        {
            TypeOrNull = type;
            Length = p.Length ?? 0;
            ByteOrder = byteOrder;
            WordOrder = wordOrder;
            Unit = p.Unit;
            Options = p.Options;
            Bits = p.Bits;
            Special = p.Special ?? new NamedValue[0];
            Display = p.Display ?? DisplayFormat.Default;
            Min = p.Min;
            Max = p.Max;
            Step = p.Step;
            Default = p.Default;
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
        public IReadOnlyList<NamedValue> Special { get; }
        public DisplayFormat Display { get; }
        public NumberOrReference Min { get; }
        public NumberOrReference Max { get; }
        public decimal? Step { get; }
        public DefaultValue Default { get; }
    }
}
