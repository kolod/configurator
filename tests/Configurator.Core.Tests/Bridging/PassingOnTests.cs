using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Configurator.Core.Bridging;
using Xunit;
using static Configurator.Core.Tests.Bridging.LocalBridge;

namespace Configurator.Core.Tests.Bridging
{
    /// <summary>Requests and answers go through the bridge as they are (FR-022, FR-023, FR-029, SC-002, SC-003).</summary>
    public class PassingOnTests
    {
        private const string Session = "S-1";
        private static readonly string[] Json = { "Content-Type", "application/json" };
        private static readonly string[] Events = { "Content-Type", "text/event-stream", "Cache-Control", "no-cache" };

        private static string ToEvent(string data) => "event: message\ndata: " + data + "\n\n";

        /// <summary>What a small MCP server answers; it is also asked directly, for the comparison.</summary>
        private static (int Status, string[] Fields, string Body) Answer(string method, string session, string body, bool hasSessions)
        {
            if (hasSessions && !body.Contains("\"initialize\"") && session != Session)
                return (404, Json, "{\"jsonrpc\":\"2.0\",\"error\":{\"code\":-32001,\"message\":\"Session not found\"}}");
            if (method == "DELETE")
                return (hasSessions ? 200 : 405, new[] { "Allow", "POST" }, "");
            if (body.Contains("\"initialize\""))
                return (200, hasSessions ? Json.Concat(new[] { "Mcp-Session-Id", Session }).ToArray() : Json, "{\"jsonrpc\":\"2.0\",\"id\":0,\"result\":{\"protocolVersion\":\"2025-11-25\"}}");
            if (body.Contains("notifications/"))
                return (202, new string[0], "");
            if (body.Contains("tools/call"))
                return (200, Events, "id: 1\ndata:\n\n" + ToEvent("{\"method\":\"notifications/progress\"}") + ToEvent("{\"jsonrpc\":\"2.0\",\"id\":2,\"result\":\"Піч 1 °C\"}"));
            return (200, Json, " {\"jsonrpc\" : \"2.0\",\r\n\"id\":1, \"result\":{\"tools\":[\"\\u0000 ä€𝄞\"]}} ");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void EverythingIsTheSameAsWithADirectConnection(bool hasSessions)
        {
            using (var bridge = new LocalBridge())
            {
                var server = bridge.Serve(c =>
                {
                    var (status, fields, body) = Answer(c.Method, c["Mcp-Session-Id"], c.Text, hasSessions);
                    c.Answer(status, body, fields.Concat(new[] { "Mcp-Known", "yes" }).ToArray());
                });
                var agent = bridge.Connect();
                string session = null;
                var requests = new[]
                {
                    ("POST", "{\"jsonrpc\":\"2.0\",\"id\":0,\"method\":\"initialize\"}"),
                    ("POST", "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}"),
                    ("POST", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}"),
                    ("POST", "  {\"id\":2 , \"method\":\"tools/call\",\r\n \"params\":{\"text\":\"Піч \\u00b0 𝄞\"}}\n"),
                    ("POST", "not JSON at all"),
                    ("DELETE", null)
                };
                foreach (var (method, body) in requests)
                {
                    var (status, fields, text) = Answer(method, session, body ?? "", hasSessions);
                    var answer = agent.Ask(method, body, session == null ? "" : "Mcp-Session-Id: " + session + "\r\n");
                    Assert.Equal((status, text), (answer.Status, answer.Text));
                    for (var i = 0; i < fields.Length; i += 2)
                        Assert.Equal(fields[i + 1], answer[fields[i]]);
                    Assert.Equal("yes", answer["Mcp-Known"]);
                    session = answer["Mcp-Session-Id"] ?? session;
                }

                Assert.Equal(requests.Select(r => (r.Item1, r.Item2 ?? "")), server.Calls.Select(c => (c.Method, c.Text)));
                Assert.Equal(hasSessions ? 404 : 200, agent.Ask("POST", "{}", "Mcp-Session-Id: other\r\n").Status);
                Assert.Null(server.Mistake);
                Wait(() => bridge.Host.Status.Answers == 6);
                Assert.Equal((6L, 0L), (bridge.Host.Status.Requests, bridge.Host.Status.Failures));
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(16384)]
        [InlineData(16385)]
        [InlineData(4 * 1024 * 1024)]
        public void AnyBytesOfAnyLengthArrive(int length)
        {
            var bytes = new byte[length];
            new Random(length).NextBytes(bytes);
            using (var bridge = new LocalBridge())
            {
                var server = bridge.Serve(c =>
                {
                    c.Begin(200, "Content-Type", "application/octet-stream");
                    c.Send(c.Body);
                    c.End();
                });
                var agent = bridge.Connect();
                agent.SendRaw(agent.Head("POST", "Content-Length: " + length + "\r\n") + "\r\n");
                agent.SendRaw(bytes);
                var answer = agent.Receive();
                Assert.Equal(200, answer.Status);
                Assert.True(bytes.SequenceEqual(answer.Body));
                Assert.True(bytes.SequenceEqual(server.Calls.Single().Body));
            }
        }

        /// <summary>An event does not wait for the next one.</summary>
        [Fact]
        public void EventsArriveOneByOne()
        {
            using (var bridge = new LocalBridge())
            using (var next = new SemaphoreSlim(0))
            {
                bridge.Serve(c =>
                {
                    c.Begin(200, Events);
                    for (var i = 0; i < 3; i++)
                    {
                        c.Send(ToEvent("part " + i));
                        next.Wait();
                    }

                    // Also one that comes in pieces, which needs more than one message.
                    c.Send("data: " + new string('x', 40000));
                    c.Send("\n");
                    c.Send("\n");
                    c.End();
                });
                var agent = bridge.Connect();
                agent.Send("POST", "{}");
                var head = agent.ReceiveHead();
                Assert.Equal((200, "no-cache"), (head.Status, head["Cache-Control"]));
                for (var i = 0; i < 3; i++)
                {
                    Assert.Equal(ToEvent("part " + i), Encoding.UTF8.GetString(agent.ReceivePart()));
                    next.Release();
                }

                var rest = "";
                for (var part = agent.ReceivePart(); part != null; part = agent.ReceivePart())
                    rest += Encoding.UTF8.GetString(part);
                Assert.Equal("data: " + new string('x', 40000) + "\n\n", rest);
                // The connection can be used again.
                next.Release(3);
                Assert.Equal(200, agent.Ask("POST", "{}").Status);
            }
        }

        /// <summary>For unasked messages. It stays open, and other requests go on meanwhile.</summary>
        [Fact]
        public void TheStandingStreamStays()
        {
            using (var bridge = new LocalBridge())
            {
                SimulatedCall standing = null;
                var server = bridge.Serve(c =>
                {
                    if (c.Method != "GET")
                    {
                        c.Answer(200, "{}");
                        return;
                    }

                    c.Begin(200, Events);
                    Volatile.Write(ref standing, c);
                });
                using (var listener = bridge.Connect())
                {
                    listener.Send("GET", null, "Last-Event-ID: 7\r\n");
                    Assert.Equal(200, listener.ReceiveHead().Status);
                    Wait(() => Volatile.Read(ref standing) != null);
                    Assert.Equal("7", standing["Last-Event-ID"]);
                    standing.Send(ToEvent("unasked 1"));
                    Assert.Equal(ToEvent("unasked 1"), Encoding.UTF8.GetString(listener.ReceivePart()));
                    Assert.Equal(200, bridge.Connect().Ask("POST", "{}").Status);
                    standing.Send(ToEvent("unasked 2"));
                    Assert.Equal(ToEvent("unasked 2"), Encoding.UTF8.GetString(listener.ReceivePart()));
                    Assert.False(standing.Cancelled.IsSet);
                    Assert.Equal(1L, bridge.Host.Status.Requests);
                }

                Assert.True(standing.Cancelled.Wait(20000));
                Assert.Null(server.Mistake);
                Assert.Equal(0L, bridge.Host.Status.Failures);
            }
        }

        [Fact]
        public void ASlowAgentDoesNotHoldUpTheOthers()
        {
            using (var bridge = new LocalBridge())
            {
                SimulatedCall slow = null;
                bridge.Serve(c =>
                {
                    if (c.Text != "slow")
                    {
                        c.Answer(200, c.Text);
                        return;
                    }

                    Volatile.Write(ref slow, c);
                    c.Begin(200, Events);
                    for (var i = 0; !c.Cancelled.IsSet && i < 400; i++)
                        c.Send(ToEvent(new string('x', 60000)));
                });
                bridge.Connect().Send("POST", "slow");
                var watch = Stopwatch.StartNew();
                var others = Enumerable.Range(0, 5).Select(i => Run(() =>
                {
                    var agent = bridge.Connect();
                    for (var n = 0; n < 40; n++)
                        Assert.Equal($"{i} {n}", agent.Ask("POST", $"{i} {n}").Text);
                })).ToList();
                others.ForEach(t => t.GetAwaiter().GetResult());
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15));
                // It has not taken 4 MB that wait for it; the MCP server need not go on.
                Assert.True(slow.Cancelled.Wait(20000));
                Assert.Equal(BridgeState.Connected, bridge.Host.Status.State);
            }
        }

