using System;
using System.Collections.Generic;
using System.Linq;

namespace Configurator.Core.Values
{
    /// <summary>All values that the device can hold for one item, as the numbers the user sees.</summary>
    internal abstract class NumberLine
    {
        /// <summary>Limits of a multiplier or divisor; within them no calculation can overflow.</summary>
        public const decimal MinFactor = 0.000000001m;

        public const decimal MaxFactor = 1000000000m;
        public const int MaxDecimals = 9;

        protected NumberLine(int decimals) => Decimals = decimals;

        public int Decimals { get; }

        /// <summary>Distance between two device values; 0 when it is not constant.</summary>
        public abstract decimal Spacing { get; }

        /// <summary>Null when the value has no decimal number.</summary>
        public abstract decimal? Show(RawValue raw);

        public abstract bool IsInRange(decimal number);

        /// <summary>The raw value that is shown exactly as the number, or null.</summary>
        public abstract RawValue Find(decimal number);

        /// <summary>Shown numbers near the start, going down (-1) or up (1); the first may be beyond the start.</summary>
        public abstract IEnumerable<decimal> Walk(decimal start, int direction);

        /// <summary>
        /// Whether a scale may be used: factors within the limits, and different device values look different.
        /// </summary>
        public static bool IsUsable(decimal multiplier, decimal divisor, int decimals, bool scaleByDecimals) =>
            IsFactor(multiplier) && IsFactor(divisor) &&
            Math.Abs(multiplier) * (scaleByDecimals ? 1 : PowerOfTen(decimals)) >= Math.Abs(divisor);

        public static bool IsFactor(decimal value) => Math.Abs(value) >= MinFactor && Math.Abs(value) <= MaxFactor;

        public static decimal PowerOfTen(int power)
        {
            var result = 1m;
            for (; power > 0; power--)
                result *= 10;
            return result;
        }

        /// <summary>Half away from zero, never a negative zero.</summary>
        protected decimal Round(decimal value)
        {
            var result = Math.Round(value, Decimals, MidpointRounding.AwayFromZero);
            return result == 0 ? 0 : result;
        }
    }

    /// <summary>Whole numbers of a data type with a linear scale.</summary>
    internal sealed class IntegerLine : NumberLine
    {
        private readonly decimal _multiplier;
        private readonly decimal _divisor;
        private readonly decimal _offset;
        private readonly long _min;
        private readonly long _max;

        /// <summary>The scale must be usable, see <see cref="NumberLine.IsUsable"/>.</summary>
        public IntegerLine(DataType type, decimal multiplier, decimal divisor, decimal offset, int decimals,
            bool scaleByDecimals) : base(decimals)
        {
            _multiplier = multiplier;
            _divisor = scaleByDecimals ? divisor * PowerOfTen(decimals) : divisor;
            _offset = offset;
            _min = type.MinValue();
            _max = type.MaxValue();
        }

        public override decimal Spacing => Math.Abs(_multiplier / _divisor);

        private bool IsRising => _multiplier > 0 == _divisor > 0;
        private decimal Lowest => Show(IsRising ? _min : _max);
        private decimal Highest => Show(IsRising ? _max : _min);

        public override decimal? Show(RawValue raw) => Show(raw.Integer);

        public override bool IsInRange(decimal number) => number >= Lowest && number <= Highest;

        public override RawValue Find(decimal number)
        {
            if (!IsInRange(number))
                return null;
            // The displayed number is rounded, so the nearest device value may be one beside the calculated one.
            var middle = Estimate(number);
            for (var raw = Math.Max(middle - 1, _min); raw <= Math.Min(middle + 1, _max); raw++)
            {
                if (Show(raw) == number)
                    return RawValue.FromInteger(raw);
            }

            return null;
        }

        public override IEnumerable<decimal> Walk(decimal start, int direction)
        {
            var step = IsRising ? direction : -direction;
            var raw = Estimate(Math.Min(Math.Max(start, Lowest), Highest)) - step;
            for (raw = Math.Min(Math.Max(raw, _min), _max); raw >= _min && raw <= _max; raw += step)
                yield return Show(raw);
        }

        private decimal Show(long raw) => Round(raw * _multiplier / _divisor + _offset);

        /// <summary>Only for numbers in range: others could overflow.</summary>
        private long Estimate(decimal number) => (long)Math.Round((number - _offset) / _multiplier * _divisor);
    }

    /// <summary>32-bit floats; the decimals are only a matter of display.</summary>
    internal sealed class FloatLine : NumberLine
    {
        public FloatLine(int decimals) : base(decimals) { }

        public override decimal Spacing => 0;

        public override decimal? Show(RawValue raw)
        {
            var number = FloatNumber.ToDecimal(raw.FloatBits);
            return number == null ? (decimal?)null : Round(number.Value);
        }

        public override bool IsInRange(decimal number) => true;

        public override RawValue Find(decimal number)
        {
            var raw = RawValue.FromFloatBits(FloatNumber.Nearest(number));
            return Show(raw) == number ? raw : null;
        }

        /// <summary>Small numbers are limited by the decimals, large ones by the distance between floats.</summary>
        public override IEnumerable<decimal> Walk(decimal start, int direction)
        {
            var result = new List<decimal>();
            var bits = FloatNumber.Neighbour(FloatNumber.Nearest(start), -direction);
            for (var i = 0; i < 4; i++, bits = FloatNumber.Neighbour(bits, direction))
            {
                var shown = Show(RawValue.FromFloatBits(bits));
                if (shown != null)
                    result.Add(shown.Value);
            }

            var unit = 1 / PowerOfTen(Decimals);
            if (Math.Abs(start) < 1000000000000m)
            {
                var first = direction < 0 ? Math.Floor(start / unit) : Math.Ceiling(start / unit);
                result.AddRange(Enumerable.Range(0, 3).Select(i => (first + i * direction) * unit));
            }

            return direction < 0 ? result.OrderByDescending(n => n) : result.OrderBy(n => n);
        }
    }
}
