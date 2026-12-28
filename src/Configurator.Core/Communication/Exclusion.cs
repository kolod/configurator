using Configurator.Core.Descriptions;
using Configurator.Core.Values;

namespace Configurator.Core.Communication
{
    /// <summary>Why a value is not going to be written.</summary>
    public enum ExclusionReason
    {
        ReadOnly,
        Volatile,
        Dangerous,
        Communication,
        DeviceSpecific,

        /// <summary>The version to restore has no value of the item.</summary>
        NoValueInVersion,

        /// <summary>The difference could not be shown to the user.</summary>
        PresentValueUnknown,

        /// <summary>More than one register, a part of one, or another area than "holding".</summary>
        NotWritableByFunction06,
        InvalidValue,

        /// <summary>A limit or a scale is not known.</summary>
        UndeterminedValue,
        ConditionNotMet,
        UnknownItem,
        Secret
    }

    /// <summary>A value that was asked for and is not going to be written.</summary>
    public sealed class Exclusion
    {
        internal Exclusion(ItemKey key, Item item, ExclusionReason reason, InputResult input = null, LocalizedText condition = null)
        {
            Key = key;
            Item = item;
            Reason = reason;
            Input = input;
            Condition = condition;
        }

        public ItemKey Key { get; }

        /// <summary>Null for <see cref="ExclusionReason.UnknownItem"/>.</summary>
        public Item Item { get; }

        public ExclusionReason Reason { get; }

        /// <summary>Only for an invalid or undetermined value: what is wrong with it.</summary>
        public InputResult Input { get; }

        /// <summary>Only for <see cref="ExclusionReason.ConditionNotMet"/>: its explanation, or null.</summary>
        public LocalizedText Condition { get; }
    }
}
