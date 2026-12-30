using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Configurator.Core.Archives;
using Configurator.Core.Interfaces;
using Configurator.Core.Values;

namespace Configurator.Core.Communication.Oven
{
    /// <summary>Conversion between the data of a frame and raw values ("Values" in contracts/oven-exchange.md).</summary>
    internal static class OvenCodec
    {
        /// <summary>The first byte of a number with a decimal point: the sign, three bits for the decimal places, and the first digits.</summary>
        private const int SignBit = 0x80;

        private const int MantissaBits = 0xF;

        /// <param name="length">Of a text.</param>
        /// <param name="reason">Why there is no value.</param>
        public static RawValue Decode(IReadOnlyList<byte> data, DataType type, int length, out UnreadReason reason)
        {
            reason = UnreadReason.InvalidResponse;
            switch (type)
            {
                case DataType.Bool:
                    var flag = ReadInteger(data);
                    return flag == 0 || flag == 1 ? RawValue.FromBoolean(flag == 1) : null;
                case DataType.UInt8:
                case DataType.UInt16:
                    var number = ReadInteger(data);
                    return number <= type.MaxValue() ? RawValue.FromInteger(number.Value) : null;
                case DataType.Decimal:
                    if (data.Count < 1 || data.Count > 3)
                        return null;
                    var mantissa = data.Skip(1).Aggregate((long)(data[0] & MantissaBits), (sum, b) => sum << 8 | b);
                    return RawValue.FromDecimal((data[0] & SignBit) != 0 ? -mantissa : mantissa, data[0] >> 4 & 7);
                case DataType.Float32:
                    // Instead of a value the device sends the code of the reason why there is none.
                    if (data.Count == 1)
                        reason = UnreadReason.Rejected;
                    // The time of the measurement may follow.
                    return data.Count < 4 ? null : RawValue.FromFloatBits((uint)ReadInteger(data.Take(4).ToList()).Value);
                case DataType.Text:
                    return DecodeText(data, length);
                default:
                    return null;
            }
        }

        /// <summary>The data for a value of a type for which <see cref="CanWrite"/> is true.</summary>
        public static byte[] Encode(RawValue value, DataType type)
        {
            if (!CanWrite(type) || !value.Fits(type, 0))
                throw new ArgumentException("The value cannot be written.", nameof(value));
            if (value.Kind == RawValueKind.Boolean)
                return new[] { (byte)(value.Boolean ? 1 : 0) };
            if (value.Kind == RawValueKind.Integer)
                return value.Integer <= byte.MaxValue ? new[] { (byte)value.Integer } : new[] { (byte)(value.Integer >> 8), (byte)value.Integer };
            var digits = Math.Abs(value.Mantissa);
            // The program of the manufacturer always sends two bytes, or three if the number needs them.
            var last = digits > 0xFFF ? new[] { (byte)(digits >> 8), (byte)digits } : new[] { (byte)digits };
            var first = (value.Mantissa < 0 ? SignBit : 0) | value.DecimalPlaces << 4 | (int)(digits >> 8 * last.Length);
            return new[] { (byte)first }.Concat(last).ToArray();
        }

        public static bool CanWrite(DataType type) => OvenAddress.CanWrite(type);

        /// <summary>The first bytes are the most significant ones, as many as the device sends; null for none or more than four.</summary>
        private static long? ReadInteger(IReadOnlyList<byte> data) =>
            data.Count < 1 || data.Count > 4 ? (long?)null : data.Aggregate(0L, (sum, b) => sum << 8 | b);

        /// <summary>The characters come in reverse order, and spaces fill up what is left.</summary>
        private static RawValue DecodeText(IReadOnlyList<byte> data, int length)
        {
            if (data.Count > length)
                return null;
            return data.All(b => b >= 0x20 && b < 0x7F)
                ? RawValue.FromText(Encoding.ASCII.GetString(data.Reverse().ToArray()).Trim())
                : RawValue.FromBytes(data.Reverse().ToArray());
        }
    }
}
