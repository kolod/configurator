using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Configurator.Core.Routing
{
    /// <summary>The certificate of a program for one start, on whose connections both sides prove a key.</summary>
    internal sealed class RouterCertificate : IDisposable
    {
        private const string Prefix = "ConfiguratorRouter-";

        private readonly KeyContainer _container;

        /// <exception cref="CryptographicException">Windows cannot make the key.</exception>
        public RouterCertificate() : this(Prefix, "configurator router")
        {
        }

        /// <param name="prefix">Of the names of the key containers.</param>
        /// <param name="name">In the certificate, where everybody can read it.</param>
        /// <exception cref="CryptographicException">Windows cannot make the key.</exception>
        internal RouterCertificate(string prefix, string name)
        {
            _container = new KeyContainer(prefix);
            try
            {
                // Nobody checks the times or the name; the proof of the key is bound to the certificate itself.
                Certificate = new CertificateRequest("CN=" + name, _container.Key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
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

        internal string ContainerName => _container.Name;

        public static byte[] GetBinding(X509Certificate certificate) => Scram.Hash(certificate.GetRawCertData());

        public void Dispose()
        {
            Certificate?.Dispose();
            _container.Dispose();
        }

        internal static IReadOnlyList<string> GetContainers() => KeyContainer.GetContainers(Prefix);
    }
}
