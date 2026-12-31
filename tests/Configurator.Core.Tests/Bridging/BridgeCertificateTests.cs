using System;
using System.Linq;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Xunit;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>The identity and the token (FR-016, FR-028; research R-1, R-2).</summary>
    public class BridgeCertificateTests
    {
        private static readonly IPAddress Other = IPAddress.Parse("192.168.1.35");

        [Fact]
        public void IsOnlyForTheWantedAddressesAndNoAuthority()
        {
            var identity = BridgeIdentity.Create(IPAddress.Loopback, Other, IPAddress.Loopback);
            Assert.Equal(new[] { IPAddress.Loopback, Other }, identity.Addresses);
            using (var certificate = new X509Certificate2(identity.Certificate))
            {
                Assert.False(certificate.HasPrivateKey);
                Assert.Equal(new[] { "2.5.29.17", "2.5.29.19" }, certificate.Extensions.Cast<X509Extension>().Select(e => e.Oid.Value).OrderBy(o => o));
                Assert.Equal(new byte[] { 0x30, 12, 0x87, 4, 127, 0, 0, 1, 0x87, 4, 192, 168, 1, 35 }, certificate.Extensions["2.5.29.17"].RawData);
                // With key usage Claude Code refuses it.
                Assert.Empty(certificate.Extensions.OfType<X509KeyUsageExtension>());
                Assert.False(certificate.Extensions.OfType<X509BasicConstraintsExtension>().Single().CertificateAuthority);
                Assert.Equal((2048, "sha256RSA"), (certificate.PublicKey.Key.KeySize, certificate.SignatureAlgorithm.FriendlyName));
                Assert.True(certificate.NotBefore < DateTime.Now && certificate.NotAfter > DateTime.Now.AddYears(19));
                Assert.Equal(certificate.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256), identity.Fingerprint.Replace(":", ""));
            }

            Assert.Equal(identity.Certificate, SimulatedAgent.FromPem(identity.Pem));
            Assert.DoesNotContain("PRIVATE", identity.Pem);
        }

        [Fact]
        public void IsTheSameAfterReadingItAgain()
        {
            var identity = BridgeIdentity.Create(IPAddress.Loopback);
            var again = BridgeIdentity.TryParse(identity.ToBytes());
            Assert.Equal((identity.Pem, identity.Fingerprint), (again.Pem, again.Fingerprint));
            Assert.Equal(identity.Key, again.Key);
            Assert.Equal(identity.Addresses, again.Addresses);
            Assert.NotEqual(identity.Fingerprint, BridgeIdentity.Create(IPAddress.Loopback).Fingerprint);

            string name;
            using (var certificate = new BridgeCertificate(again))
            {
                name = certificate.ContainerName;
                Assert.True(certificate.Certificate.HasPrivateKey);
                Assert.Contains(name, KeyContainer.GetContainers(ServerReceiver.KeyPrefix));
            }

            Assert.DoesNotContain(name, KeyContainer.GetContainers(ServerReceiver.KeyPrefix));
        }

        [Fact]
        public void DamagedOnesAreNotUsed()
        {
            var bytes = BridgeIdentity.Create(IPAddress.Loopback).ToBytes();
            foreach (var wrong in new[] { null, new byte[0], new byte[4], new byte[2000], bytes.Take(500).ToArray(), BitConverter.GetBytes(-1).Concat(bytes.Skip(4)).ToArray(),
                BitConverter.GetBytes(int.MaxValue).Concat(bytes.Skip(4)).ToArray() })
                Assert.Null(BridgeIdentity.TryParse(wrong));
        }

        [Fact]
        public void TheTokenCannotBeGuessedAndHasOneForm()
        {
            var tokens = Enumerable.Range(0, 200).Select(i => AgentToken.Create()).ToList();
            Assert.Equal(200, tokens.Select(t => t.Text).Distinct().Count());
            Assert.All(tokens, t => Assert.Matches("^[A-Za-z0-9_-]{43}$", t.Text));
            foreach (var token in tokens)
            {
                Assert.True(AgentToken.TryParse(token.Text, out var again));
                Assert.Equal(token.Text, again.Text);
                Assert.True(token.Matches(token.Text));
                Assert.False(token.Matches(tokens[0].Text) && token != tokens[0]);
            }

            var text = tokens[0].Text;
            for (var i = 0; i < text.Length; i++)
                // A sign that is possible at every place, also at the last one.
                Assert.Equal(text[i] == 'A', tokens[0].Matches(text.Substring(0, i) + "A" + text.Substring(i + 1)));
            // The two last bits of the last character mean nothing.
            const string signs = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
            var alike = text.Substring(0, 42) + signs[signs.IndexOf(text[42]) + 1];
            foreach (var wrong in new[] { null, "", text + "=", text.Substring(1), " " + text.Substring(1), alike, new string('!', 43) })
            {
                Assert.False(AgentToken.TryParse(wrong, out _));
                Assert.False(tokens[0].Matches(wrong));
            }

            Assert.DoesNotContain(text, tokens[0].ToString());
        }
    }
}
