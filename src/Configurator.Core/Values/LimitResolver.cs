using Configurator.Core.Descriptions;

namespace Configurator.Core.Values
{
    /// <summary>A minimum or maximum at one moment, in displayed units.</summary>
    internal struct ResolvedLimit
    {
        public ResolvedLimit(decimal? value, Item source)
        {
            Value = value;
            Source = source;
        }

        /// <summary>Null when there is no limit, or when it is unknown.</summary>
        public decimal? Value { get; }

        /// <summary>The item that holds the limit; null for a constant.</summary>
        public Item Source { get; }

        /// <summary>The item that holds the limit has no usable value; this is not "no limit".</summary>
        public bool IsUnknown => Value == null && Source != null;
    }

    /// <summary>The limits of one item with their references resolved.</summary>
    internal sealed class LimitResolver
    {
        private LimitResolver(ResolvedLimit min, ResolvedLimit max)
        {
            Min = min;
            Max = max;
        }

        public ResolvedLimit Min { get; }
        public ResolvedLimit Max { get; }

        public bool AreContradictory => Min.Value > Max.Value;

        public static LimitResolver Resolve(Item item, ReferencedValues values)
        {
            return new LimitResolver(ResolveOne(item.Representation.Min), ResolveOne(item.Representation.Max));

            ResolvedLimit ResolveOne(NumberOrReference limit)
            {
                if (limit?.Reference == null)
                    return new ResolvedLimit(limit?.Constant, null);
                var source = values.FindItem(limit.Reference, item);
                return new ResolvedLimit(values.FindNumber(source), source);
            }
        }

        public bool Contains(decimal number) => !(number < Min.Value) && !(number > Max.Value);

        /// <summary>Null when the number is within the limits.</summary>
        public InputResult Check(decimal number)
        {
            if (AreContradictory)
                return InputResult.Invalid(ValueReason.LimitsContradict, Max.Source ?? Min.Source);
            if (number < Min.Value)
                return InputResult.Invalid(ValueReason.BelowMinimum, Min.Source, Min.Value);
            if (number > Max.Value)
                return InputResult.Invalid(ValueReason.AboveMaximum, Max.Source, Max.Value);
            if (Min.IsUnknown || Max.IsUnknown)
                return InputResult.Undetermined(ValueReason.LimitUnknown, Min.IsUnknown ? Min.Source : Max.Source);
            return null;
        }
    }
}
