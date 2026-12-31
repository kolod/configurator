using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Configurator.Core.Routing
{
    /// <summary>
    /// A private key for a server of TLS. Windows accepts it only from a key container, a small file in the profile of the user (research R-3
    /// of specs/004-modbus-router); it is removed at the end, or by the next start of a program with the same prefix.
    /// </summary>
    internal sealed class KeyContainer : IDisposable
    {
        private const int ProviderType = 24; // PROV_RSA_AES
        private const int KeyBits = 2048;

        /// <param name="prefix">Of the names of all containers of a program; ASCII.</param>
        /// <param name="blob">A key of before, or null for a new one.</param>
        /// <exception cref="CryptographicException">Windows cannot make or take the key.</exception>
        public KeyContainer(string prefix, byte[] blob = null)
        {
            RemoveLeftovers(prefix);
            Name = prefix + GetProcessId() + "-" + BitConverter.ToString(Scram.CreateRandom(8)).Replace("-", "");
            Key = new RSACryptoServiceProvider(KeyBits, GetParameters(Name, CspProviderFlags.NoPrompt)) { PersistKeyInCsp = false };
            if (blob == null)
                return;
            try
            {
                Key.ImportCspBlob(blob);
                Key.PersistKeyInCsp = false;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public RSACryptoServiceProvider Key { get; }
        public string Name { get; }

        public void Dispose() => Key.Dispose(); // removes the container

        /// <summary>Containers of programs that were ended by force.</summary>
        public static void RemoveLeftovers(string prefix)
        {
            foreach (var name in GetContainers(prefix).Where(n => !IsRunning(prefix, n)))
            {
                try
                {
                    using (var key = new RSACryptoServiceProvider(GetParameters(name, CspProviderFlags.UseExistingKey | CspProviderFlags.NoPrompt)))
                        key.PersistKeyInCsp = false;
                }
                catch (CryptographicException)
                {
                    // Another one of these programs removes it at this moment.
                }
            }
        }

        public static IReadOnlyList<string> GetContainers(string prefix)
        {
            var names = new List<string>();
            if (!CryptAcquireContext(out var provider, null, null, ProviderType, VerifyContext))
                return names;
            try
            {
                for (var flags = First;; flags = Next)
                {
                    var length = 1024;
                    var name = new StringBuilder(length);
                    if (!CryptGetProvParam(provider, EnumerateContainers, name, ref length, flags))
                        return names;
                    if (name.ToString().StartsWith(prefix, StringComparison.Ordinal))
                        names.Add(name.ToString());
                }
            }
            finally
            {
                CryptReleaseContext(provider, 0);
            }
        }

        private static bool IsRunning(string prefix, string name)
        {
            if (!int.TryParse(name.Substring(prefix.Length).Split('-')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                return true; // not made by this program
            try
            {
                using (Process.GetProcessById(id))
                    return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static string GetProcessId()
        {
            using (var process = Process.GetCurrentProcess())
                return process.Id.ToString(CultureInfo.InvariantCulture);
        }

        private static CspParameters GetParameters(string name, CspProviderFlags flags) => new CspParameters(ProviderType, null, name) { Flags = flags };

        private const uint VerifyContext = 0xF0000000; // CRYPT_VERIFYCONTEXT
        private const uint EnumerateContainers = 2; // PP_ENUMCONTAINERS
        private const uint First = 1; // CRYPT_FIRST
        private const uint Next = 2; // CRYPT_NEXT

        [DllImport("advapi32.dll", EntryPoint = "CryptAcquireContextW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptAcquireContext(out IntPtr provider, string container, string name, uint type, uint flags);

        /// <summary>Gives names in the code page of Windows; those of these programs are ASCII.</summary>
        [DllImport("advapi32.dll", CharSet = CharSet.Ansi, SetLastError = true, BestFitMapping = false)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptGetProvParam(IntPtr provider, uint parameter, StringBuilder data, ref int length, uint flags);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptReleaseContext(IntPtr provider, uint flags);
    }
}
