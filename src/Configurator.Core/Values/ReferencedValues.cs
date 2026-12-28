using System.Collections.Generic;
using Configurator.Core.Descriptions;

namespace Configurator.Core.Values
{
    /// <summary>
    /// The numbers of other items during one conversion or evaluation. Each is calculated once, because an
    /// untrusted description can make the number of paths between items grow exponentially.
    /// </summary>
    internal sealed class ReferencedValues
    {
        private readonly ValueConverter _converter;
        private readonly IValueLookup _values;
        private readonly Dictionary<ItemKey, Entry> _numbers = new Dictionary<ItemKey, Entry>();

        public ReferencedValues(ValueConverter converter, IValueLookup values)
        {
            _converter = converter;
            _values = values;
        }

        /// <param name="referring">The item that contains the reference.</param>
        public Item FindItem(ItemReference reference, Item referring) => _converter.FindItem(reference.GetKey(referring));

        /// <summary>The raw value, or null when it is unknown or does not fit its item.</summary>
        public RawValue FindRaw(Item item)
        {
            var raw = _values.Find(item.Key);
            return raw != null && raw.Fits(item.Representation.Type, item.Representation.Length) ? raw : null;
        }

        /// <summary>
        /// The number for a limit or a scale. A special value such as "no limit" is not a number here and counts
        /// as unknown.
        /// </summary>
        public decimal? FindNumber(Item item)
        {
            var number = FindNumber(item, out var isSpecial);
            return isSpecial ? null : number;
        }

        /// <summary>The displayed number (the raw one for options), or null when it is unknown.</summary>
        public decimal? FindNumber(Item item, out bool isSpecial)
        {
            if (!_numbers.TryGetValue(item.Key, out var entry))
            {
                var raw = FindRaw(item);
                if (raw != null)
                {
                    entry.IsSpecial = item.Representation.FindSpecial(raw) != null;
                    entry.Number = item.Representation.Options != null && raw.Kind == RawValueKind.Integer
                        ? raw.Integer
                        : _converter.ResolveLine(item, this, out _, out _)?.Show(raw);
                }

                _numbers.Add(item.Key, entry);
            }

            isSpecial = entry.IsSpecial;
            return entry.Number;
        }

        private struct Entry
        {
            public decimal? Number;
            public bool IsSpecial;
        }
    }
}
