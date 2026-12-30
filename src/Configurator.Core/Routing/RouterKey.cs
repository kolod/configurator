using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Configurator.Core.Routing
{
    /// <summary>
    /// The common secret of the main program and a router: 95 random bits, written as 19 characters and a check
    /// character, so that it can be read out by phone (research R-2).
    /// </summary>
    public sealed class RouterKey
    {
        /// <summary>Without I, L, O and U.</summary>
        private const string Characters = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

        private const int Length = 20;
        private const int GroupLength = 4;

        private RouterKey(string password) => Password = password;

        /// <summary>In groups, for showing it to the user and for the settings.</summary>
        public string Text => string.Join("-", Enumerable.Range(0, Length / GroupLength).Select(i => Password.Substring(i * GroupLength, GroupLength)));

        /// <summary>For the proof.</summary>
        internal string Password { get; }

        public static RouterKey Create()
        {
            var random = new byte[Length - 1];
            using (var generator = RandomNumberGenerator.Create())
                generator.GetBytes(random);
            var text = string.Concat(random.Select(b => Characters[b % Characters.Length]));
            return new RouterKey(text + Characters[Check(text + Characters[0])]);
        }

        /// <summary>Letter case, spaces and hyphens do not matter; I and L are read as 1, O as 0.</summary>
        public static bool TryParse(string text, out RouterKey key)
        {
            key = null;
            var password = new StringBuilder();
            foreach (var character in text ?? "")
            {
                if (character == ' ' || character == '-')
                    continue;
                var upper = char.ToUpperInvariant(character);
                password.Append(upper == 'I' || upper == 'L' ? '1' : upper == 'O' ? '0' : upper);
                if (Characters.IndexOf(password[password.Length - 1]) < 0)
                    return false;
            }

            if (password.Length != Length || Check(password.ToString()) != 0)
                return false;
            key = new RouterKey(password.ToString());
            return true;
        }

        /// <summary>
        /// The remainder of the characters as a polynomial over GF(32), at 2, with x^5 + x^2 + 1. It is not 0 when one
        /// character is wrong or two are exchanged. This is no protection, only for typing mistakes.
        /// </summary>
        private static int Check(string text)
        {
            var sum = 0;
            foreach (var character in text)
            {
                sum <<= 1;
                if (sum >= 32)
                    sum ^= 0x25;
                sum ^= Characters.IndexOf(character);
            }

            return sum;
        }

        /// <summary>Without the key itself.</summary>
        public override string ToString() => nameof(RouterKey);
    }
}
