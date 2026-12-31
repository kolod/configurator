using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Routing;
using Xunit;
using static Configurator.Core.Tests.Bridging.LocalBridge;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>What the bridge answers itself at the agent port (first table of contracts/agent-port.md; FR-014, FR-018, FR-019, FR-021).</summary>
    public class AgentPortTests
    {
        private const string WrongToken = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

        /// <summary>One line for each cause; each request has also all mistakes of the lines below, which shows the order.</summary>
        public static IEnumerable<object[]> Refusals => new[]
        {
            new object[] { 400, "PUT /x HTTP/1.1\r\nHost: evil:1\r\nOrigin: http://evil\r\nTransfer-Encoding: x\r\nContent-Length: 9999999\r\n\r\n" },
            new object[] { 431, "PUT /x HTTP/1.1\r\nHost: evil:1\r\nOrigin: http://evil\r\nContent-Length: 9999999\r\nA: " + new string('a', 33000) + "\r\n\r\n" },
            new object[] { 421, "PUT /x HTTP/1.1\r\nHost: evil:1\r\nOrigin: http://evil\r\nContent-Length: 9999999\r\n\r\n" },
            new object[] { 403, "PUT /x HTTP/1.1\r\nHost: {host}\r\nOrigin: http://evil\r\nContent-Length: 9999999\r\n\r\n" },
            new object[] { 403, "PUT /x HTTP/1.1\r\nHost: {host}\r\nOrigin: null\r\nContent-Length: 9999999\r\n\r\n" },
            new object[] { 404, "PUT /x HTTP/1.1\r\nHost: {host}\r\nContent-Length: 9999999\r\n\r\n" },
            new object[] { 404, "PUT /mcp/ HTTP/1.1\r\nHost: {host}\r\nContent-Length: 9999999\r\n\r\n" },
            new object[] { 404, "GET /.well-known/oauth-protected-resource HTTP/1.1\r\nHost: {host}\r\n\r\n" },
            new object[] { 401, "PUT /mcp HTTP/1.1\r\nHost: {host}\r\nContent-Length: 9999999\r\n\r\n" },
            new object[] { 401, "PUT /mcp HTTP/1.1\r\nHost: {host}\r\nAuthorization: Bearer " + WrongToken + "\r\nContent-Length: 9999999\r\n\r\n" },
            new object[] { 401, "PUT /mcp HTTP/1.1\r\nHost: {host}\r\nAuthorization: Basic {token}\r\nContent-Length: 9999999\r\n\r\n" },
            new object[] { 405, "PUT /mcp HTTP/1.1\r\nHost: {host}\r\nAuthorization: Bearer {token}\r\nContent-Length: 9999999\r\n\r\n" },
            new object[] { 405, "OPTIONS /mcp HTTP/1.1\r\nHost: {host}\r\nAuthorization: Bearer {token}\r\n\r\n" },
            new object[] { 413, "POST /mcp HTTP/1.1\r\nHost: {host}\r\nAuthorization: Bearer {token}\r\nContent-Length: 9999999\r\n\r\n" },
            new object[] { 413, "POST /mcp HTTP/1.1\r\nHost: {host}\r\nAuthorization: Bearer {token}\r\nExpect: 100-continue\r\nContent-Length: 9999999\r\n\r\n" }
        };

        [Fact]
        public void EveryRefusalComesInItsOrderAndNothingIsPassedOn()
        {
            using (var bridge = new LocalBridge())
            {
                var server = bridge.Serve();
                foreach (var refusal in Refusals)
                    using (var agent = new SimulatedAgent(bridge.Address, "", bridge.Settings.Identity.Certificate))
                    {
                        var (status, request) = ((int)refusal[0], (string)refusal[1]);
                        agent.SendRaw(request.Replace("{host}", "127.0.0.1:" + bridge.Host.AgentPort).Replace("{token}", bridge.Settings.Token.Text));
                        var answer = agent.Receive();
                        Assert.Equal((status, "close"), (answer.Status, answer["Connection"]));
                        // Whoever has not shown the token gets no explanation.
                        if (status == 405 || status == 413)
                            Assert.NotEmpty(answer.Error);
                        else
                            Assert.Empty(answer.Body);
                        Assert.Equal(status == 401 ? "Bearer" : null, answer["WWW-Authenticate"]);
                        Assert.Equal(status == 405 ? "GET, POST, DELETE" : null, answer["Allow"]);
                        Assert.True(agent.HasEnded());
                    }

                Assert.Empty(server.Calls);
                Assert.Equal((0L, 0L), (bridge.Host.Status.Requests, bridge.Host.Status.Failures));
                Assert.Equal(200, bridge.Connect().Ask("POST", "{}").Status);
            }
        }

        /// <summary>A long body that nobody wants must not destroy the answer that is under way.</summary>
        [Fact]
        public void TheAnswerArrivesAlthoughTheBodyIsStillSent()
        {
            using (var bridge = new LocalBridge())
            using (var agent = bridge.Connect(WrongToken))
            {
                agent.Send("POST", new string('x', 60000));
                Assert.Equal(401, agent.Receive().Status);
            }
        }

        [Fact]
        public void AWrongTokenIsAnsweredLate()
        {
            Assert.Equal(1, BridgeTimes.Default.WrongSecret.TotalSeconds);
            var times = CreateTimes();
            times.WrongSecret = TimeSpan.FromMilliseconds(500);
            using (var bridge = new LocalBridge(times))
            using (var agent = bridge.Connect(WrongToken))
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Assert.Equal(401, agent.Ask("POST", "{}").Status);
                Assert.True(watch.Elapsed >= times.WrongSecret);
            }
        }

        [Fact]
        public void OnlyPermittedFieldsArePassedOnAndNeverTheToken()
        {
            using (var bridge = new LocalBridge())
            {
                var server = bridge.Serve();
                Assert.Equal(200, bridge.Connect().Ask("POST", "{}", "mcp-session-id: S1\r\nMCP-Protocol-Version: 2025-11-25\r\nMcp-Method: x\r\nLast-Event-ID: 4\r\nUser-Agent: a\r\nCookie: b\r\nX-Other: c\r\n").Status);
                var call = Assert.Single(server.Calls);
                Assert.Equal(new[] { "Accept", "mcp-session-id", "MCP-Protocol-Version", "Mcp-Method", "Last-Event-ID", "Content-Type" }, call.Fields.Select(f => f.Key));
                Assert.Equal(("S1", "2025-11-25", "application/json"), (call["Mcp-Session-Id"], call["Mcp-Protocol-Version"], call["Content-Type"]));
            }
        }

        /// <summary>A head of 32 KB is possible, but its permitted fields have to fit into one message of the other side.</summary>
        [Fact]
        public void FieldsThatDoNotFitIntoACallAreRefused()
        {
            using (var bridge = new LocalBridge())
            {
                var server = bridge.Serve();
                var agent = bridge.Connect();
                var answer = agent.Ask("POST", "{}", "Mcp-Long: " + new string('x', 17000) + "\r\n");
                Assert.Equal(431, answer.Status);
                Assert.NotEmpty(answer.Error);
                Assert.Empty(server.Calls);
                Assert.Equal(200, agent.Ask("POST", "{}", "X-Long: " + new string('x', 17000) + "\r\n").Status);
            }
        }

        [Fact]
        public void TheBodyIsAskedForIfTheAgentWaits()
        {
            using (var bridge = new LocalBridge())
            {
                var server = bridge.Serve();
                var agent = bridge.Connect();
                agent.SendRaw(agent.Head("POST", "Expect: 100-continue\r\nContent-Length: 2\r\n") + "\r\n");
                Assert.Equal(100, agent.ReceiveHead().Status);
                agent.SendRaw("{}");
                Assert.Equal(200, agent.Receive().Status);
                Assert.Equal("{}", server.Calls.Single().Text);
            }
        }

        [Fact]
        public void OnlyTls12IsSpoken()
        {
            using (var bridge = new LocalBridge())
            {
                foreach (var protocol in new[] { SslProtocols.Tls, SslProtocols.Tls11 })
                    Assert.ThrowsAny<Exception>(() => new SimulatedAgent(bridge.Address, "", bridge.Settings.Identity.Certificate, protocols: protocol));
                // There is no way without protection either.
                using (var client = new TcpClient(AddressFamily.InterNetwork) { ReceiveTimeout = 20000 })
                {
                    client.Connect(IPAddress.Loopback, bridge.Host.AgentPort);
                    var bytes = Encoding.ASCII.GetBytes($"GET /mcp HTTP/1.1\r\nHost: 127.0.0.1\r\nAuthorization: Bearer {bridge.Settings.Token.Text}\r\n\r\n");
                    var stream = client.GetStream();
                    stream.Write(bytes, 0, bytes.Length);
                    client.Client.Shutdown(SocketShutdown.Send);
                    var answer = new byte[100];
                    int count;
                    try
                    {
                        count = stream.Read(answer, 0, answer.Length);
                    }
                    catch (IOException)
                    {
                        count = 0;
                    }

                    Assert.True(count == 0 || count == 7 && answer[0] == 21);
                }
            }
        }

        [Fact]
        public void OnlyAddressesOfThisComputerOrALocalNetworkArePossible()
        {
            foreach (var address in new[] { "127.0.0.1", "10.0.0.1", "10.255.1.2", "172.16.0.1", "172.31.255.1", "192.168.1.35", "169.254.7.7" })
                Assert.True(BridgeSettings.TryParseAddress(address, out _), address);
            foreach (var address in new[] { null, "", "0.0.0.0", "127.0.0.2", "8.8.8.8", "172.15.0.1", "172.32.0.1", "192.169.1.1", "169.253.1.1", "100.64.0.1", "255.255.255.255", "224.0.0.1",
                "::1", "::", "fe80::1", "::ffff:10.0.0.1", "10.1", "010.0.0.1", "localhost", "192.168.1.35 " })
                Assert.False(BridgeSettings.TryParseAddress(address, out _), address);
            var settings = CreateSettings();
            settings.AgentAddress = IPAddress.Any;
            Assert.Throws<ArgumentException>(() => new BridgeHost(settings));
            Assert.Equal(IPAddress.Loopback, AgentAccess.GetPossible()[0]);
            Assert.All(AgentAccess.GetPossible(), a => Assert.True(AgentAccess.IsAllowed(a)));
        }

        [Fact]
        public void ThePortIsOpenOnlyAtTheChosenAddress()
        {
            using (var bridge = new LocalBridge())
                Assert.Equal(new[] { IPAddress.Loopback }, IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(l => l.Port == bridge.Host.AgentPort).Select(l => l.Address));
        }

        /// <summary>FR-002: both ports or none, with the reason.</summary>
        [Fact]
        public void BothPortsAreOpenedOrNone()
        {
            var settings = CreateSettings();
            (settings.OuterPort, settings.AgentPort) = (TestRouter.GetFreePort(), TestRouter.GetFreePort());
            foreach (var isAgentPort in new[] { false, true })
            {
                var host = new BridgeHost(settings, new BridgeAccess { IsLocal = true, Times = CreateTimes() });
                Assert.Equal(BridgeState.Stopped, host.Status.State);
                Assert.True(AreFree());
                using (new RouteWaiter(isAgentPort ? settings.AgentPort : settings.OuterPort, true, c => c.Close()))
                {
                    var failure = host.Start();
                    Assert.Equal(isAgentPort ? BridgeFailureKind.AgentPortInUse : BridgeFailureKind.OuterPortInUse, failure.Kind);
                    Assert.Equal((BridgeState.Stopped, failure), (host.Status.State, host.Status.Failure));
                }

                Assert.True(AreFree());
                Assert.Null(host.Start());
                Assert.Equal((BridgeState.Waiting, null), (host.Status.State, host.Status.Failure));
                Assert.False(AreFree());
                host.Stop();
                Assert.True(AreFree());
            }

            // The computer had this address when it was chosen.
            settings.AgentAddress = IPAddress.Parse("10.254.253.252");
            using (var host = new BridgeHost(settings, new BridgeAccess { IsLocal = true }))
                Assert.Equal(BridgeFailureKind.AddressMissing, host.Start().Kind);
            Assert.True(AreFree());

            bool AreFree() => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().All(l => l.Port != settings.OuterPort && l.Port != settings.AgentPort);
        }

        /// <summary>Somebody on this computer without the token cannot keep an agent out.</summary>
        /// <summary>The numbers of contracts/agent-port.md.</summary>
        [Fact]
        public void EachKindOfConnectionHasItsPlaces()
        {
            using (var bridge = new LocalBridge())
            {
                var agents = new List<SimulatedAgent>();
                for (var i = 0; i < 48; i++)
                {
                    agents.Add(bridge.Connect());
                    // At once: until then it has only one of the few places for strangers.
                    Assert.Contains("No MCP server", agents[i].Ask("POST", "{}").Text);
                }

                var tooMany = bridge.Connect().Ask("POST", "{}");
                Assert.Equal(503, tooMany.Status);
                Assert.Contains("Too many connections", tooMany.Text);

                var strangers = Enumerable.Range(0, 40).Select(i => new TcpClient("127.0.0.1", bridge.Host.AgentPort)).ToList();
                try
                {
                    Wait(() => strangers.Count(s => !s.Client.Poll(0, SelectMode.SelectRead)) == 16);
                }
                finally
                {
                    strangers.ForEach(s => s.Dispose());
                }

                Assert.All(agents, a => Assert.Contains("No MCP server", a.Ask("POST", "{}").Text));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ConnectionsWithoutATokenAreLimited(bool hasTls)
        {
            using (var bridge = new LocalBridge())
            {
                bridge.Serve();
                var known = bridge.Connect();
                Assert.Equal(200, known.Ask("POST", "{}").Status);
                var strangers = new List<IDisposable>();
                try
                {
                    for (var i = 0; i < 80; i++)
                        strangers.Add(hasTls ? (IDisposable)new SimulatedAgent(bridge.Address, "", bridge.Settings.Identity.Certificate) : new TcpClient("127.0.0.1", bridge.Host.AgentPort));
                    // While new ones come all the time; the agent tries again if its place was taken.
                    using (var timer = new Timer(state =>
                    {
                        lock (strangers)
                            strangers.Add(new TcpClient("127.0.0.1", bridge.Host.AgentPort));
                    }, null, 0, 20))
                    {
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        while (!TryAsk(bridge))
                            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10));
                    }

                    // Whoever has shown the token keeps the connection.
                    Assert.Equal(200, known.Ask("POST", "{}").Status);
                }
                finally
                {
                    lock (strangers)
                        strangers.ForEach(s => s.Dispose());
                }
            }

            bool TryAsk(LocalBridge bridge)
            {
                try
                {
                    return bridge.Connect().Ask("POST", "{}").Status == 200;
                }
                catch (Exception e) when (e is IOException || e is AuthenticationException || e is ObjectDisposedException)
                {
                    return false;
                }
            }
        }

        [Fact]
        public void AConnectionWithoutARequestEnds()
        {
            Assert.Equal((10, 60), (BridgeTimes.Default.Head.TotalSeconds, BridgeTimes.Default.Idle.TotalSeconds));
            var times = CreateTimes();
            (times.Head, times.Body, times.Idle) = (TimeSpan.FromMilliseconds(600), TimeSpan.FromMilliseconds(600), TimeSpan.FromMilliseconds(1200));
            using (var bridge = new LocalBridge(times))
            {
                bridge.Serve();
                using (var stranger = bridge.Connect())
                {
                    Assert.Equal(408, stranger.Receive().Status);
                    Assert.True(stranger.HasEnded());
                }

                var agent = bridge.Connect();
                Assert.Equal(200, agent.Ask("POST", "{}").Status);
                Wait(() => bridge.Host.Status.Agents == 1);
                agent.SendRaw(agent.Head("POST", "Content-Length: 5\r\n") + "\r\n{");
                var answer = agent.Receive();
                Assert.Equal(408, answer.Status);
                Assert.NotEmpty(answer.Error);

                agent = bridge.Connect();
                Assert.Equal(200, agent.Ask("POST", "{}").Status);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Assert.True(agent.HasEnded());
                Assert.InRange(watch.Elapsed.TotalSeconds, 1.0, 15);
                Wait(() => bridge.Host.Status.Agents == 0);
            }
        }

        /// <summary>Neither long nor damaged data end the waiting (FR-018).</summary>
        [Fact]
        public void RandomDataDoNotDisturb()
        {
            using (var bridge = new LocalBridge())
            {
                bridge.Serve();
                var random = new Random(3);
                for (var i = 0; i < 40; i++)
                {
                    var data = new byte[random.Next(1, 60000)];
                    random.NextBytes(data);
                    try
                    {
                        if (i % 2 == 0)
                            using (var client = new TcpClient("127.0.0.1", bridge.Host.AgentPort))
                                client.GetStream().Write(data, 0, data.Length);
                        else
                            using (var agent = new SimulatedAgent(bridge.Address, "", bridge.Settings.Identity.Certificate))
                                agent.SendRaw(data);
                    }
                    catch (IOException)
                    {
                        // The bridge has had enough.
                    }
                }

                Assert.Equal(200, bridge.Connect().Ask("POST", "{}").Status);
            }
        }
    }
}
