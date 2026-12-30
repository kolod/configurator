using System;
using System.Linq;
using Configurator.Core.Routing;
using Xunit;

namespace Configurator.Core.Tests.Routing
{
    public class ScramTests
    {
        private static readonly byte[] Binding = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        private static readonly RouterKey Key = RouterKey.Create();

        /// <summary>The example of RFC 7677, section 3.</summary>
        [Fact]
        public void ExampleOfTheStandard()
        {
            var client = new ScramClient("user", "pencil", "n,,", new byte[0], "rOprNGfwEbeRWgbNEkqO");
            Assert.Equal("n,,n=user,r=rOprNGfwEbeRWgbNEkqO", client.Start());
            var secret = new ScramSecret("pencil", Convert.FromBase64String("W22ZaJ0SNY7soEsUEjb6gQ=="), 4096);
            var server = new ScramServer("user", secret, "n,,", new byte[0], "%hvYDpWUa2RaTCAfuxFIlj)hNlF$k0");
            const string serverFirst = "r=rOprNGfwEbeRWgbNEkqO%hvYDpWUa2RaTCAfuxFIlj)hNlF$k0,s=W22ZaJ0SNY7soEsUEjb6gQ==,i=4096";
            Assert.Equal(serverFirst, server.Answer(client.Start()));
            const string clientFinal = "c=biws,r=rOprNGfwEbeRWgbNEkqO%hvYDpWUa2RaTCAfuxFIlj)hNlF$k0,p=dHzbZapWIk4jUhN+Ute9ytag9zjfMHgsqmmiz7AndVQ=";
            Assert.Equal(clientFinal, client.Prove(serverFirst));
            Assert.Equal("v=6rriTRBi23WpRR/wtup+mMhUZUn/dB5nLTJRsjl95G4=", server.Check(clientFinal));
            Assert.True(client.IsRight("v=6rriTRBi23WpRR/wtup+mMhUZUn/dB5nLTJRsjl95G4="));
        }

        private static (ScramClient Client, ScramServer Server) Create(RouterKey clientKey = null, byte[] clientBinding = null) =>
            (new ScramClient(clientKey ?? Key, clientBinding ?? Binding), new ScramServer(new ScramSecret(Key), Binding));

        [Fact]
        public void BothSidesProveTheKey()
        {
            var (client, server) = Create();
            Assert.StartsWith("p=tls-server-end-point,,n=configurator,r=", client.Start());
            var last = server.Check(client.Prove(server.Answer(client.Start())));
            Assert.True(client.IsRight(last));
            Assert.False(client.IsRight(last.Replace(last[5], last[5] == 'A' ? 'B' : 'A')));
            Assert.False(client.IsRight(""));
            Assert.False(client.IsRight("e=other-error"));
        }

        [Fact]
        public void EveryProofIsAnother()
        {
            var (first, second) = (Create(), Create());
            Assert.NotEqual(first.Client.Start(), second.Client.Start());
            var proof = first.Client.Prove(first.Server.Answer(first.Client.Start()));
            // A recorded proof is of no use for another connection.
            second.Server.Answer(first.Client.Start());
            Assert.Null(second.Server.Check(proof));
        }

        [Fact]
        public void AnotherKeyIsRefused()
        {
            var (client, server) = Create(RouterKey.Create());
            Assert.Null(server.Check(client.Prove(server.Answer(client.Start()))));
        }

        /// <summary>Somebody in between has another certificate.</summary>
        [Fact]
        public void AnotherCertificateIsRefused()
        {
            var (client, server) = Create(clientBinding: Binding.Reverse().ToArray());
            Assert.Null(server.Check(client.Prove(server.Answer(client.Start()))));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(4095)]
        [InlineData(100001)]
        [InlineData(int.MaxValue)]
        public void AnUnusualNumberOfIterationsIsRefused(int iterations)
        {
            var (client, server) = Create();
            Assert.Throws<FormatException>(() => client.Prove(server.Answer(client.Start()).Replace("i=4096", "i=" + iterations)));
        }

        [Theory]
        [InlineData("")]
        [InlineData("r=other,s=AAAA,i=4096")]
        [InlineData("r={0},s=AAAA,i=4096")] // the router has added nothing
        [InlineData("r={0}x,s=?,i=4096")]
        [InlineData("r={0}x,s=,i=4096")]
        [InlineData("r={0}x,s=AAAA,i=-1")]
        [InlineData("r={0}x,s=AAAA")]
        [InlineData("m=ext,r={0}x,s=AAAA,i=4096")]
        public void DamagedMessagesOfTheRouterAreRefused(string message)
        {
            var client = Create().Client;
            var nonce = client.Start().Substring(client.Start().IndexOf("r=", StringComparison.Ordinal) + 2);
            Assert.Throws<FormatException>(() => client.Prove(string.Format(message, nonce)));
        }

        [Theory]
        [InlineData("")]
        [InlineData("n,,n=configurator,r=abcdefghijklmnopqrst")] // without the certificate
        [InlineData("y,,n=configurator,r=abcdefghijklmnopqrst")]
        [InlineData("p=tls-unique,,n=configurator,r=abcdefghijklmnopqrst")]
        [InlineData("p=tls-server-end-point,,n=other,r=abcdefghijklmnopqrst")]
        [InlineData("p=tls-server-end-point,,n=configurator,r=short")]
        [InlineData("p=tls-server-end-point,,n=configurator,r=")]
        [InlineData("p=tls-server-end-point,,n=configurator")]
        public void OtherFirstMessagesAreRefused(string message) => Assert.Throws<FormatException>(() => Create().Server.Answer(message));

        [Fact]
        public void DamagedProofsAreRefused()
        {
            var (client, server) = Create();
            var proof = client.Prove(server.Answer(client.Start()));
            foreach (var other in new[] { "", "c=,r=,p=", proof.Substring(1), proof.Substring(0, proof.Length - 4), proof + "x", proof.Replace(",p=", ",x=y,p=") })
                Assert.Null(server.Check(other));
            Assert.NotNull(server.Check(proof));
        }

        [Fact]
        public void TheKeyIsInNoMessage()
        {
            var (client, server) = Create();
            var first = server.Answer(client.Start());
            var proof = client.Prove(first);
            Assert.DoesNotContain(Key.Password, client.Start() + first + proof + server.Check(proof));
        }
    }
}
