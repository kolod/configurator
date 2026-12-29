using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;

namespace Configurator.Core.Archives
{
    /// <summary>What a comparison is about (FR-027a).</summary>
    public enum ComparisonMode
    {
        /// <summary>Without diagnostic values, which differ almost always and say nothing about the settings.</summary>
        Settings,

        /// <summary>Diagnostic values too, for example the record of faults.</summary>
        Everything
    }

    public enum DifferenceKind { Different, OnlyInFirst, OnlyInSecond, UnreadInFirst, UnreadInSecond }

    /// <summary>One item whose device value is not the same in two versions.</summary>
    public sealed class VersionDifference
    {
        internal VersionDifference(ItemKey key, Item item, DifferenceKind kind, RawValue first, RawValue second,
            UnreadReason? unreadReason)
        {
            Key = key;
            Item = item;
            Kind = kind;
            First = first;
            Second = second;
            UnreadReason = unreadReason;
        }

        public ItemKey Key { get; }

        /// <summary>Null when the description does not have the item.</summary>
        public Item Item { get; }

        public DifferenceKind Kind { get; }

        /// <summary>Null when the first version has no value.</summary>
        public RawValue First { get; }

        /// <summary>Null when the second version has no value.</summary>
        public RawValue Second { get; }

        /// <summary>Why one version has no value, when it is recorded.</summary>
        public UnreadReason? UnreadReason { get; }
    }

    /// <summary>Compares two sets of values by device value (FR-036); drafts just read from a device too.</summary>
    public static class VersionComparer
    {
        /// <summary>
        /// The differences in display order, then items unknown to the description by number. The caller has to say
        /// whether diagnostic values count, so that they are never left out without notice.
        /// </summary>
        public static IReadOnlyList<VersionDifference> Compare(DeviceDescription description, ValueVersion first, ValueVersion second, ComparisonMode mode)
        {
            var unknown = first.Values.Keys.Concat(second.Values.Keys).Distinct()
                .Where(k => description.Find(k) == null)
                .OrderBy(k => k.ToString(), StringComparer.Ordinal);
            return description.Items.Where(i => IsCompared(i, mode)).Select(i => i.Key).Concat(unknown)
                .Select(k => Compare(k, description.Find(k), first, second))
                .Where(d => d != null).ToList();
        }

        /// <param name="item">Null when the description does not have it; then it counts as a setting.</param>
        internal static bool IsCompared(Item item, ComparisonMode mode) => mode == ComparisonMode.Everything || item?.IsDiagnostic != true;

        private static VersionDifference Compare(ItemKey key, Item item, ValueVersion first, ValueVersion second)
        {
            var a = first.Find(key);
            var b = second.Find(key);
            // Two items without a value are not a difference, whatever the reasons are.
            if (Equals(a, b))
                return null;
            if (a != null && b != null)
                return new VersionDifference(key, item, DifferenceKind.Different, a, b, null);
            var reason = (a == null ? first : second).Unread.TryGetValue(key, out var found) ? found : (UnreadReason?)null;
            var kind = a == null
                ? reason != null ? DifferenceKind.UnreadInFirst : DifferenceKind.OnlyInSecond
                : reason != null ? DifferenceKind.UnreadInSecond : DifferenceKind.OnlyInFirst;
            return new VersionDifference(key, item, kind, a, b, reason);
        }
    }
}
