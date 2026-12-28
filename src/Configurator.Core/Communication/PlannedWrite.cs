using System.Collections.Generic;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;

namespace Configurator.Core.Communication
{
    /// <summary>The write condition of an item when the plan is made. It is checked again just before the write.</summary>
    public enum PlannedCondition
    {
        /// <summary>The item can always be written.</summary>
        None,
        True,

        /// <summary>Its values cannot be read, so the user must decide.</summary>
        Unknown,

        /// <summary>False now, and true with the other planned values.</summary>
        FalseUntilWritten
    }

    /// <summary>One change of a plan.</summary>
    public sealed class PlannedWrite
    {
        internal PlannedWrite(Item item, RawValue present, RawValue newValue, PlannedCondition condition, LocalizedText conditionText)
        {
            Item = item;
            Present = present;
            New = newValue;
            Condition = condition;
            ConditionText = conditionText;
        }

        public Item Item { get; }

        /// <summary>Null for a write-only item, whose value cannot be read.</summary>
        public RawValue Present { get; }

        public RawValue New { get; }
        public PlannedCondition Condition { get; }

        /// <summary>The explanation of the condition, or null.</summary>
        public LocalizedText ConditionText { get; }
    }

    /// <summary>Known values with some of them replaced.</summary>
    internal sealed class OverlaidValues : IValueLookup
    {
        private readonly IValueLookup _values;
        private readonly IReadOnlyDictionary<ItemKey, RawValue> _replaced;

        public OverlaidValues(IValueLookup values, IReadOnlyDictionary<ItemKey, RawValue> replaced)
        {
            _values = values;
            _replaced = replaced;
        }

        public int ReplacedCount => _replaced.Count;

        public RawValue Find(ItemKey key) => _replaced.TryGetValue(key, out var value) ? value : _values.Find(key);
    }
}
