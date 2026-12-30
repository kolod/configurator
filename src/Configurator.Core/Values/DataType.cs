using System;
using System.Collections.Generic;

namespace Configurator.Core.Values
{
    public enum DataType
    {
        Bool, Int8, UInt8, Int16, UInt16, Int32, UInt32, Float32, Bits8, Bits16, Bits32, Text,

        /// <summary>A number that carries its own decimal point.</summary>
        Decimal
    }

    public static class DataTypes
    {
        /// <summary>Contract names.</summary>
        public static IReadOnlyDictionary<string, DataType> Names { get; } = new Dictionary<string, DataType>
        {
            ["bool"] = DataType.Bool,
            ["int8"] = DataType.Int8,
            ["uint8"] = DataType.UInt8,
            ["int16"] = DataType.Int16,
            ["uint16"] = DataType.UInt16,
            ["int32"] = DataType.Int32,
            ["uint32"] = DataType.UInt32,
            ["float32"] = DataType.Float32,
            ["bits8"] = DataType.Bits8,
            ["bits16"] = DataType.Bits16,
            ["bits32"] = DataType.Bits32,
            ["text"] = DataType.Text,
            ["decimal"] = DataType.Decimal
        };

        public static bool IsBits(this DataType type) =>
            type == DataType.Bits8 || type == DataType.Bits16 || type == DataType.Bits32;

        /// <summary>Integers with a scale; bit fields are not included.</summary>
        public static bool IsInteger(this DataType type) => type >= DataType.Int8 && type <= DataType.UInt32;

        public static bool IsNumeric(this DataType type) => type.IsInteger() || type == DataType.Float32 || type == DataType.Decimal;

        /// <summary>Size in bits of a fixed-size type.</summary>
        public static int BitCount(this DataType type)
        {
            switch (type)
            {
                case DataType.Bool:
                    return 1;
                case DataType.Int8:
                case DataType.UInt8:
                case DataType.Bits8:
                    return 8;
                case DataType.Int16:
                case DataType.UInt16:
                case DataType.Bits16:
                    return 16;
                case DataType.Text:
                    throw new ArgumentException("Text has no fixed size.", nameof(type));
                default:
                    return 32;
            }
        }

        /// <summary>Smallest value of an integer or bit field type.</summary>
        public static long MinValue(this DataType type)
        {
            switch (type)
            {
                case DataType.Int8:
                    return sbyte.MinValue;
                case DataType.Int16:
                    return short.MinValue;
                case DataType.Int32:
                    return int.MinValue;
                default:
                    return 0;
            }
        }

        /// <summary>Largest value of an integer or bit field type.</summary>
        public static long MaxValue(this DataType type)
        {
            switch (type)
            {
                case DataType.Int8:
                    return sbyte.MaxValue;
                case DataType.Int16:
                    return short.MaxValue;
                case DataType.Int32:
                    return int.MaxValue;
                default:
                    return (1L << type.BitCount()) - 1;
            }
        }
    }
}