        [Fact]
        public void AnAgentThatGoesCancelsItsCall()
        {
            using (var bridge = new LocalBridge())
            {
                var server = bridge.Serve(c =>
                {
                    if (c.Text == "wait")
                        c.Cancelled.Wait(20000);
                    // What still comes afterwards does not matter.
                    c.Answer(200, "{}");
                });
                using (var agent = bridge.Connect())
                {
                    agent.Send("POST", "wait");
                    Wait(() => server.Calls.Count == 1);
                }

                Assert.True(server.Calls.Single().Cancelled.Wait(20000));
                Wait(() => bridge.Host.Status.Agents == 0);
                Assert.Equal(200, bridge.Connect().Ask("POST", "{}").Status);
                Wait(() => bridge.Host.Status.Answers == 1);
                Assert.Equal((2L, 0L), (bridge.Host.Status.Requests, bridge.Host.Status.Failures));
                Assert.Equal(BridgeState.Connected, bridge.Host.Status.State);
            }
        }

        [Fact]
        public void The33rdCallAtTheSameTimeIsRefused()
        {
            using (var bridge = new LocalBridge())
            using (var end = new ManualResetEventSlim())
            {
                var server = bridge.Serve(c =>
                {
                    end.Wait(30000);
                    c.Answer(200, c.Text);
                });
                var agents = new List<SimulatedAgent>();
                for (var i = 0; i < 32; i++)
                {
                    agents.Add(bridge.Connect());
                    agents[i].Send("POST", "call " + i);
                }

                Wait(() => server.Calls.Count == 32);
                var last = bridge.Connect();
                var answer = last.Ask("POST", "one more");
                Assert.Equal(503, answer.Status);
                Assert.Contains("Too many", answer.Error);
                Assert.Equal(32, server.Calls.Count);
                end.Set();
                for (var i = 0; i < 32; i++)
                    Assert.Equal("call " + i, agents[i].Receive().Text);
                Assert.Equal("again", last.Ask("POST", "again").Text);
            }
        }

