using System;
using System.Linq;

namespace Configurator.Core.Values
{
    /// <summary>
    /// Exact conversion between 32-bit floats and decimal numbers. The casts of the .NET Framework round a float
    /// to 7 significant digits, so that 16777217 and 16777216 would look the same.
    /// </summary>
    internal static class FloatNumber
    {
        /// <summary>Null for not-a-number, infinity and values from 2^96.</summary>
        public static decimal? ToDecimal(uint bits)
        {
            var exponent = (int)(bits >> 23) & 0xFF;
            long mantissa = bits & 0x7FFFFF;
            if (exponent != 0)
                mantissa |= 0x800000;
            var power = Math.Max(exponent, 1) - 150;
            if (power > 72)
                return null;
            // Smaller parts are far below the 9 decimal places that can be shown.
            if (mantissa == 0 || power < -90)
                return 0;
            var result = power >= 0 ? mantissa * PowerOfTwo(power) : mantissa / PowerOfTwo(-power);
            return bits >> 31 == 0 ? result : -result;
        }

        /// <summary>The float nearest to the number.</summary>
        public static uint Nearest(decimal value)
        {
            var bits = RawValue.FromFloat((float)value).FloatBits;
            return new[] { bits, Neighbour(bits, -1), Neighbour(bits, 1) }
                .Where(b => ToDecimal(b) != null)
                .OrderBy(b => Math.Abs(ToDecimal(b).Value - value))
                .First();
        }

        /// <summary>The next smaller (-1) or larger (1) float.</summary>
        public static uint Neighbour(uint bits, int direction)
        {
            // Negative floats are ordered backwards by their bits.
            var magnitude = (int)(bits & 0x7FFFFFFF);
            var order = (bits >> 31 == 0 ? magnitude : -magnitude) + direction;
            return order >= 0 ? (uint)order : (uint)-order | 0x80000000;
        }

        private static decimal PowerOfTwo(int power)
        {
            var result = 1m;
            for (; power > 0; power--)
                result *= 2;
            return result;
        }
    }
}
