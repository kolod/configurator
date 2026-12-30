using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Configurator.Core.Routing
{
    /// <summary>
    /// The certificate of a router for one start. Windows accepts its private key only from a key container, a small
    /// file in the profile of the user (research R-3); it is removed at the end, or by the next start.
    /// </summary>
    internal sealed class RouterCertificate : IDisposable
    {
        private const string Prefix = "ConfiguratorRouter-";
        private const int ProviderType = 24; // PROV_RSA_AES
        private const int KeyBits = 2048;

        private readonly RSACryptoServiceProvider _key;

        /// <exception cref="CryptographicException">Windows cannot make the key.</exception>
        public RouterCertificate()
        {
            RemoveLeftovers();
            ContainerName = Prefix + GetProcessId() + "-" + BitConverter.ToString(Scram.CreateRandom(8)).Replace("-", "");
            _key = new RSACryptoServiceProvider(KeyBits, GetParameters(ContainerName, CspProviderFlags.NoPrompt)) { PersistKeyInCsp = false };
            try
            {
                // Nobody checks the times or the name; the proof of the key is bound to the certificate itself.
                Certificate = new CertificateRequest("CN=configurator router", _key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                    .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
                Binding = GetBinding(Certificate);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public X509Certificate2 Certificate { get; }

        /// <summary>The channel binding "tls-server-end-point".</summary>
        public byte[] Binding { get; }

        internal string ContainerName { get; }

        public static byte[] GetBinding(X509Certificate certificate) => Scram.Hash(certificate.GetRawCertData());

        public void Dispose()
        {
            Certificate?.Dispose();
            _key.Dispose(); // removes the container
        }

        /// <summary>Containers of routers that were ended by force.</summary>
        internal static void RemoveLeftovers()
        {
            foreach (var name in GetContainers().Where(n => !IsRunning(n)))
            {
                try
                {
                    using (var key = new RSACryptoServiceProvider(GetParameters(name, CspProviderFlags.UseExistingKey | CspProviderFlags.NoPrompt)))
                        key.PersistKeyInCsp = false;
                }
                catch (CryptographicException)
                {
                    // Another router removes it at this moment.
                }
            }
        }

        internal static IReadOnlyList<string> GetContainers()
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
                    if (name.ToString().StartsWith(Prefix, StringComparison.Ordinal))
                        names.Add(name.ToString());
                }
            }
            finally
            {
                CryptReleaseContext(provider, 0);
            }
        }

        private static bool IsRunning(string name)
        {
            if (!int.TryParse(name.Substring(Prefix.Length).Split('-')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id))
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

        /// <summary>Gives names in the code page of Windows; those of this program are ASCII.</summary>
        [DllImport("advapi32.dll", CharSet = CharSet.Ansi, SetLastError = true, BestFitMapping = false)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptGetProvParam(IntPtr provider, uint parameter, StringBuilder data, ref int length, uint flags);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptReleaseContext(IntPtr provider, uint flags);
    }
}