        [Fact]
        public void WithoutAnMcpServerTheAgentLearnsItAndCanGoOnLater()
        {
            using (var bridge = new LocalBridge())
            {
                var agent = bridge.Connect();
                foreach (var method in new[] { "POST", "GET", "DELETE" })
                {
                    var answer = agent.Ask(method, method == "POST" ? "{\"id\":1}" : null);
                    Assert.Equal(503, answer.Status);
                    Assert.Contains("No MCP server is connected", answer.Error);
                    Assert.DoesNotContain("unknown", answer.Error);
                }

                Assert.Equal((0L, 1L), (bridge.Host.Status.Requests, bridge.Host.Status.Failures));
                var server = bridge.Serve();
                Assert.Equal(200, agent.Ask("POST", "{}").Status);
                Assert.Single(server.Calls);
            }
        }

        public static IEnumerable<object[]> UnusableAnswers => new[] { "status 99", "status 600", "line break", "field name", "body with 204", "too long", "cancelled" }.Select(a => new object[] { a });

        /// <summary>The agent never gets something that is no answer, or that another program could understand differently.</summary>
        [Theory]
        [MemberData(nameof(UnusableAnswers))]
        public void AnUnusableAnswerIsAFailureWithAnUnknownResult(string kind)
        {
            using (var bridge = new LocalBridge())
            {
                var server = bridge.Serve(c =>
                {
                    switch (c.Text == "{}" ? "" : kind)
                    {
                        case "status 99": c.Answer(99, "x"); return;
                        case "status 600": c.Answer(600, "x"); return;
                        case "line break": c.Answer(200, "x", "Mcp-Text", "a\r\nX: b"); return;
                        case "field name": c.Answer(200, "x", "Mcp Text", "a"); return;
                        case "body with 204": c.Answer(204, "x"); return;
                        case "too long": c.Answer(200, new string('x', 4 * 1024 * 1024 + 1)); return;
                        case "cancelled":
                            c.Begin(200, Json);
                            c.Send("half of");
                            c.Cancel();
                            return;
                        default: c.Answer(200, "{}"); return;
                    }
                });
                var agent = bridge.Connect();
                var answer = agent.Ask("POST", kind);
                Assert.Equal((502, "application/json"), (answer.Status, answer["Content-Type"]));
                Assert.Contains(kind == "cancelled" ? "could not finish" : "cannot be used", answer.Error);
                Assert.EndsWith("The result of the request is unknown.", answer.Error);
                Assert.Equal(200, agent.Ask("POST", "{}").Status);
                Wait(() => bridge.Host.Status.Answers == 1);
                Assert.Equal((2L, 1L, 2), (bridge.Host.Status.Requests, bridge.Host.Status.Failures, server.Calls.Count));
            }
        }

