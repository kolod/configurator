using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Xunit;
using static Configurator.Core.Tests.Bridging.LocalBridge;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>What happens at the outer port until an MCP server is let in (FR-005, FR-013, FR-017).</summary>
    public class BridgeProtectionTests
    {
        private static BridgeFailureKind? Refusal(LocalBridge bridge) => bridge.Host.Status.Refusal?.Failure.Kind;

        private static TcpClient Call(int port)
        {
            var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true, ReceiveTimeout = 20000 };
            client.Connect(IPAddress.Loopback, port);
            return client;
        }

        /// <summary>Everything that comes until the end of the connection.</summary>
        private static byte[] ReadAll(Stream stream)
        {
            var result = new MemoryStream();
            try
            {
                stream.CopyTo(result);
            }
            catch (IOException e) when ((e.InnerException as SocketException)?.SocketErrorCode != SocketError.TimedOut)
            {
            }

            return result.ToArray();
        }

        [Fact]
        public void BothTellWhoTheyAre()
        {
            using (var bridge = new LocalBridge())
            {
                Assert.Equal(BridgeState.Waiting, bridge.Host.Status.State);
                var server = bridge.Serve();
                Assert.Equal(("Office", "4.5.6"), (server.BridgeName, server.BridgeVersion));
            }
        }

        /// <summary>What the bridge shows cannot disguise anything.</summary>
        [Fact]
        public void TheNameIsMadeHarmless()
        {
            using (var bridge = new LocalBridge())
            using (new SimulatedServer(bridge.Host.OuterPort, bridge.Settings.Key, name: "Hall\u202E 3\r\n" + new string('x', 200)))
            {
                Wait(() => bridge.Host.Status.State == BridgeState.Connected);
                var status = bridge.Host.Status;
                Assert.Equal(("Hall  3  " + new string('x', 91), "1.2.3", "127.0.0.1"), (status.ServerName, status.ServerVersion, status.ServerAddress));
                Assert.InRange(DateTimeOffset.Now - status.Since.Value, TimeSpan.Zero, TimeSpan.FromSeconds(20));
            }
        }

        [Fact]
        public void AWrongKeyIsToldOnBothSidesAndTheWaitingGoesOn()
        {
            var times = CreateTimes();
            times.WrongSecret = TimeSpan.FromMilliseconds(400);
            using (var bridge = new LocalBridge(times))
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Assert.Equal("key", Assert.Throws<RefusedException>(() => new SimulatedServer(bridge.Host.OuterPort, RouterKey.Create())).Message);
                Assert.True(watch.Elapsed >= times.WrongSecret);
                Wait(() => Refusal(bridge) == BridgeFailureKind.WrongKey);
                Assert.Equal("127.0.0.1", bridge.Host.Status.Refusal.Address);
                bridge.Serve();
                Assert.Null(bridge.Host.Status.Refusal);
            }
        }

        [Fact]
        public void AnotherVersionIsToldOnBothSides()
        {
            using (var bridge = new LocalBridge())
            {
                Assert.Equal("version 1", Assert.Throws<RefusedException>(() => new SimulatedServer(bridge.Host.OuterPort, bridge.Settings.Key, version: 2)).Message);
                Wait(() => Refusal(bridge) == BridgeFailureKind.WrongVersion);
                bridge.Serve();
            }
        }

        /// <summary>Somebody in between speaks TLS with both sides and passes on what they say, with a certificate of their own.</summary>
        [Fact]
        public async Task SomebodyInBetweenIsNoticed()
        {
            var heard = new List<byte>();
            using (var bridge = new LocalBridge())
            using (var other = new RouterCertificate("ConfiguratorRouter-", "somebody"))
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                var passing = Run(() =>
                {
                    using (var inside = listener.AcceptTcpClient())
                    using (var outside = Call(bridge.Host.OuterPort))
                    {
                        var toServer = new SslStream(inside.GetStream());
                        toServer.AuthenticateAsServer(other.Certificate, false, SslProtocols.Tls12, false);
                        var toBridge = new SslStream(outside.GetStream(), false, (sender, certificate, chain, errors) => true);
                        toBridge.AuthenticateAsClient("x", null, SslProtocols.Tls12, false);
                        Task.WaitAll(Pass(toServer, toBridge, outside), Pass(toBridge, toServer, inside));
                    }
                });
                await Assert.ThrowsAsync<RefusedException>(() => Run(() => new SimulatedServer(((IPEndPoint)listener.LocalEndpoint).Port, bridge.Settings.Key)));
                Wait(() => Refusal(bridge) == BridgeFailureKind.WrongKey);
                await passing;
                listener.Stop();
                var text = Encoding.ASCII.GetString(heard.ToArray());
                Assert.Contains("n=configurator-mcp", text);
                Assert.DoesNotContain("v=", text);
                Assert.DoesNotContain(bridge.Settings.Key.Password, text);
                Assert.DoesNotContain("Office", text);
            }

            Task Pass(Stream from, Stream to, TcpClient end) => Run(() =>
            {
                var buffer = new byte[4096];
                try
                {
                    for (var count = from.Read(buffer, 0, buffer.Length); count > 0; count = from.Read(buffer, 0, buffer.Length))
                    {
                        lock (heard)
                            heard.AddRange(buffer.Take(count));
                        to.Write(buffer, 0, count);
                    }
                }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is InvalidOperationException)
                {
                }

                end.Close();
            });
        }

        /// <summary>A router and an MCP server with the same key are still not the same.</summary>
        [Fact]
        public void TheProofOfARouterIsNoProofHere()
        {
            using (var bridge = new LocalBridge())
            using (var client = Call(bridge.Host.OuterPort))
            using (var stream = new SslStream(client.GetStream(), false, (sender, certificate, chain, errors) => true))
            {
                stream.AuthenticateAsClient("x", null, SslProtocols.Tls12, false);
                Send(0x01, Encoding.ASCII.GetBytes(BridgeMessage.User).Concat(new byte[] { 1 }).ToArray());
                Assert.Equal(BridgeMessage.Welcome, BridgeMessage.Read(stream, BridgeMessage.MaxLength).Kind);
                Send(0x03, SimulatedServer.ToText(new ScramClient(bridge.Settings.Key, RouterCertificate.GetBinding(stream.RemoteCertificate)).Start()));
                Assert.Empty(ReadAll(stream));
                Wait(() => Refusal(bridge) == BridgeFailureKind.NotAServer);

                void Send(byte kind, byte[] data)
                {
                    var bytes = SimulatedServer.ToMessage(kind, 0, data);
                    stream.Write(bytes, 0, bytes.Length);
                }
            }

            using (var bridge = new LocalBridge())
            using (var client = Call(bridge.Host.OuterPort))
            {
                Assert.ThrowsAny<Exception>(() => ProtectedStream.Open(client.GetStream(), bridge.Settings.Key, Routing.TestRouter.CreateTimes()));
                bridge.Serve();
            }
        }

        /// <summary>Whoever does not speak TLS learns nothing, and the order of the steps cannot be changed.</summary>
        [Fact]
        public void NothingButTlsIsShownBeforeTheProof()
        {
            using (var bridge = new LocalBridge())
            {
                foreach (var bytes in new[] { SimulatedServer.ToMessage(1, 0, new byte[17]), RouterMessage.Identify().ToBytes(), Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\n\r\n") })
                    using (var client = Call(bridge.Host.OuterPort))
                    {
                        var stream = client.GetStream();
                        stream.Write(bytes, 0, bytes.Length);
                        // Otherwise the bridge waits for the rest until the time is over.
                        client.Client.Shutdown(SocketShutdown.Send);
                        var answer = ReadAll(stream);
                        // At most an alert of TLS.
                        Assert.True(answer.Length == 0 || answer.Length == 7 && answer[0] == 21, BitConverter.ToString(answer));
                    }

                foreach (var kind in new byte[] { 0x02, 0x03, 0x04, 0x10, 0x13, 0x20, 0x90 })
                    using (var client = Call(bridge.Host.OuterPort))
                    using (var stream = new SslStream(client.GetStream(), false, (sender, certificate, chain, errors) => true))
                    {
                        stream.AuthenticateAsClient("x", null, SslProtocols.Tls12, false);
                        var bytes = SimulatedServer.ToMessage(kind, 0, new byte[10]);
                        stream.Write(bytes, 0, bytes.Length);
                        Assert.Empty(ReadAll(stream));
                    }

                bridge.Serve();
            }
        }

        [Fact]
        public void OlderVersionsOfTlsAreRefused()
        {
            using (var bridge = new LocalBridge())
            {
                foreach (var protocol in new[] { SslProtocols.Tls, SslProtocols.Tls11 })
                    using (var client = Call(bridge.Host.OuterPort))
                    using (var stream = new SslStream(client.GetStream(), false, (sender, certificate, chain, errors) => true))
                        Assert.ThrowsAny<Exception>(() => stream.AuthenticateAsClient("x", null, protocol, false));
                bridge.Serve();
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheTimeUntilTheProofIsLimited(bool hasTls)
        {
            Assert.Equal(10, BridgeTimes.Default.Protection.TotalSeconds);
            var times = CreateTimes();
            times.Protection = TimeSpan.FromMilliseconds(700);
            using (var bridge = new LocalBridge(times))
            using (var client = Call(bridge.Host.OuterPort))
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Stream stream = client.GetStream();
                if (hasTls)
                {
                    var protection = new SslStream(stream, false, (sender, certificate, chain, errors) => true);
                    protection.AuthenticateAsClient("x", null, SslProtocols.Tls12, false);
                    stream = protection;
                }

                Assert.Empty(ReadAll(stream));
                Assert.InRange(watch.Elapsed.TotalSeconds, 0.6, 15);
            }
        }

        /// <summary>Nobody can make the bridge wait for something long, or keep it, before the key is proved.</summary>
        [Fact]
        public void ALongMessageBeforeTheProofEndsTheConnectionAtOnce()
        {
            using (var bridge = new LocalBridge())
            using (var client = Call(bridge.Host.OuterPort))
            using (var stream = new SslStream(client.GetStream(), false, (sender, certificate, chain, errors) => true))
            {
                stream.AuthenticateAsClient("x", null, SslProtocols.Tls12, false);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                // 2,049
                stream.Write(new byte[] { 0, 0, 8, 1 }, 0, 4);
                Assert.Empty(ReadAll(stream));
                Assert.True(watch.Elapsed.TotalSeconds < bridge.Times.Protection.TotalSeconds / 2);
            }
        }

        [Fact]
        public void TwoBridgesInOneProgramDoNotDisturbEachOtherAndLeaveNoKey()
        {
            string[] names;
            using (var first = new LocalBridge())
            {
                using (var second = new LocalBridge())
                {
                    names = KeyContainer.GetContainers(ServerReceiver.KeyPrefix).ToArray();
                    Assert.True(names.Length >= 4);
                    first.Serve();
                    second.Serve();
                    Assert.Throws<RefusedException>(() => new SimulatedServer(second.Host.OuterPort, first.Settings.Key));
                }

                Assert.Equal(200, first.Connect().Ask("POST", "{}").Status);
            }

            // Other tests at the same time have theirs; those of these two are gone.
            Wait(() => KeyContainer.GetContainers(ServerReceiver.KeyPrefix).Intersect(names).Count() <= names.Length - 4);
        }

        /// <summary>As after a bridge that was ended by force: no process has its number. The keys of routers are not touched.</summary>
        [Fact]
        public void TheKeyOfAnEndedBridgeIsRemoved()
        {
            var name = "2147483645-" + Guid.NewGuid().ToString("N");
            foreach (var prefix in new[] { "ConfiguratorBridge-", "ConfiguratorTest-" })
                using (var key = new RSACryptoServiceProvider(1024, new CspParameters(24, null, prefix + name) { Flags = CspProviderFlags.NoPrompt }))
                    Assert.True(key.PersistKeyInCsp);
            using (new LocalBridge())
            {
                Assert.DoesNotContain("ConfiguratorBridge-" + name, KeyContainer.GetContainers("ConfiguratorBridge-"));
                Assert.Contains("ConfiguratorTest-" + name, KeyContainer.GetContainers("ConfiguratorTest-"));
            }

            KeyContainer.RemoveLeftovers("ConfiguratorTest-");
            Assert.DoesNotContain("ConfiguratorTest-" + name, KeyContainer.GetContainers("ConfiguratorTest-"));
        }
    }
}
