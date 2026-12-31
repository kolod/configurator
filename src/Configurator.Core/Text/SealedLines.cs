using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Configurator.Core.Text
{
    /// <summary>Secrets in a <see cref="SettingsFile"/>, encrypted for the user of Windows. Another user or another computer finds none.</summary>
    internal sealed class SealedLines
    {
        private readonly string _purpose;

        /// <param name="purpose">Of all secrets of one program, ASCII. With the name of the line it keeps one secret from being put in the place of another one.</param>
        public SealedLines(string purpose) => _purpose = purpose;

        /// <summary>Null if it is missing or cannot be read by this user.</summary>
        public byte[] Open(SettingsFile file, string name)
        {
            try
            {
                var text = file.Get(name);
                return text == null ? null : ProtectedData.Unprotect(Convert.FromBase64String(text), GetPurpose(name), DataProtectionScope.CurrentUser);
            }
            catch (Exception e) when (e is FormatException || e is CryptographicException)
            {
                return null;
            }
        }

        /// <summary>The same secret is not written again, although it would look different.</summary>
        /// <param name="secret">Null removes it.</param>
        /// <exception cref="CryptographicException">Windows cannot protect it, for example without a loaded profile.</exception>
        public void Seal(SettingsFile file, string name, byte[] secret)
        {
            var present = Open(file, name);
            if (secret == null)
                file.Set(name, null);
            else if (present == null || !present.SequenceEqual(secret))
                file.Set(name, Convert.ToBase64String(ProtectedData.Protect(secret, GetPurpose(name), DataProtectionScope.CurrentUser)));
        }

        private byte[] GetPurpose(string name) => Encoding.ASCII.GetBytes(_purpose + " " + name);
    }
}