        /// <summary>What does not follow the contract ends the connection to the MCP server, not the bridge.</summary>
        [Theory]
        [InlineData("second beginning")]
        [InlineData("no beginning")]
        [InlineData("no such call")]
        [InlineData("call of the server")]
        [InlineData("unknown kind")]
        public void AWrongMcpServerIsSentAway(string kind)
        {
            using (var bridge = new LocalBridge())
            {
                SimulatedServer server = null;
                server = bridge.Serve(c =>
                {
                    if (kind == "second beginning")
                        c.Begin(200, Json);
                    if (kind.EndsWith("beginning"))
                        (kind == "no beginning" ? (Action)c.End : () => c.Begin(200, Json))();
                    else
                        server.Send((byte)(kind == "no such call" ? 0x12 : kind == "unknown kind" ? 0x7F : 0x10), kind == "no such call" ? 99u : 1);
                });
                var agent = bridge.Connect();
                Assert.Equal(502, agent.Ask("POST", "{}").Status);
                Assert.True(server.Ended.Wait(20000));
                bridge.WaitForLoss();
                bridge.Serve();
                Assert.Equal(200, agent.Ask("POST", "{}").Status);
            }
        }

        [Fact]
        public void OnlyPermittedFieldsOfTheAnswerArePassedOn()
        {
            using (var bridge = new LocalBridge())
            {
                var server = bridge.Serve(c => c.Answer(429, "{}", "content-type", "application/json", "Set-Cookie", "a=b", "Location", "http://evil", "Transfer-Encoding", "chunked", "Content-Length", "7",
                    "Connection", "close", "Retry-After", "3", "MCP-X", "ä", "WWW-Authenticate", "Basic"));
                // Unknown messages that may be ignored.
                server.Send(0x80, 0, 1, 2, 3);
                server.Send(0xFF, 77);
                var answer = bridge.Connect().Ask("POST", "{}");
                Assert.Equal((429, "{}"), (answer.Status, answer.Text));
                Assert.Equal(new[] { "content-type", "Retry-After", "MCP-X", "Content-Length" }, answer.Fields.Select(f => f.Key));
            }
        }

        /// <summary>SC-003: at most 50 ms more than without the bridge, in 95 % of the cases. The MCP server here needs no time itself.</summary>
        [Fact]
        public void TheBridgeAddsLittleTime()
        {
            using (var bridge = new LocalBridge(new BridgeTimes()))
            {
                bridge.Serve();
                var agent = bridge.Connect();
                agent.Ask("POST", "{}");
                var times = new List<double>();
                for (var i = 0; i < 200; i++)
                {
                    var watch = Stopwatch.StartNew();
                    Assert.Equal(200, agent.Ask("POST", "{\"id\":" + i + "}").Status);
                    times.Add(watch.Elapsed.TotalMilliseconds);
                }

                times.Sort();
                Assert.True(times[189] <= 50, $"95 %: {times[189]:0.0} ms, half: {times[100]:0.0} ms, longest: {times[199]:0.0} ms");
            }
        }
    }
}
