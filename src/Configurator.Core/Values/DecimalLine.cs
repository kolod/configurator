using System;
using System.Collections.Generic;

namespace Configurator.Core.Values
{
    /// <summary>
    /// Numbers that carry their own decimal point. The device shows only so many digits; a minus sign takes the place of one of them.
    /// </summary>
    internal sealed class DecimalLine : NumberLine
    {
        public const int MaxDigits = 6;

        private readonly int? _fixedDecimals;
        private readonly int _digits;

        /// <param name="fixedDecimals">The device keeps exactly so many; null if every value has its own.</param>
        public DecimalLine(int? fixedDecimals, int digits) : base(fixedDecimals ?? 0)
        {
            _fixedDecimals = fixedDecimals;
            _digits = digits;
        }

        /// <summary>Every value can have another decimal point.</summary>
        public override decimal Spacing => _fixedDecimals == null ? 0 : 1 / PowerOfTen(Decimals);

        private decimal Highest => (PowerOfTen(_digits) - 1) / PowerOfTen(Decimals);
        private decimal Lowest => -(PowerOfTen(_digits - 1) - 1) / PowerOfTen(Decimals);

        public override decimal? Show(RawValue raw) => raw.Decimal;
        public override bool IsInRange(decimal number) => number >= Lowest && number <= Highest;

        /// <summary>
        /// With the decimal places of the number, because they tell how it is meant. Zeros at its end are left out only if the device has no
        /// place for them.
        /// </summary>
        public override RawValue Find(decimal number)
        {
            if (!IsInRange(number))
                return null;
            for (var decimals = _fixedDecimals ?? Math.Min(RawValue.CountDecimals(number), RawValue.MaxDecimalPlaces); decimals >= 0; decimals--)
            {
                var mantissa = number * PowerOfTen(decimals);
                if (mantissa != decimal.Truncate(mantissa))
                    return null;
                if (HasPlace((long)mantissa, decimals))
                    return RawValue.FromDecimal((long)mantissa, decimals);
                if (_fixedDecimals != null)
                    return null;
            }

            return null;
        }

        /// <summary>The device can keep and show exactly this.</summary>
        public bool HasPlace(RawValue raw) => HasPlace(raw.Mantissa, raw.DecimalPlaces) && raw.DecimalPlaces == (_fixedDecimals ?? raw.DecimalPlaces);

        /// <summary>A zero stands before the decimal point.</summary>
        private bool HasPlace(long mantissa, int decimals)
        {
            var places = mantissa < 0 ? _digits - 1 : _digits;
            return decimals < places && Math.Abs(mantissa) < PowerOfTen(places);
        }

        public override IEnumerable<decimal> Walk(decimal start, int direction)
        {
            start = Math.Min(Math.Max(start, Lowest), Highest);
            var decimals = _fixedDecimals ?? Math.Min(RawValue.CountDecimals(start), _digits - 1);
            // The larger the number, the fewer places are left after the decimal point.
            while (_fixedDecimals == null && decimals > 0 && !HasPlace((long)(start * PowerOfTen(decimals)), decimals))
                decimals--;
            var factor = PowerOfTen(decimals);
            for (var mantissa = direction < 0 ? Math.Floor(start * factor) : Math.Ceiling(start * factor);
                 IsInRange(mantissa / factor);
                 mantissa += direction)
                yield return RawValue.FromDecimal((long)mantissa, decimals).Decimal;
        }
    }
}
