using System;
using System.Collections.Generic;
using Configurator.Core.Descriptions;

namespace Configurator.Core.Values
{
    /// <summary>The known raw values of one device.</summary>
    public interface IValueLookup
    {
        /// <summary>The value, or null when it is not known.</summary>
        RawValue Find(ItemKey key);
    }

    /// <summary>A lookup over a dictionary.</summary>
    public sealed class ValueLookup : IValueLookup
    {
        /// <summary>Nothing is known.</summary>
        public static readonly IValueLookup Empty = new ValueLookup(new Dictionary<ItemKey, RawValue>());

        private readonly IReadOnlyDictionary<ItemKey, RawValue> _values;

        public ValueLookup(IReadOnlyDictionary<ItemKey, RawValue> values) =>
            _values = values ?? throw new ArgumentNullException(nameof(values));

        public RawValue Find(ItemKey key) => _values.TryGetValue(key, out var value) ? value : null;
    }
}
