using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Configurator.Core.Descriptions;
using Configurator.Core.Resources;
using Configurator.Core.Values;

namespace Configurator.Core.Workspaces
{
    /// <summary>
    /// Reads what the user has entered for a parameter (FR-040, research R-10). The comma and the point both separate
    /// decimals, whatever the regional settings are. Nothing is ever rounded or corrected.
    /// </summary>
    public sealed class ValueInput
    {
        /// <summary>A decimal holds at least so many digits without rounding.</summary>
        private const int MaxDigits = 28;

        private readonly ValueConverter _converter;

        public ValueInput(DeviceDescription description) =>
            _converter = new ValueConverter(description ?? throw new ArgumentNullException(nameof(description)));

        /// <param name="text">
        /// A number in the units that are shown, the name of an option or of a special value in any language, the number
        /// of an option, or the content of a text parameter, which is taken as it is.
        /// </param>
        /// <param name="values">Those that belong together with the new value, because they may be its scale or limit.</param>
        public InputResult Parse(Item item, string text, IValueLookup values)
        {
            Read(item, text, values, out var result);
            return result;
        }

        /// <summary>
        /// The raw value also if only its limits forbid it, or are not known; then somebody else has to check it again with
        /// values read anew. Null if there is none.
        /// </summary>
        internal RawValue Read(Item item, string text, IValueLookup values, out InputResult result)
        {
            if (item == null)
                throw new ArgumentNullException(nameof(item));
            text = text ?? "";
            if (item.Representation.Type == DataType.Text)
            {
                result = _converter.ToRaw(item, text, values);
                return result.Raw;
            }

            var named = FindByName(item.Representation, text.Trim());
            if (named != null)
            {
                result = _converter.Check(item, named, values);
                return result.Raw;
            }

            var reason = ReadNumber(text.Trim(), item.Representation.Type == DataType.Decimal, out var number);
            if (reason != ValueReason.None)
            {
                result = InputResult.Invalid(reason);
                return null;
            }

            result = _converter.ToRaw(item, number, values);
            return result.Raw ?? _converter.FindRaw(item, number, values);
        }

        /// <summary>Whether a value that was chosen from a list may be set.</summary>
        internal InputResult Check(Item item, RawValue value, IValueLookup values) => _converter.Check(item, value, values);

        /// <summary>Null also when two values have this name, so that the user has to choose from the list.</summary>
        private static RawValue FindByName(Representation representation, string text)
        {
            if (text.Length == 0)
                return null;
            var found = (representation.Options?.Values ?? new NamedValue[0]).Concat(representation.Special)
                .Where(v => TextTables.Languages.Any(l => string.Equals(v.Name.Get(l).Trim(), text, StringComparison.OrdinalIgnoreCase)))
                .Select(v => v.Value).Distinct().Take(2).ToList();
            return found.Count == 1 ? found[0] : null;
        }

        /// <param name="keepsZeros">Zeros at the end are part of the value.</param>
        private static ValueReason ReadNumber(string text, bool keepsZeros, out decimal number)
        {
            number = 0;
            var start = text.Length > 0 && (text[0] == '-' || text[0] == '+') ? 1 : 0;
            var separator = text.IndexOfAny(new[] { ',', '.' });
            var digits = separator < 0 ? text.Substring(start) : text.Substring(start, Math.Max(separator - start, 0));
            var decimals = separator < 0 ? "" : text.Substring(separator + 1);
            if (digits.Length + decimals.Length == 0 || !(digits + decimals).All(c => c >= '0' && c <= '9'))
                return ValueReason.MalformedNumber;

            digits = digits.TrimStart('0');
            if (!keepsZeros || decimals.Length > RawValue.MaxDecimalPlaces)
                decimals = decimals.TrimEnd('0');
            if (digits.Length > MaxDigits)
                return ValueReason.OutsideDataType;
            // Reading it would round it.
            if (digits.Length + decimals.Length > MaxDigits)
                return ValueReason.BetweenDeviceValues;
            number = decimal.Parse("0" + digits + "." + decimals, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            if (text[0] == '-')
                number = -number;
            return ValueReason.None;
        }
    }
}
