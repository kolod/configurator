using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Configurator.Core.Bridging;
using Configurator.Core.Tests.Routing;
using Xunit;
using static Configurator.Core.Tests.Bridging.LocalBridge;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>Either connection ends at any moment: no request is asked twice, and the agent always learns what is known (FR-024, FR-025, SC-004, SC-005).</summary>
    public class CutBridgeTests
    {
        private const string Request = "{\"jsonrpc\":\"2.0\",\"id\":\"n-7\",\"method\":\"tools/call\"}";
        private const string First = "event: message\ndata: {\"method\":\"notifications/progress\"}\n\n";
        private const string Last = "event: message\ndata: {\"jsonrpc\":\"2.0\",\"id\":\"n-7\",\"result\":1}\n\n";

        /// <summary>No signs of life, so that the messages can be counted.</summary>
        private static BridgeTimes CreateQuietTimes()
        {
            var times = CreateTimes();
            times.Alive = TimeSpan.FromMinutes(5);
            return times;
        }

        private static void Answer(SimulatedCall call, bool isStream)
        {
            call.Begin(200, "Content-Type", isStream ? "text/event-stream" : "application/json");
            call.Send(isStream ? First : "{\"id\":\"n-7\",");
            // The last event comes in two messages, and must not arrive as half of one.
            call.Send(isStream ? Last.Substring(0, 30) : "\"result\":1");
            call.Send(isStream ? Last.Substring(30) : "}");
            call.End();
        }

        private static void AssertComplete(SimulatedAnswer answer, bool isStream) =>
            Assert.Equal((200, isStream ? First + Last : "{\"id\":\"n-7\",\"result\":1}"), (answer.Status, answer.Text));

        private static void AssertLost(SimulatedAnswer answer, bool isStream)
        {
            const string text = "The connection to the MCP server was lost. The result of the request is unknown.";
            if (answer.Status == 502)
            {
                Assert.Equal(text, answer.Error);
                return;
            }

            Assert.True(isStream);
            Assert.Equal(200, answer.Status);
            var rest = answer.Text.StartsWith(First) ? answer.Text.Substring(First.Length) : answer.Text;
            // The answer itself can have arrived completely just before.
            rest = rest.StartsWith(Last) ? rest.Substring(Last.Length) : rest;
            Assert.StartsWith("event: message\ndata: {", rest);
            Assert.EndsWith("}\n\n", rest);
            Assert.Equal(text, SimulatedAgent.ReadError(rest.Substring(rest.IndexOf('{')), out var id));
            Assert.Equal("n-7", id);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheConnectionToTheMcpServerIsCutAnywhere(bool isStream)
        {
            using (var bridge = new LocalBridge(CreateQuietTimes(), hasServerNetwork: true))
            {
                var agent = bridge.Connect();
                var network = bridge.ServerNetwork;
                var server = bridge.Serve(c => Answer(c, isStream), alive: 0);
                var before = network.Count;
                AssertComplete(agent.Ask("POST", Request), isStream);
                var messages = network.Count - before;
                // Three of the request, five of the answer.
                Assert.Equal(8, messages);
                var lost = 0;
                foreach (var isAfter in new[] { false, true })
                    for (var i = 1; i <= messages; i++)
                    {
                        var target = network.Count + i;
                        network.Rule = p => (p.CutsBefore, p.CutsAfter) = (!isAfter && p.Number == target, isAfter && p.Number == target);
                        var calls = server.Calls.Count;
                        var answer = agent.Ask("POST", Request);
                        // Behind the last message everything has arrived; behind the end of the request the answer may have been faster than the cut.
                        if (isAfter && (i == messages || i == 3 && answer.Status == 200 && !answer.Text.Contains("error")))
                            AssertComplete(answer, isStream);
                        else
                        {
                            AssertLost(answer, isStream);
                            lost++;
                        }

                        bridge.WaitForLoss();
                        Assert.InRange(server.Calls.Count - calls, i > 3 || isAfter && i == 3 ? 1 : 0, 1);
                        network.Rule = p => { };
                        var watch = Stopwatch.StartNew();
                        server = bridge.Serve(c => Answer(c, isStream), alive: 0);
                        AssertComplete(agent.Ask("POST", Request), isStream);
                        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
                        // Nothing of the one before was asked again.
                        Assert.Single(server.Calls);
                        Assert.Null(server.Mistake);
                    }

                Wait(() => bridge.Host.Status.Failures == lost);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheConnectionToTheAgentIsCutAnywhere(bool isStream)
        {
            using (var bridge = new LocalBridge(CreateQuietTimes(), hasAgentNetwork: true))
            {
                var server = bridge.Serve(c => Answer(c, isStream), alive: 0);
                var network = bridge.AgentNetwork;
                var before = network.Count;
                using (var agent = bridge.Connect())
                    AssertComplete(agent.Ask("POST", Request), isStream);
                var messages = network.Count - before;
                Assert.InRange(messages, 8, 30);
                foreach (var isAfter in new[] { false, true })
                    for (var i = 1; i <= messages; i++)
                    {
                        // Something of the end of the last connection may still be under way.
                        Wait(() => bridge.Host.Status.Agents == 0);
                        var calls = server.Calls.Count;
                        var target = network.Count + i;
                        network.Rule = p => (p.CutsBefore, p.CutsAfter) = (!isAfter && p.Number == target, isAfter && p.Number == target);
                        try
                        {
                            using (var agent = bridge.Connect())
                                AssertComplete(agent.Ask("POST", Request), isStream);
                        }
                        catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is System.Security.Authentication.AuthenticationException)
                        {
                        }

                        network.Rule = p => { };
                        Assert.InRange(server.Calls.Count - calls, 0, 1);
                        using (var agent = bridge.Connect())
                            AssertComplete(agent.Ask("POST", Request), isStream);
                    }

                Assert.Null(server.Mistake);
                Assert.False(server.Ended.IsSet);
                Assert.Equal(0L, bridge.Host.Status.Failures);
            }
        }

        /// <summary>A standing stream has no request whose result could be unknown; it only ends.</summary>
        [Fact]
        public void AStandingStreamOnlyEnds()
        {
            using (var bridge = new LocalBridge())
            {
                var server = bridge.Serve(c =>
                {
                    c.Begin(200, "Content-Type", "text/event-stream");
                    c.Send(First + "data: half");
                });
                var agent = bridge.Connect();
                agent.Send("GET");
                Assert.Equal(200, agent.ReceiveHead().Status);
                Assert.Equal(First, System.Text.Encoding.UTF8.GetString(agent.ReceivePart()));
                server.Dispose();
                Assert.Null(agent.ReceivePart());
                bridge.WaitForLoss();
                Assert.Equal(503, agent.Ask("GET").Status);
            }
        }

        [Fact]
        public void EveryRunningRequestLearnsIt()
        {
            using (var bridge = new LocalBridge())
            {
                var server = bridge.Serve(c => { });
                var agents = Enumerable.Range(0, 10).Select(i => bridge.Connect()).ToList();
                agents.ForEach(a => a.Send("POST", Request));
                Wait(() => server.Calls.Count == 10);
                server.Dispose();
                agents.ForEach(a => AssertLost(a.Receive(), false));
                Wait(() => bridge.Host.Status.Failures == 10);
                Assert.Equal(BridgeState.Waiting, bridge.Host.Status.State);
            }
        }

        /// <summary>The cable is pulled: nothing comes any more, and nothing tells it (SC-005: within 10 s with the usual times).</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SilenceIsNoticed(bool isDuringACall)
        {
            Assert.True(BridgeTimes.Default.Loss + TimeSpan.FromSeconds(1) < TimeSpan.FromSeconds(10));
            var times = CreateTimes();
            times.Loss = TimeSpan.FromMilliseconds(1500);
            using (var bridge = new LocalBridge(times, hasServerNetwork: true))
            {
                var server = bridge.Serve(c =>
                {
                    if (!isDuringACall)
                        c.Answer(200, "{}");
                });
                var agent = bridge.Connect();
                if (isDuringACall)
                {
                    agent.Send("POST", Request);
                    Wait(() => server.Calls.Count == 1);
                }

                // Signs of life keep a connection without requests.
                Thread.Sleep(2500);
                Assert.Equal(BridgeState.Connected, bridge.Host.Status.State);
                bridge.ServerNetwork.Hold();
                var watch = Stopwatch.StartNew();
                bridge.WaitForLoss();
                Assert.InRange(watch.Elapsed.TotalSeconds, 1, 8);
                if (isDuringACall)
                    AssertLost(agent.Receive(), false);
                Assert.Equal(503, agent.Ask("POST", "{}").Status);
                bridge.ServerNetwork.Cut();
                bridge.ServerNetwork.Release();
                bridge.Serve();
                Assert.Equal(200, agent.Ask("POST", "{}").Status);
            }
        }

        /// <summary>Without them the MCP server could not notice a loss either.</summary>
        [Fact]
        public void TheBridgeGivesSignsOfLife()
        {
            Assert.Equal((2.0, 8.0), (BridgeTimes.Default.Alive.TotalSeconds, BridgeTimes.Default.Loss.TotalSeconds));
            using (var bridge = new LocalBridge())
            {
                // This one begins nothing by itself.
                var server = bridge.Serve(alive: 0);
                Wait(() => server.Received.TryGetValue(0x20, out var count) && count >= 3);
                Assert.False(server.Received.ContainsKey(0x21));
                server.Send(0x20);
                Wait(() => server.Received.ContainsKey(0x21));
            }
        }

        /// <summary>The computer has slept: the connection is not believed to be alive only because no time was counted.</summary>
        [Fact]
        public void AJumpOfTheClockIsSilenceToo()
        {
            var times = CreateTimes();
            times.Loss = TimeSpan.FromMinutes(10);
            var clock = new SkippingClock();
            using (var bridge = new LocalBridge(times, clock))
            {
                var server = bridge.Serve();
                server.IsSilent = true;
                // What was sent before has to arrive first.
                Thread.Sleep(300);
                Assert.Equal(BridgeState.Connected, bridge.Host.Status.State);
                clock.Wait(TimeSpan.FromHours(1));
                bridge.WaitForLoss(TimeSpan.FromSeconds(5));
                bridge.Serve();
                Assert.Equal(200, bridge.Connect().Ask("POST", "{}").Status);
            }
        }
    }
}
