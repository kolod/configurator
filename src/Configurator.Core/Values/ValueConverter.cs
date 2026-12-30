using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Descriptions;

namespace Configurator.Core.Values
{
    /// <summary>
    /// Converts between raw and displayed values and decides whether a value may be written; see "Conversion"
    /// and "Order of checks" in data-model.md. Nothing is ever rounded or clamped silently.
    /// </summary>
    public sealed class ValueConverter
    {
        /// <summary>How many device values are tried when looking for a valid neighbour.</summary>
        private const int MaxNeighbourSteps = 1000;

        private readonly Func<ItemKey, Item> _find;

        public ValueConverter(DeviceDescription description) : this(description.Find) { }

        /// <param name="find">Must know every item that is referred to, unless no values are known.</param>
        internal ValueConverter(Func<ItemKey, Item> find) => _find = find;

        internal Item FindItem(ItemKey key) => _find(key);

        /// <summary>What to show for a raw value; a value that has no meaning is shown raw and marked.</summary>
        public DisplayValue ToDisplay(Item item, RawValue raw, IValueLookup values) =>
            ToDisplay(item, raw, new ReferencedValues(this, values));

        /// <summary>The raw value for a number in displayed units; for options and bits it is the raw number.</summary>
        public InputResult ToRaw(Item item, decimal number, IValueLookup values) =>
            ToRaw(item, number, new ReferencedValues(this, values), true);

        /// <summary>The raw value for the content of a text item.</summary>
        public InputResult ToRaw(Item item, string text, IValueLookup values) =>
            Check(item, RawValue.FromText(text), values);

        /// <summary>Whether a raw value (a chosen option or special value, a value of a backup) may be written.</summary>
        public InputResult Check(Item item, RawValue raw, IValueLookup values) =>
            Check(item, raw, new ReferencedValues(this, values), true);

        /// <summary>The raw value for a number without regard to limits and steps; null if there is none or the scale is not known.</summary>
        internal RawValue FindRaw(Item item, decimal number, IValueLookup values) =>
            item.Representation.Options != null ? null : ResolveLine(item, new ReferencedValues(this, values), out _, out _)?.Find(number);

        /// <summary>
        /// The device value of the default value, by the scale of the same values; null if there is none, or if it cannot be
        /// told exactly (research R-23).
        /// </summary>
        internal RawValue FindDefault(Item item, IValueLookup values)
        {
            var r = item.Representation;
            var constant = r.Default?.Constant;
            if (constant == null)
                return r.Default?.Special;
            if (r.Type == DataType.Text)
                return RawValue.FromText(constant.Text);
            if (r.Type == DataType.Bool)
                return constant.Boolean != null ? RawValue.FromBoolean(constant.Boolean.Value) :
                    constant.Number != null ? RawValue.FromBoolean(constant.Number != 0) : null;
            if (constant.Number == null)
                return null;
            // The description was refused if the number of an option is not a whole one.
            return r.Options != null ? RawValue.FromInteger((long)constant.Number) : FindRaw(item, constant.Number.Value, values);
        }

        /// <summary>For checking many values: a refused one comes without its neighbours.</summary>
        internal InputResult ToRawWithoutNeighbours(Item item, decimal number, IValueLookup values) =>
            ToRaw(item, number, new ReferencedValues(this, values), false);

        private DisplayValue ToDisplay(Item item, RawValue raw, ReferencedValues values)
        {
            var r = item.Representation;
            DisplayValue Unknown(ValueReason why) => new DisplayValue(DisplayKind.Unknown, raw, reason: why);

            var mismatch = FindMismatch(r, raw);
            if (mismatch != ValueReason.None)
                return Unknown(mismatch);
            var special = r.FindSpecial(raw);
            if (special != null)
                return new DisplayValue(DisplayKind.Special, raw, name: special.Name);
            if (r.Options != null)
            {
                var option = r.Options.Find(raw);
                return option == null
                    ? Unknown(ValueReason.NotAnOption)
                    : new DisplayValue(DisplayKind.Option, raw, name: option.Name);
            }

            if (r.Type == DataType.Text)
                return new DisplayValue(DisplayKind.Text, raw, unit: r.Unit);
            if (r.Type == DataType.Bool)
                return new DisplayValue(DisplayKind.Boolean, raw);

            var line = ResolveLine(item, values, out var reason, out _);
            if (line == null)
                return Unknown(reason);
            var number = line.Show(raw);
            return number == null
                ? Unknown(ValueReason.NotANumber)
                : new DisplayValue(DisplayKind.Number, raw, number, raw.Kind == RawValueKind.Decimal ? raw.DecimalPlaces : line.Decimals, unit: r.Unit);
        }

