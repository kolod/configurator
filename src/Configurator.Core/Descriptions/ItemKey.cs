using System;
using System.Text.RegularExpressions;

namespace Configurator.Core.Descriptions
{
    /// <summary>
    /// The address of a value in a description: "P00.03" or "P02.01[2]". The number is text exactly as the
    /// manufacturer writes it; only the brackets have a meaning.
    /// </summary>
    public sealed class ItemKey : IEquatable<ItemKey>
    {
        private static readonly Regex NumberPattern = new Regex(@"^[^\[\]\s]([^\[\]\r\n]*[^\[\]\s])?$", RegexOptions.CultureInvariant);

        public ItemKey(string number, string sub = null)
        {
            if (!IsValidNumber(number) || (sub != null && !IsValidNumber(sub)))
                throw new ArgumentException("Not a valid parameter number.");
            Number = number;
            Sub = sub;
        }

        private ItemKey(ItemKey parameter, string sub)
        {
            Number = parameter.Number;
            Sub = sub;
        }

        public string Number { get; }

        /// <summary>The subparameter number, or null.</summary>
        public string Sub { get; }

        /// <summary>Up to 50 characters without brackets, line breaks and surrounding spaces.</summary>
        public static bool IsValidNumber(string text) => text != null && text.Length <= 50 && NumberPattern.IsMatch(text);

        public static bool TryParse(string text, out ItemKey key)
        {
            key = null;
            if (text == null)
                return false;
            string sub = null;
            var number = text;
            var open = text.IndexOf('[');
            if (open >= 0)
            {
                if (!text.EndsWith("]", StringComparison.Ordinal))
                    return false;
                number = text.Substring(0, open);
                sub = text.Substring(open + 1, text.Length - open - 2);
            }

            if (!IsValidNumber(number) || (sub != null && !IsValidNumber(sub)))
                return false;
            key = new ItemKey(number, sub);
            return true;
        }

        /// <summary>The same parameter with a subparameter number that is known to be valid.</summary>
        internal ItemKey WithSub(string sub) => new ItemKey(this, sub);

        public bool Equals(ItemKey other) => other != null && Number == other.Number && Sub == other.Sub;
        public override bool Equals(object obj) => Equals(obj as ItemKey);
        public override int GetHashCode() => (Number.GetHashCode() * 397) ^ (Sub?.GetHashCode() ?? 0);
        public override string ToString() => Sub == null ? Number : $"{Number}[{Sub}]";
    }
}
