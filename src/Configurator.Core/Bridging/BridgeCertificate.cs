using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Configurator.Core.Routing;

namespace Configurator.Core.Bridging
{
    /// <summary>
    /// How an agent recognises the bridge: a certificate that the bridge has made itself, with its private key. The same after every start, so
    /// that the settings of the agent stay valid (FR-028, research R-1).
    /// </summary>
    internal sealed class BridgeIdentity
    {
        private const int Years = 20;
        private const string AddressesOid = "2.5.29.17";

        private BridgeIdentity(byte[] certificate, byte[] key, IReadOnlyList<IPAddress> addresses) => (Certificate, Key, Addresses) = (certificate, key, addresses);

        /// <summary>The public part.</summary>
        public byte[] Certificate { get; }

        /// <summary>The private key as Windows writes it.</summary>
        public byte[] Key { get; }

        public IReadOnlyList<IPAddress> Addresses { get; }

        /// <summary>The certificate as agents read it.</summary>
        public string Pem => "-----BEGIN CERTIFICATE-----\n" + Convert.ToBase64String(Certificate, Base64FormattingOptions.InsertLineBreaks).Replace("\r", "") + "\n-----END CERTIFICATE-----\n";

        /// <summary>The SHA-256 of the certificate, in the usual form.</summary>
        public string Fingerprint => BitConverter.ToString(Scram.Hash(Certificate)).Replace('-', ':');

        /// <exception cref="CryptographicException">Windows cannot make the key.</exception>
        public static BridgeIdentity Create(params IPAddress[] addresses)
        {
            using (var container = new KeyContainer(ServerReceiver.KeyPrefix))
            {
                var request = new CertificateRequest("CN=Configurator bridge", container.Key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var names = new SubjectAlternativeNameBuilder();
                foreach (var address in addresses.Distinct())
                    names.AddIpAddress(address);
                request.CertificateExtensions.Add(names.Build());
                // Not an authority, so that nobody can imitate other servers with it. Without the field "key usage", because Claude Code refuses it then.
                request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
                using (var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(Years)))
                    return new BridgeIdentity(certificate.RawData, container.Key.ExportCspBlob(true), GetAddresses(certificate));
            }
        }

        /// <summary>For the settings, where it is encrypted.</summary>
        public byte[] ToBytes() => BitConverter.GetBytes(Certificate.Length).Concat(Certificate).Concat(Key).ToArray();

        /// <summary>Null if it is damaged or its time is over.</summary>
        public static BridgeIdentity TryParse(byte[] bytes)
        {
            var length = bytes != null && bytes.Length > 4 ? BitConverter.ToInt32(bytes, 0) : 0;
            if (length < 1 || length >= bytes.Length - 4)
                return null;
            try
            {
                var raw = bytes.Skip(4).Take(length).ToArray();
                using (var certificate = new X509Certificate2(raw))
                    return certificate.NotAfter < DateTime.Now ? null : new BridgeIdentity(raw, bytes.Skip(4 + length).ToArray(), GetAddresses(certificate));
            }
            catch (CryptographicException)
            {
                return null;
            }
        }

        /// <summary>A list whose entries have a kind, 7 for an address, and a length, which are both one byte here.</summary>
        private static IReadOnlyList<IPAddress> GetAddresses(X509Certificate2 certificate)
        {
            var addresses = new List<IPAddress>();
            var data = certificate.Extensions[AddressesOid]?.RawData ?? new byte[0];
            for (var i = 2; i + 1 < data.Length; i += 2 + data[i + 1])
                if (data[i] == 0x87 && data[i + 1] == 4 && i + 5 < data.Length)
                    addresses.Add(new IPAddress(data.Skip(i + 2).Take(4).ToArray()));
            return addresses;
        }
    }

    /// <summary>A <see cref="BridgeIdentity"/> in use: Windows wants the key in a container, which is removed at the end (research R-2).</summary>
    internal sealed class BridgeCertificate : IDisposable
    {
        private readonly KeyContainer _container;

        /// <exception cref="CryptographicException">Windows does not take the key.</exception>
        public BridgeCertificate(BridgeIdentity identity)
        {
            _container = new KeyContainer(ServerReceiver.KeyPrefix, identity.Key);
            try
            {
                Certificate = new X509Certificate2(identity.Certificate) { PrivateKey = _container.Key };
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public X509Certificate2 Certificate { get; }

        internal string ContainerName => _container.Name;

        public void Dispose()
        {
            Certificate?.Dispose();
            _container.Dispose();
        }
    }
}