        private InputResult ToRaw(Item item, decimal number, ReferencedValues values, bool withNeighbours)
        {
            var r = item.Representation;
            if (r.Type == DataType.Text)
                return InputResult.Invalid(ValueReason.WrongKind);
            if (r.Type == DataType.Bool || r.Options != null)
            {
                var refusal = r.Options != null ? ValueReason.NotAnOption : ValueReason.OutsideDataType;
                if (number != decimal.Truncate(number) || number < int.MinValue || number > uint.MaxValue)
                    return InputResult.Invalid(refusal);
                if (r.Type != DataType.Bool)
                    return Check(item, RawValue.FromInteger((long)number), values, withNeighbours);
                return number == 0 || number == 1
                    ? Check(item, RawValue.FromBoolean(number == 1), values, withNeighbours)
                    : InputResult.Invalid(refusal);
            }

            var line = ResolveLine(item, values, out var reason, out var source);
            if (line == null)
                return InputResult.Undetermined(reason, source);
            var raw = line.Find(number);
            if (raw != null)
                return Check(item, raw, values, withNeighbours);
            var result = InputResult.Invalid(line.IsInRange(number)
                ? ValueReason.BetweenDeviceValues
                : ValueReason.OutsideDataType);
            return withNeighbours
                ? AddNeighbours(result, item, number, line, LimitResolver.Resolve(item, values), values)
                : result;
        }

        private InputResult Check(Item item, RawValue raw, ReferencedValues values, bool withNeighbours)
        {
            var r = item.Representation;
            var mismatch = FindMismatch(r, raw);
            if (mismatch != ValueReason.None)
                return InputResult.Invalid(mismatch);
            if (r.FindSpecial(raw) != null)
                return InputResult.Valid(raw);
            if (r.Options != null)
                return r.Options.Find(raw) == null
                    ? InputResult.Invalid(ValueReason.NotAnOption)
                    : InputResult.Valid(raw);
            if (r.Type == DataType.Float32 && FloatNumber.ToDecimal(raw.FloatBits) == null)
                return InputResult.Invalid(ValueReason.NotANumber);
            if (r.Type == DataType.Decimal && !new DecimalLine(r.FixedDecimals, r.Digits).HasPlace(raw))
                return InputResult.Invalid(ValueReason.BetweenDeviceValues);
            if (r.Min == null && r.Max == null && r.Step == null)
                return InputResult.Valid(raw);

            var line = ResolveLine(item, values, out var reason, out var source);
            if (line == null)
                return InputResult.Undetermined(reason, source);
            var number = line.Show(raw).Value;
            var limits = LimitResolver.Resolve(item, values);
            var refusal = IsOnStep(number, r.Step)
                ? limits.Check(number)
                : InputResult.Invalid(ValueReason.BetweenSteps);
            if (refusal == null)
                return InputResult.Valid(raw);
            return withNeighbours && refusal.Status == InputStatus.Invalid
                ? AddNeighbours(refusal, item, number, line, limits, values)
                : refusal;
        }

        private static ValueReason FindMismatch(Representation r, RawValue raw)
        {
            if (raw.Fits(r.Type, r.Length))
                return ValueReason.None;
            switch (raw.Kind)
            {
                case RawValueKind.Integer when r.Type.IsInteger() || r.Type.IsBits():
                    return ValueReason.OutsideDataType;
                case RawValueKind.Text when r.Type == DataType.Text && raw.IsValidText:
                case RawValueKind.Bytes when r.Type == DataType.Text:
                    return ValueReason.TextTooLong;
                default:
                    return ValueReason.WrongKind;
            }
        }

