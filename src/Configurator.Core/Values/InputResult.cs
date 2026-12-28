using Configurator.Core.Descriptions;

namespace Configurator.Core.Values
{
    public enum InputStatus
    {
        Valid,
        Invalid,

        /// <summary>A value of another item is needed and is not known; the value must not be written.</summary>
        Undetermined
    }

    /// <summary>The result of checking a value before it may be written.</summary>
    public sealed class InputResult
    {
        private InputResult(InputStatus status, RawValue raw, ValueReason reason, Item relatedItem, decimal? limit,
            DisplayValue lower, DisplayValue upper)
        {
            Status = status;
            Raw = raw;
            Reason = reason;
            RelatedItem = relatedItem;
            Limit = limit;
            Lower = lower;
            Upper = upper;
        }

        public InputStatus Status { get; }

        /// <summary>The value for the device; null unless the result is valid.</summary>
        public RawValue Raw { get; }

        public ValueReason Reason { get; }

        /// <summary>The other item that limits or scales this one, when it is the cause; otherwise null.</summary>
        public Item RelatedItem { get; }

        /// <summary>The violated minimum or maximum in displayed units.</summary>
        public decimal? Limit { get; }

        /// <summary>The nearest valid value below the refused one, or null.</summary>
        public DisplayValue Lower { get; }

        /// <summary>The nearest valid value above the refused one, or null.</summary>
        public DisplayValue Upper { get; }

        internal static InputResult Valid(RawValue raw) =>
            new InputResult(InputStatus.Valid, raw, ValueReason.None, null, null, null, null);

        internal static InputResult Invalid(ValueReason reason, Item relatedItem = null, decimal? limit = null) =>
            new InputResult(InputStatus.Invalid, null, reason, relatedItem, limit, null, null);

        internal static InputResult Undetermined(ValueReason reason, Item relatedItem) =>
            new InputResult(InputStatus.Undetermined, null, reason, relatedItem, null, null, null);

        internal InputResult WithNeighbours(DisplayValue lower, DisplayValue upper) =>
            new InputResult(Status, Raw, Reason, RelatedItem, Limit, lower, upper);
    }
}
