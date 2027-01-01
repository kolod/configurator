using System;
using System.Collections.Generic;
using System.Linq;

namespace Configurator.Core.Text
{
    public enum LineChange { None, Removed, Added }

    /// <summary>One line of a text that was changed, or near a change.</summary>
    public sealed class ChangedLine
    {
        internal ChangedLine(LineChange change, int number, string text) => (Change, Number, Text) = (change, number, text);

        public LineChange Change { get; }

        /// <summary>From 1: of a removed line in the old text, otherwise in the new one.</summary>
        public int Number { get; }

        public string Text { get; }
    }

    /// <summary>What was changed in a text, line by line.</summary>
    internal static class LineDifference
    {
        /// <summary>Lines around a change that show where it is.</summary>
        private const int Near = 2;

        /// <summary>A larger number of changes is shown as one block, because searching for the smallest one would take too long.</summary>
        private const int MaxChanges = 2000;

        /// <returns>Empty if the texts are equal; line ends do not count.</returns>
        public static IReadOnlyList<ChangedLine> Compare(string before, string after)
        {
            var (old, changed) = (Split(before), Split(after));
            var start = 0;
            while (start < old.Length && start < changed.Length && old[start] == changed[start])
                start++;
            var end = 0;
            while (end < old.Length - start && end < changed.Length - start && old[old.Length - 1 - end] == changed[changed.Length - 1 - end])
                end++;
            var all = new List<ChangedLine>();
            all.AddRange(Enumerable.Range(0, start).Select(i => new ChangedLine(LineChange.None, i + 1, changed[i])));
            all.AddRange(CompareMiddle(old, changed, start, old.Length - end, changed.Length - end));
            all.AddRange(Enumerable.Range(changed.Length - end, end).Select(i => new ChangedLine(LineChange.None, i + 1, changed[i])));

            var isNear = new bool[all.Count];
            for (var i = 0; i < all.Count; i++)
                for (var j = Math.Max(0, i - Near); all[i].Change != LineChange.None && j <= Math.Min(all.Count - 1, i + Near); j++)
                    isNear[j] = true;
            return all.Where((line, i) => isNear[i]).ToList();
        }

        private static string[] Split(string text) => text.Replace("\r\n", "\n").Split('\n');

        /// <summary>The method of Myers: the shortest way from one text to the other, with one more change in each round.</summary>
        private static IEnumerable<ChangedLine> CompareMiddle(string[] old, string[] changed, int start, int oldEnd, int changedEnd)
        {
            var (n, m) = (oldEnd - start, changedEnd - start);
            var rounds = new List<int[]>();
            var isFound = n == 0 && m == 0;
            // Of round d the furthest places on the diagonals -d … d, each at d + k.
            for (var d = 0; d <= Math.Min(n + m, MaxChanges) && !isFound; d++)
            {
                var previous = d == 0 ? null : rounds[d - 1];
                var places = new int[2 * d + 1];
                for (var k = -d; k <= d && !isFound; k += 2)
                {
                    var x = d == 0 ? 0 : IsDown(previous, d, k) ? previous[d - 1 + k + 1] : previous[d - 1 + k - 1] + 1;
                    while (x < n && x - k < m && old[start + x] == changed[start + x - k])
                        x++;
                    places[d + k] = x;
                    isFound = x >= n && x - k >= m;
                }

                rounds.Add(places);
            }

            if (!isFound)
                return Enumerable.Range(start, n).Select(Remove).Concat(Enumerable.Range(start, m).Select(Add));

            var result = new List<ChangedLine>();
            var (left, right) = (n, m);
            for (var d = rounds.Count - 1; d >= 0; d--)
            {
                var k = left - right;
                var isDown = d > 0 && IsDown(rounds[d - 1], d, k);
                var x = d == 0 ? 0 : isDown ? rounds[d - 1][d - 1 + k + 1] : rounds[d - 1][d - 1 + k - 1];
                var y = d == 0 ? 0 : x - (isDown ? k + 1 : k - 1);
                while (left > (isDown || d == 0 ? x : x + 1) && right > (isDown ? y + 1 : y))
                {
                    left--;
                    right--;
                    result.Add(new ChangedLine(LineChange.None, start + right + 1, changed[start + right]));
                }

                if (d == 0)
                    break;
                result.Add(isDown ? Add(start + y) : Remove(start + x));
                (left, right) = (x, y);
            }

            result.Reverse();
            return result;

            ChangedLine Remove(int i) => new ChangedLine(LineChange.Removed, i + 1, old[i]);
            ChangedLine Add(int i) => new ChangedLine(LineChange.Added, i + 1, changed[i]);
        }

        /// <summary>Whether the way to this diagonal comes from the one above, with an added line.</summary>
        private static bool IsDown(int[] previous, int d, int k) => k == -d || (k != d && previous[d - 1 + k - 1] < previous[d - 1 + k + 1]);
    }
}
