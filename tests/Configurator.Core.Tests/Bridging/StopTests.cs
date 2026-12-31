using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Routing;
using Xunit;
using static Configurator.Core.Tests.Bridging.LocalBridge;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>The user ends connections: at once, told to the MCP server, and with nothing passed on afterwards (FR-002, FR-016, SC-008).</summary>
    public class StopTests
    {
        private const string Request = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\"}";
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

        private static BridgeSettings CreateFixedSettings()
        {
            var settings = CreateSettings();
            (settings.OuterPort, settings.AgentPort) = (TestRouter.GetFreePort(), TestRouter.GetFreePort());
            return settings;
        }

        private static void AssertFree(int port)
        {
            var listener = new TcpListener(IPAddress.Any, port) { ExclusiveAddressUse = true };
            listener.Start();
            listener.Stop();
        }

        private static void Stop(LocalBridge bridge)
        {
            var watch = Stopwatch.StartNew();
            bridge.Host.Stop();
            Assert.InRange(watch.Elapsed, TimeSpan.Zero, Limit);
        }

        [Fact]
        public void BothConnectionsEndAndBothPortsAreFree()
        {
            var settings = CreateFixedSettings();
            using (var bridge = new LocalBridge(settings: settings))
            using (var reached = new CountdownEvent(2))
            {
                var server = bridge.Serve();
                var (asking, listening, idle) = (bridge.Connect(), bridge.Connect(), bridge.Connect());
                Assert.Equal(200, idle.Ask("POST", Request).Status);
                server.Handle = c => reached.Signal();
                asking.Send("POST", Request);
                listening.Send("GET");
                Assert.True(reached.Wait(30000));
                Assert.Equal(3, bridge.Host.Status.Agents);

                Stop(bridge);
                AssertFree(settings.OuterPort);
                AssertFree(settings.AgentPort);
                Assert.True(server.Ended.Wait(30000));
                Assert.Equal(((byte?)1, null, 3), (server.Farewell, server.Mistake, server.Calls.Count));
                // The first one may still learn that its result is unknown.
                Assert.True(idle.HasEnded());
                Assert.ThrowsAny<IOException>(() => ReadToEnd(asking));
                Assert.ThrowsAny<IOException>(() => ReadToEnd(listening));
                var status = bridge.Host.Status;
                Assert.Equal((BridgeState.Stopped, 0, null, null), (status.State, status.Agents, status.ServerName, status.Failure));
                Assert.False(bridge.Host.IsAgentConnected);

                // Once more, and with the same settings.
                bridge.Host.Stop();
                Assert.Null(bridge.Host.Start());
                bridge.Serve();
                using (var again = bridge.Connect())
                    Assert.Equal("{}", again.Ask("POST", Request).Text);
            }
        }

        private static void ReadToEnd(SimulatedAgent agent)
        {
            while (true)
                agent.Receive();
        }

        /// <summary>A server that takes nothing holds up neither the stop nor the ports.</summary>
        [Fact]
        public async Task NobodyCanHoldUpTheStop()
        {
            var settings = CreateFixedSettings();
            using (var bridge = new LocalBridge(settings: settings))
            {
                var server = bridge.Serve();
                server.IsDeaf = true;
                var body = new string(' ', 4000000);
                var sending = Enumerable.Range(0, 4).Select(i => Run(() =>
                {
                    try
                    {
                        bridge.Connect().Ask("POST", body);
                    }
                    catch (IOException)
                    {
                    }
                })).ToArray();
                Wait(() => bridge.Host.Status.Requests > 0 || bridge.Host.Status.Agents == 4);
                Thread.Sleep(500);
                Stop(bridge);
                AssertFree(settings.OuterPort);
                AssertFree(settings.AgentPort);
                server.IsDeaf = false;
                await Task.WhenAll(sending);
            }
        }

        /// <summary>In the middle of many requests; the simulated server notices everything that comes after the farewell.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task NothingIsPassedOnAfterwards(bool isKeyReplaced)
        {
            for (var round = 0; round < 10; round++)
            {
                var times = CreateTimes();
                // The tests keep the computer busy; the bridge waits only as long as the other side needs.
                times.Farewell = TimeSpan.FromSeconds(4);
                using (var bridge = new LocalBridge(times))
                {
                    var server = bridge.Serve();
                    var asking = Enumerable.Range(0, 6).Select(i => bridge.Connect()).Select(agent => Run(() =>
                    {
                        try
                        {
                            while (agent.Ask("POST", Request).Status == 200)
                            {
                            }
                        }
                        catch (IOException)
                        {
                        }
                    })).ToArray();
                    Wait(() => bridge.Host.Status.Answers > 20 + round);
                    if (isKeyReplaced)
                        bridge.Host.ReplaceKey(RouterKey.Create());
                    else
                        Stop(bridge);
                    Assert.True(server.Ended.Wait(30000));
                    await Task.WhenAll(asking);
                    Assert.Equal((null, (byte?)(isKeyReplaced ? 2 : 1)), (server.Mistake?.Message, server.Farewell));
                }
            }
        }

        [Fact]
        public void ANewKeyEndsTheConnectionWithTheOldOne()
        {
            using (var bridge = new LocalBridge())
            {
                var old = bridge.Settings.Key;
                var server = bridge.Serve();
                var agent = bridge.Connect();
                Assert.Equal(200, agent.Ask("POST", Request).Status);
                using (var proving = new TcpClient())
                {
                    proving.Connect(IPAddress.Loopback, bridge.Host.OuterPort);
                    Thread.Sleep(100);
                    bridge.Host.ReplaceKey(RouterKey.Create());
                    Assert.Equal((BridgeState.Waiting, null), (bridge.Host.Status.State, bridge.Host.Status.ServerName));
                    Assert.True(server.Ended.Wait(30000));
                    Assert.Equal((byte?)2, server.Farewell);
                    proving.ReceiveTimeout = 5000;
                    Assert.Equal(-1, ReadByte(proving));
                }

                Assert.NotEqual(old.Text, bridge.Settings.Key.Text);
                Assert.Equal("key", Assert.Throws<RefusedException>(() => new SimulatedServer(bridge.Host.OuterPort, old)).Message);
                Wait(() => bridge.Host.Status.Refusals == 1);
                Assert.Equal(BridgeFailureKind.WrongKey, bridge.Host.Status.Refusal.Failure.Kind);

                // The agent is not concerned.
                Assert.Equal(503, agent.Ask("POST", Request).Status);
                bridge.Serve();
                Assert.Equal((0L, null), (bridge.Host.Status.Refusals, bridge.Host.Status.Refusal));
                Assert.Equal(200, agent.Ask("POST", Request).Status);
            }
        }

        private static int ReadByte(TcpClient client)
        {
            try
            {
                return client.GetStream().ReadByte();
            }
            catch (IOException e) when ((e.InnerException as SocketException)?.SocketErrorCode != SocketError.TimedOut)
            {
                return -1;
            }
        }

        [Fact]
        public void ANewTokenEndsTheConnectionsWithTheOldOne()
        {
            using (var bridge = new LocalBridge())
            using (var reached = new ManualResetEventSlim())
            {
                var old = bridge.Settings.Token;
                var server = bridge.Serve();
                var (asking, idle) = (bridge.Connect(), bridge.Connect());
                Assert.Equal(200, idle.Ask("POST", Request).Status);
                server.Handle = c => reached.Set();
                asking.Send("POST", Request);
                Assert.True(reached.Wait(30000));
                Assert.True(bridge.Host.IsAgentConnected);

                bridge.Host.ReplaceToken(AgentToken.Create());
                Assert.True(asking.HasEnded() && idle.HasEnded());
                Assert.True(server.Calls.Last().Cancelled.Wait(30000));
                Wait(() => bridge.Host.Status.Agents == 0);
                Assert.False(bridge.Host.IsAgentConnected);
                Assert.Equal(401, bridge.Connect(old.Text).Ask("POST", Request).Status);
                Assert.False(bridge.Host.IsAgentConnected);

                // The MCP server is not concerned.
                server.Handle = c => c.Answer(200, "{}");
                Assert.Equal(200, bridge.Connect().Ask("POST", Request).Status);
                Assert.True(bridge.Host.IsAgentConnected);
                Assert.Equal((BridgeState.Connected, 3), (bridge.Host.Status.State, server.Calls.Count));
            }
        }

        [Fact]
        public void SecretsCanBeReplacedWithoutRunning()
        {
            var settings = CreateSettings();
            using (var host = CreateHost(settings))
            {
                var (key, token) = (RouterKey.Create(), AgentToken.Create());
                host.ReplaceKey(key);
                host.ReplaceToken(token);
                Assert.Equal((key, token, BridgeState.Stopped), (settings.Key, settings.Token, host.Status.State));
                Assert.Throws<ArgumentNullException>(() => host.ReplaceKey(null));
                Assert.Throws<ArgumentNullException>(() => host.ReplaceToken(null));
            }
        }

        /// <summary>Agents close their connections between requests, and count as connected for 30 s more.</summary>
        [Fact]
        public void AnAgentIsConnectedForAWhile()
        {
            var clock = new VirtualClock();
            using (var bridge = new LocalBridge(clock: clock))
            {
                Assert.False(bridge.Host.IsAgentConnected);
                Assert.Null(bridge.Host.Status.LastRequest);
                clock.Wait(TimeSpan.FromHours(1));
                using (var agent = bridge.Connect())
                {
                    Assert.Equal(503, agent.Ask("POST", Request).Status);
                    clock.Wait(TimeSpan.FromMinutes(5));
                    Assert.True(bridge.Host.IsAgentConnected);
                }

                Wait(() => bridge.Host.Status.Agents == 0);
                Assert.Equal((clock.Now - TimeSpan.FromMinutes(5), 1L), (bridge.Host.Status.LastRequest, bridge.Host.Status.Failures));
                clock.Wait(TimeSpan.FromSeconds(29));
                Assert.True(bridge.Host.IsAgentConnected);
                clock.Wait(TimeSpan.FromSeconds(1));
                Assert.False(bridge.Host.IsAgentConnected);
            }
        }

        [Fact]
        public void TheAgentPortCanBeOnThisComputerFirst()
        {
            var addresses = BridgeHost.GetAgentAddresses();
            Assert.Equal(IPAddress.Loopback, addresses[0]);
            Assert.All(addresses, a => Assert.True(BridgeSettings.TryParseAddress(a.ToString(), out _)));
        }
    }
}
