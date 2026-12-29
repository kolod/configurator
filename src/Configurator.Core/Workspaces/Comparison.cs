using Configurator.Core.Archives;
using Configurator.Core.Descriptions;

namespace Configurator.Core.Workspaces
{
    /// <summary>See "Comparison result of a row" in data-model.md.</summary>
    public enum RowResult
    {
        /// <summary>There is nothing to compare, or the mode leaves the item out.</summary>
        None,
        Equal,
        Different,
        OnlyFirst,
        OnlySecond,

        /// <summary>One of the values was not read, so nothing can be said.</summary>
        NotComparable
    }

    internal static class Comparison
    {
        /// <summary>Counted as a difference and kept by "only differences".</summary>
        public static bool IsDifference(RowResult result) =>
            result == RowResult.Different || result == RowResult.OnlyFirst || result == RowResult.OnlySecond;

        /// <param name="item">Null when the description does not have it.</param>
        public static RowResult Compare(ItemKey key, Item item, IRowSource first, IRowSource second, ComparisonMode mode)
        {
            if (!VersionComparer.IsCompared(item, mode))
                return RowResult.None;
            if (first.IsUnread(key) || second.IsUnread(key))
                return RowResult.NotComparable;
            var a = first.Find(key);
            var b = second.Find(key);
            return a == null ? b == null ? RowResult.None : RowResult.OnlySecond :
                b == null ? RowResult.OnlyFirst :
                a.Equals(b) ? RowResult.Equal : RowResult.Different;
        }
    }
}
