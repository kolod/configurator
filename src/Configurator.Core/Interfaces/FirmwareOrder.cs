using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Configurator.Core.Interfaces
{
    /// <summary>"Firmware order" in data-model.md: 1.10 is newer than 1.9.</summary>
    internal static class FirmwareOrder
    {
        private static readonly Regex Digits = new Regex("[0-9]+", RegexOptions.CultureInvariant);

        /// <summary>Negative when the first is older, 0 when equal, null when one of them has no digits.</summary>
        public static int? Compare(string first, string second)
        {
            var a = Split(first);
            var b = Split(second);
            if (a.Length == 0 || b.Length == 0)
                return null;
            for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
            {
                var x = i < a.Length ? a[i] : "";
                var y = i < b.Length ? b[i] : "";
                // Without leading zeros the longer number is the larger one, whatever its length.
                var order = x.Length != y.Length ? x.Length.CompareTo(y.Length) : string.CompareOrdinal(x, y);
                if (order != 0)
                    return order;
            }

            return 0;
        }

        private static string[] Split(string text) =>
            Digits.Matches(text ?? "").Cast<Match>().Select(m => m.Value.TrimStart('0')).ToArray();
    }
}