        /// <summary>The scale of a numeric item or bit field at this moment, or null with the reason.</summary>
        internal NumberLine ResolveLine(Item item, ReferencedValues values, out ValueReason reason, out Item source)
        {
            reason = ValueReason.WrongKind;
            source = null;
            var r = item.Representation;
            if (r.Type == DataType.Text || r.Type == DataType.Bool)
                return null;

            if (r.Type == DataType.Decimal)
                return new DecimalLine(r.FixedDecimals, r.Digits);
            var numbers = new decimal[3];
            var parts = new[] { r.Display.Multiplier, r.Display.Divisor, r.Display.Decimals };
            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i].Reference == null ? null : values.FindItem(parts[i].Reference, item);
                source = source ?? part;
                var number = part == null ? parts[i].Constant : values.FindNumber(part);
                if (number == null)
                {
                    reason = ValueReason.ScaleUnknown;
                    source = part;
                    return null;
                }

                numbers[i] = number.Value;
            }

            reason = ValueReason.ScaleUnusable;
            if (numbers[2] < 0 || numbers[2] > NumberLine.MaxDecimals || numbers[2] != decimal.Truncate(numbers[2]))
            {
                source = r.Display.Decimals.Reference == null ? source : values.FindItem(r.Display.Decimals.Reference, item);
                return null;
            }

            var decimals = (int)numbers[2];
            if (r.Type == DataType.Float32)
                return new FloatLine(decimals);
            return NumberLine.IsUsable(numbers[0], numbers[1], decimals, r.Display.ScaleByDecimals)
                ? new IntegerLine(r.Type, numbers[0], numbers[1], r.Display.Offset, decimals, r.Display.ScaleByDecimals)
                : null;
        }

        private InputResult AddNeighbours(InputResult result, Item item, decimal number, NumberLine line,
            LimitResolver limits, ReferencedValues values)
        {
            if (limits.AreContradictory)
                return result;
            return result.WithNeighbours(Find(-1), Find(1));

            DisplayValue Find(int direction)
            {
                var step = item.Representation.Step;
                var start = direction < 0
                    ? Math.Min(number, limits.Max.Value ?? number)
                    : Math.Max(number, limits.Min.Value ?? number);
                // Going along the wider of the two grids needs fewer attempts.
                var candidates = step > line.Spacing ? StepGrid(step.Value, start, direction) : line.Walk(start, direction);
                foreach (var candidate in candidates.Take(MaxNeighbourSteps))
                {
                    if (direction < 0 ? candidate >= number : candidate <= number)
                        continue;
                    var raw = IsOnStep(candidate, step) && limits.Contains(candidate) ? line.Find(candidate) : null;
                    if (raw != null && item.Representation.FindSpecial(raw) == null)
                        return ToDisplay(item, raw, values);
                }

                return null;
            }
        }

        private static bool IsOnStep(decimal number, decimal? step)
        {
            if (step == null)
                return true;
            var count = TryCalculate(() => Math.Round(number / step.Value));
            return count != null && TryCalculate(() => count.Value * step.Value) == number;
        }

        private static IEnumerable<decimal> StepGrid(decimal step, decimal start, int direction)
        {
            var count = TryCalculate(() => direction < 0 ? Math.Floor(start / step) : Math.Ceiling(start / step));
            while (count != null)
            {
                var value = TryCalculate(() => count.Value * step);
                if (value == null)
                    yield break;
                yield return value.Value;
                count = TryCalculate(() => count.Value + direction);
            }
        }

        /// <summary>Null when the result is too large for a decimal; steps and floats have no common limit.</summary>
        private static decimal? TryCalculate(Func<decimal> calculate)
        {
            try
            {
                return calculate();
            }
            catch (OverflowException)
            {
                return null;
            }
        }
    }
}
