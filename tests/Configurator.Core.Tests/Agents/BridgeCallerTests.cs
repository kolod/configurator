using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using Configurator.Core.Agents;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Bridging;
using Configurator.Core.Tests.Routing;
using Xunit;
using static Configurator.Core.Tests.Bridging.LocalBridge;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>The program at the real bridge, as in specs/007-mcp-bridge/contracts/bridge-exchange.md (FR-010 to FR-012, FR-016 of specs/008-mcp-server).</summary>
    public class BridgeCallerTests
    {
        private static readonly KeyValuePair<string, string>[] Json = { new KeyValuePair<string, string>("Content-Type", "application/json") };
        private static readonly KeyValuePair<string, string>[] Events = { new KeyValuePair<string, string>("Content-Type", "text/event-stream") };

        /// <summary>A caller and what it tells.</summary>
        private sealed class TestCaller : IDisposable
        {
            private readonly BridgeCaller _caller;
            private int _ended;

            public TestCaller(int port, RouterKey key, BridgeTarget.Handler serve = null, BridgeTimes times = null, params double[] pauses)
            {
                var callTimes = TestRouter.CreateTimes();
                if (pauses.Length > 0)
                    callTimes.CallAgain = pauses.Select(TimeSpan.FromMilliseconds).ToArray();
                _caller = new BridgeCaller(new BridgeTarget
                {
                    Host = "127.0.0.1", Port = port, Key = key, Name = "Hall 3", Version = "1.2.3", Times = times ?? CreateTimes(), CallTimes = callTimes,
                    Serve = serve ?? ((method, getField, body, answer, gone) => answer.Write(200, Json, body)),
                    OnEnded = () => Interlocked.Increment(ref _ended),
                    OnChanged = (bridge, failure) => Changes.Enqueue((bridge, failure?.Kind))
                });
            }

            public ConcurrentQueue<(BridgePresence Bridge, AccessFailureKind? Failure)> Changes { get; } = new ConcurrentQueue<(BridgePresence, AccessFailureKind?)>();
            public int Ended => Volatile.Read(ref _ended);
            public bool IsConnected => Changes.LastOrDefault().Bridge != null;
            public void WaitFor(AccessFailureKind failure) => Wait(() => Changes.Any(c => c.Failure == failure));
            public void WaitForConnection() => Wait(() => IsConnected);
            public void Dispose() => _caller.Dispose();
        }

        /// <summary>Waits like a bridge, and does with each caller what the test wants.</summary>
        private sealed class FakeBridge : IDisposable
        {
            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly RouterCertificate _certificate = new RouterCertificate("ConfiguratorRouter-", "configurator");
            private readonly ScramSecret _secret = new ScramSecret(TestRouter.Key);

            public FakeBridge(Action<FakeBridge, TcpClient> serve)
            {
                _listener.Start();
                new Thread(() =>
                {
                    try
                    {
                        while (true)
                            using (var client = _listener.AcceptTcpClient())
                            {
                                Calls.Enqueue(Stopwatch.GetTimestamp());
                                try
                                {
                                    serve(this, client);
                                }
                                catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is RouteException)
                                {
                                }
                            }
                    }
                    catch (Exception e) when (e is SocketException || e is ObjectDisposedException || e is InvalidOperationException)
                    {
                    }
                }) { IsBackground = true, Name = nameof(FakeBridge) }.Start();
            }

            public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

            /// <summary>When somebody has called.</summary>
            public ConcurrentQueue<long> Calls { get; } = new ConcurrentQueue<long>();

            /// <summary>The caller has proved the key, and waits for the acceptance.</summary>
            public BridgeStream Accept(TcpClient client) => BridgeStream.Accept(client, "127.0.0.1", _certificate, _secret, CreateTimes());

            /// <summary>Only the protection.</summary>
            public SslStream Protect(TcpClient client)
            {
                var stream = new SslStream(client.GetStream());
                stream.AuthenticateAsServer(_certificate.Certificate, false, SslProtocols.Tls12, false);
                return stream;
            }

            public void Dispose()
            {
                _listener.Stop();
                _certificate.Dispose();
            }
        }

        private static void Write(Stream stream, BridgeMessage message)
        {
            var bytes = message.ToBytes();
            stream.Write(bytes, 0, bytes.Length);
        }

        [Fact]
        public void BothSidesKnowEachOtherAndRequestsArrive()
        {
            var fields = new ConcurrentQueue<string>();
            using (var bridge = new LocalBridge())
            using (var caller = new TestCaller(bridge.Host.OuterPort, bridge.Settings.Key, (method, getField, body, answer, gone) =>
            {
                fields.Enqueue(method + " " + getField("mcp-session-ID") + " " + getField("MCP-Protocol-Version") + " " + (getField("Authorization") ?? "none"));
                answer.Write(body.Length == 0 ? 202 : 200, Json, body);
            }))
            {
                caller.WaitForConnection();
                var change = Assert.Single(caller.Changes);
                Assert.Equal(("Office", "4.5.6", "127.0.0.1", null), (change.Bridge.Name, change.Bridge.Version, change.Bridge.Address, change.Failure));
                Wait(() => bridge.Host.Status.State == BridgeState.Connected);
                Assert.Equal(("Hall 3", "1.2.3"), (bridge.Host.Status.ServerName, bridge.Host.Status.ServerVersion));

                var agent = bridge.Connect();
                var answer = agent.Ask("POST", "{\"a\":\"Ж\"}", "Mcp-Session-Id: s-1\r\nMCP-Protocol-Version: 2025-11-25\r\n");
                Assert.Equal((200, "{\"a\":\"Ж\"}", "application/json"), (answer.Status, answer.Text, answer["Content-Type"]));
                Assert.Equal(202, agent.Ask("POST", "").Status);
                Assert.Equal(new[] { "POST s-1 2025-11-25 none", "POST   none" }, fields);
                // Signs of life keep the connection.
                Assert.Single(caller.Changes);
                Assert.Equal(0, caller.Ended);
            }
        }

        [Fact]
        public void AWrongKeyIsToldAndTheRightOneConnectsByItself()
        {
            using (var bridge = new LocalBridge())
            {
                var key = RouterKey.Create();
                using (var caller = new TestCaller(bridge.Host.OuterPort, key))
                {
                    caller.WaitFor(AccessFailureKind.WrongKey);
                    Wait(() => bridge.Host.Status.Refusal?.Failure.Kind == BridgeFailureKind.WrongKey);
                    bridge.Host.ReplaceKey(key);
                    caller.WaitForConnection();
                    Assert.All(caller.Changes.Take(caller.Changes.Count - 1), c => Assert.Equal(AccessFailureKind.WrongKey, c.Failure));
                }
            }
        }

        [Fact]
        public void ABridgeThatStartsLaterIsReached()
        {
            var settings = CreateSettings();
            settings.OuterPort = TestRouter.GetFreePort();
            using (var caller = new TestCaller(settings.OuterPort, settings.Key))
            {
                caller.WaitFor(AccessFailureKind.BridgeNotReachable);
                using (new LocalBridge(settings: settings))
                    caller.WaitForConnection();
                // The bridge has said farewell.
                caller.WaitFor(AccessFailureKind.ConnectionLost);
                Assert.Equal(1, caller.Ended);
                using (new LocalBridge(settings: settings))
                    caller.WaitForConnection();
            }
        }

        [Fact]
        public void ABusyBridgeIsToldAndTakenWhenItIsFree()
        {
            using (var bridge = new LocalBridge())
            {
                var other = bridge.Serve(name: "Other");
                using (var caller = new TestCaller(bridge.Host.OuterPort, bridge.Settings.Key))
                {
                    caller.WaitFor(AccessFailureKind.BridgeBusy);
                    Assert.Equal("Other", bridge.Host.Status.ServerName);
                    other.Dispose();
                    caller.WaitForConnection();
                    Wait(() => bridge.Host.Status.ServerName == "Hall 3");
                }
            }
        }

        [Fact]
        public void AnotherVersionIsTold()
        {
            using (var bridge = new FakeBridge((fake, client) =>
            {
                var stream = fake.Protect(client);
                Assert.Equal(1, BridgeMessage.Read(stream, 2048).ReadHello());
                Write(stream, BridgeMessage.AnswerHello(false));
                Assert.Null(BridgeMessage.Read(stream, 2048));
            }))
            using (var caller = new TestCaller(bridge.Port, TestRouter.Key))
            {
                caller.WaitFor(AccessFailureKind.VersionNotSupported);
                Assert.All(caller.Changes, c => Assert.Equal(AccessFailureKind.VersionNotSupported, c.Failure));
            }
        }

        /// <summary>It agrees to everything, but does not know the key: nothing is told to it, not even the name of this computer.</summary>
        [Fact]
        public void SomebodyInBetweenIsNoticed()
        {
            var after = new ConcurrentQueue<BridgeMessage>();
            using (var bridge = new FakeBridge((fake, client) =>
            {
                var stream = fake.Protect(client);
                var proof = new ScramServer(new ScramSecret(RouterKey.Create()), new byte[32], BridgeMessage.User);
                BridgeMessage.Read(stream, 2048);
                Write(stream, BridgeMessage.AnswerHello(true));
                Write(stream, BridgeMessage.AnswerProof(proof.Answer(BridgeMessage.Read(stream, 2048).ReadProof())));
                Assert.DoesNotContain(TestRouter.Key.Password, BridgeMessage.Read(stream, 2048).ReadProof());
                Write(stream, BridgeMessage.AnswerLastProof("v=" + Convert.ToBase64String(new byte[32])));
                after.Enqueue(BridgeMessage.Read(stream, 2048));
            }))
            using (var caller = new TestCaller(bridge.Port, TestRouter.Key))
            {
                caller.WaitFor(AccessFailureKind.NotProtected);
                Wait(() => after.Count > 0);
                Assert.All(after, Assert.Null);
                Assert.All(caller.Changes, c => Assert.Equal(AccessFailureKind.NotProtected, c.Failure));
            }
        }

        [Fact]
        public void SomethingElseThanABridgeIsTold()
        {
            using (var other = new FakeBridge((fake, client) =>
            {
                var bytes = Encoding.ASCII.GetBytes("HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\n\r\n");
                client.GetStream().Write(bytes, 0, bytes.Length);
                client.GetStream().Read(new byte[1024], 0, 1024);
            }))
            using (var caller = new TestCaller(other.Port, TestRouter.Key))
                caller.WaitFor(AccessFailureKind.NotProtected);
        }

        /// <summary>It takes the connection and says nothing.</summary>
        [Fact]
        public void SilenceBeforeTheProofHasALimit()
        {
            Assert.Equal(10, BridgeTimes.Default.Protection.TotalSeconds);
            var times = CreateTimes();
            times.Protection = TimeSpan.FromMilliseconds(300);
            var isOver = new ManualResetEventSlim();
            using (var other = new FakeBridge((fake, client) => isOver.Wait(20000)))
            using (var caller = new TestCaller(other.Port, TestRouter.Key, times: times))
            {
                caller.WaitFor(AccessFailureKind.BridgeNotReachable);
                isOver.Set();
            }
        }

        [Fact]
        public void AReplacedKeyIsToldAtOnce()
        {
            var begun = new ManualResetEventSlim();
            var cancelled = new ManualResetEventSlim();
            using (var bridge = new LocalBridge())
            using (var caller = new TestCaller(bridge.Host.OuterPort, bridge.Settings.Key, (method, getField, body, answer, gone) =>
            {
                begun.Set();
                if (gone.WaitHandle.WaitOne(20000))
                    cancelled.Set();
                answer.Write(200, Json, body);
            }))
            {
                caller.WaitForConnection();
                var agent = bridge.Connect();
                agent.Send("POST", "{}");
                Assert.True(begun.Wait(20000));
                bridge.Host.ReplaceKey(RouterKey.Create());
                Wait(() => caller.Changes.Count > 1);
                Assert.Equal(AccessFailureKind.WrongKey, caller.Changes.ElementAt(1).Failure);
                Assert.True(cancelled.Wait(20000));
                Assert.Equal(502, agent.Receive().Status);
                Assert.Equal(1, caller.Ended);
            }
        }

        [Fact]
        public void TheEndIsToldToTheBridge()
        {
            // Without the farewell it would notice nothing for a long time.
            var times = CreateTimes();
            times.Loss = TimeSpan.FromMinutes(10);
            using (var bridge = new LocalBridge(times))
            {
                var caller = new TestCaller(bridge.Host.OuterPort, bridge.Settings.Key, times: times);
                caller.WaitForConnection();
                var watch = Stopwatch.StartNew();
                caller.Dispose();
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
                bridge.WaitForLoss();
                Assert.Single(caller.Changes);
                Assert.Equal(1, caller.Ended);
            }
        }

        [Fact]
        public void ItCanBeEndedAtAnyMoment()
        {
            using (var bridge = new LocalBridge())
                for (var i = 0; i < 20; i++)
                {
                    var caller = new TestCaller(bridge.Host.OuterPort, bridge.Settings.Key);
                    Thread.Sleep(i * 3);
                    caller.Dispose();
                    bridge.WaitForLoss();
                }
        }

        /// <summary>The cable is pulled: nothing comes any more, and nothing tells it.</summary>
        [Fact]
        public void SilenceIsNoticedAndTheBridgeCalledAgain()
        {
            var times = CreateTimes();
            times.Loss = TimeSpan.FromMilliseconds(1500);
            using (var bridge = new LocalBridge(times, hasServerNetwork: true))
            using (var caller = new TestCaller(bridge.ServerNetwork.Port, bridge.Settings.Key, times: times))
            {
                caller.WaitForConnection();
                // Signs of life keep a connection without requests.
                Thread.Sleep(2500);
                Assert.Single(caller.Changes);
                bridge.ServerNetwork.Hold();
                caller.WaitFor(AccessFailureKind.ConnectionLost);
                Assert.Equal(1, caller.Ended);
                bridge.ServerNetwork.Cut();
                bridge.ServerNetwork.Release();
                caller.WaitForConnection();
                Wait(() => bridge.Host.Status.State == BridgeState.Connected);
                Assert.Equal(200, bridge.Connect().Ask("POST", "{}").Status);
            }
        }

        [Fact]
        public void ThirtyTwoRequestsRunAtTheSameTime()
        {
            var running = 0;
            var goOn = new ManualResetEventSlim();
            using (var bridge = new LocalBridge())
            using (var caller = new TestCaller(bridge.Host.OuterPort, bridge.Settings.Key, (method, getField, body, answer, gone) =>
            {
                Interlocked.Increment(ref running);
                Assert.True(goOn.Wait(30000));
                answer.Write(200, Json, body);
            }))
            {
                caller.WaitForConnection();
                var agents = new List<SimulatedAgent>();
                for (var round = 0; round < 3; round++)
                {
                    goOn.Reset();
                    running = 0;
                    for (var i = 0; i < BridgeConnection.MaxCalls; i++)
                    {
                        if (round == 0)
                            agents.Add(bridge.Connect());
                        agents[i].Send("POST", "{\"n\":" + i + "}");
                        // The bridge takes only some connections that have not asked yet.
                        if (round == 0)
                            Wait(() => Volatile.Read(ref running) == i + 1);
                    }

                    Wait(() => Volatile.Read(ref running) == agents.Count);
                    Assert.Equal(503, bridge.Connect().Ask("POST", "{}").Status);
                    goOn.Set();
                    // Their places are free again at once.
                    Assert.Equal(agents.Select((a, i) => (200, "{\"n\":" + i + "}")), agents.Select(a => a.Receive()).Select(a => (a.Status, a.Text)));
                }

                Assert.Single(caller.Changes);
            }
        }

        [Fact]
        public void ARequestEndsWithItsAgent()
        {
            var begun = new ManualResetEventSlim();
            var ended = new ManualResetEventSlim();
            using (var bridge = new LocalBridge())
            using (var caller = new TestCaller(bridge.Host.OuterPort, bridge.Settings.Key, (method, getField, body, answer, gone) =>
            {
                if (body.Length == 2)
                {
                    answer.Write(200, Json, body);
                    return;
                }

                answer.Begin(Events);
                begun.Set();
                Assert.True(gone.WaitHandle.WaitOne(20000));
                Assert.Throws<IOException>(() => answer.WritePart(new byte[1]));
                Assert.Throws<IOException>(() => answer.End());
                ended.Set();
            }))
            {
                caller.WaitForConnection();
                using (var agent = bridge.Connect())
                {
                    agent.Send("POST", "{\"wait\":1}");
                    Assert.True(begun.Wait(20000));
                }

                Assert.True(ended.Wait(20000));
                Assert.Equal(200, bridge.Connect().Ask("POST", "{}").Status);
                Assert.Single(caller.Changes);
            }
        }

        /// <summary>An answer that was not finished is not left open.</summary>
        [Fact]
        public void AnAnswerThatCannotBeFinishedIsTold()
        {
            using (var bridge = new LocalBridge())
            using (var caller = new TestCaller(bridge.Host.OuterPort, bridge.Settings.Key, (method, getField, body, answer, gone) => throw new IOException()))
            {
                caller.WaitForConnection();
                Assert.Equal(502, bridge.Connect().Ask("POST", "{}").Status);
                Assert.Single(caller.Changes);
            }
        }

        [Fact]
        public void LongBodiesArriveWhole()
        {
            var line = Encoding.ASCII.GetBytes("data: " + new string('x', 100000) + "\n\n");
            // So many events may be under way: the bridge gives up an answer of which more than 4 MB wait for the agent.
            using (var free = new SemaphoreSlim(10))
            using (var bridge = new LocalBridge())
            using (var caller = new TestCaller(bridge.Host.OuterPort, bridge.Settings.Key, (method, getField, body, answer, gone) =>
            {
                if (getField("Mcp-Session-Id") == null)
                {
                    answer.Write(200, Json, body);
                    return;
                }

                // In all more than the bridge keeps for an answer.
                answer.Begin(Events);
                for (var i = 0; i < 80; i++)
                {
                    Assert.True(free.Wait(TimeSpan.FromSeconds(30)));
                    answer.WritePart(line);
                }

                answer.End();
            }))
            {
                caller.WaitForConnection();
                var agent = bridge.Connect();
                foreach (var length in new[] { 16383, 16384, 16385, HttpReader.MaxBody })
                {
                    var text = "\"" + string.Concat(Enumerable.Range(0, length / 7 + 1).Select(i => i.ToString("D7"))).Substring(0, length - 2) + "\"";
                    var answer = agent.Ask("POST", text);
                    Assert.Equal(200, answer.Status);
                    Assert.True(text == answer.Text);
                }

                agent.Send("POST", "{}", "Mcp-Session-Id: x\r\n");
                Assert.Equal(200, agent.ReceiveHead().Status);
                var count = 0;
                for (var part = agent.ReceivePart(); part != null; part = agent.ReceivePart())
                {
                    var before = count / line.Length;
                    count += part.Length;
                    if (count / line.Length > before)
                        free.Release(count / line.Length - before);
                }

                Assert.Equal(80 * line.Length, count);
            }
        }

        /// <summary>1, 2, 5 and 10 s, then every 10 s; the last one at once if a person has to do something.</summary>
        [Fact]
        public void TheTimesOfTheNewCallsAreThoseOfTheContract()
        {
            Assert.Equal(new[] { 1.0, 2, 5, 10 }, new AgentAccessParts().CallTimes.CallAgain.Select(t => t.TotalSeconds));
            Assert.Same(BridgeTimes.Default, new AgentAccessParts().PortTimes);

            double[] GetPauses(FakeBridge bridge) => bridge.Calls.Zip(bridge.Calls.Skip(1), (a, b) => (b - a) * 1000.0 / Stopwatch.Frequency).ToArray();
            using (var bridge = new FakeBridge((fake, client) => { }))
            using (new TestCaller(bridge.Port, TestRouter.Key, null, null, 50, 100, 200, 400))
            {
                Wait(() => bridge.Calls.Count >= 7);
                var expected = new[] { 50, 100, 200, 400, 400, 400 };
                // Timers of Windows can be a little early; a busy computer makes everything later.
                Assert.All(GetPauses(bridge).Take(6).Zip(expected, (real, least) => real - least), d => Assert.InRange(d, -20, 20000));
            }

            using (var bridge = new FakeBridge((fake, client) =>
            {
                var stream = fake.Protect(client);
                BridgeMessage.Read(stream, 2048);
                Write(stream, BridgeMessage.AnswerHello(false));
                BridgeMessage.Read(stream, 2048);
            }))
            using (new TestCaller(bridge.Port, TestRouter.Key, null, null, 1, 800))
            {
                Wait(() => bridge.Calls.Count >= 2);
                Assert.InRange(GetPauses(bridge)[0], 780, 20000);
            }
        }

        /// <summary>A bridge that does not keep to the contract is left, and called again.</summary>
        [Theory]
        [InlineData("zero")]
        [InlineData("twice")]
        [InlineData("too many")]
        [InlineData("after the end")]
        [InlineData("too long")]
        [InlineData("unknown")]
        public void AMistakeOfTheBridgeEndsTheConnection(string mistake)
        {
            var served = 0;
            using (var bridge = new FakeBridge((fake, client) =>
            {
                var stream = fake.Accept(client);
                stream.Write(BridgeMessage.Accept("x", "1"));
                BridgeMessage Call(uint number) => BridgeMessage.Begin(number, "POST", Json);
                // Later kinds and what belongs to a call that has ended are no mistakes.
                stream.Write(new BridgeMessage(0x80, 0, new byte[3]));
                stream.Write(new BridgeMessage(BridgeMessage.Body, 77, new byte[3]));
                stream.Write(BridgeMessage.Simple(BridgeMessage.Cancel, 77));
                switch (mistake)
                {
                    case "zero":
                        stream.Write(Call(0));
                        break;
                    case "twice":
                        stream.Write(Call(1));
                        stream.Write(Call(1));
                        break;
                    case "too many":
                        for (var i = 1; i <= BridgeConnection.MaxCalls + 1; i++)
                            stream.Write(Call((uint)i));
                        break;
                    case "after the end":
                        stream.Write(Call(1));
                        stream.Write(BridgeMessage.Simple(BridgeMessage.End, 1));
                        stream.Write(new BridgeMessage(BridgeMessage.Body, 1, new byte[1]));
                        break;
                    case "too long":
                        stream.Write(Call(1));
                        for (var i = 0; i <= HttpReader.MaxBody / BridgeMessage.MaxData; i++)
                            stream.Write(new BridgeMessage(BridgeMessage.Body, 1, new byte[BridgeMessage.MaxData]));
                        break;
                    default:
                        stream.Write(BridgeMessage.Simple(0x30));
                        break;
                }

                while (stream.Read() != null)
                {
                }
            }))
            using (var caller = new TestCaller(bridge.Port, TestRouter.Key, (method, getField, body, answer, gone) =>
            {
                Interlocked.Increment(ref served);
                gone.WaitHandle.WaitOne(20000);
            }))
            {
                Wait(() => bridge.Calls.Count >= 2);
                Assert.Equal((AccessFailureKind?)AccessFailureKind.ConnectionLost, caller.Changes.ElementAt(1).Failure);
                Assert.Equal(mistake == "after the end", served > 0);
            }
        }

        /// <summary>FR-010, FR-011: with the bridge the program itself cannot be reached.</summary>
        [Fact]
        public void TheProgramOpensNoPort()
        {
            using (var bridge = new LocalBridge())
            using (var access = new LocalAccess(bridge: bridge))
            using (var agent = access.CreateAgent())
            {
                Assert.False(agent.Call("get_program_info").IsError);
                Assert.DoesNotContain(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners(), l => l.Port == access.Settings.Agents.Port);
            }
        }
    }
}
