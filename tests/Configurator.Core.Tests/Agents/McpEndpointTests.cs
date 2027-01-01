using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Agents;
using Configurator.Core.Tests.Bridging;
using Xunit;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>The table "MCP" of contracts/mcp-tools.md, over the real port.</summary>
    public class McpEndpointTests
    {
        private const string Info = "{\"name\":\"get_program_info\"}";

        /// <summary>Tools that do what a test tells.</summary>
        private sealed class Slow
        {
            public readonly ManualResetEventSlim Begun = new ManualResetEventSlim();
            public readonly TaskCompletionSource<JsonTree> End = new TaskCompletionSource<JsonTree>();
            public ToolCall Call;

            public LocalAccess Create()
            {
                var parts = LocalAccess.CreateParts();
                parts.MoreTools = new[]
                {
                    new Tool { Name = "wait", Description = "x", IsLong = true, Run = Run },
                    new Tool { Name = "wait_shortly", Description = "x", Run = Run },
                    new Tool { Name = "fail", Description = "x", Run = c => throw new DivideByZeroException("secret detail") }
                };
                return new LocalAccess(parts: parts);
            }

            private async Task<JsonTree> Run(ToolCall call)
            {
                Call = call;
                Begun.Set();
                using (call.Token.Register(() => End.TrySetCanceled()))
                    return await End.Task;
            }
        }

        private static void AssertError(SimulatedAnswer answer, int status, int code, object id)
        {
            Assert.Equal(status, answer.Status);
            var message = SimulatedAgent.Read(answer.Text);
            Assert.Equal("2.0", message["jsonrpc"]);
            Assert.Equal(id != null, message.TryGetValue("id", out var given));
            Assert.Equal(id, given);
            Assert.Equal(code, ((Dictionary<string, object>)message["error"])["code"]);
        }

        [Fact]
        public void BeginsASession()
        {
            using (var access = new LocalAccess())
            using (var agent = new SimulatedMcpAgent(() => access.Connect()))
            {
                var result = agent.Initialize("Claude\r\n\u202eCode");
                Assert.Equal("2025-11-25", result["protocolVersion"]);
                Assert.Equal(new[] { "tools" }, ((Dictionary<string, object>)result["capabilities"]).Keys);
                var server = (Dictionary<string, object>)result["serverInfo"];
                Assert.Equal(("configurator", "1.2.3"), (server["name"], server["version"]));
                Assert.Contains("data", (string)result["instructions"]);
                Assert.Contains("proposed", (string)result["instructions"]);
                var first = agent.Session;
                var present = Assert.Single(access.Status.Agents);
                Assert.Equal(("Claude   Code", "9.9"), (present.Name, present.Version));

                Assert.Equal("2025-06-18", agent.Initialize(version: "2025-06-18")["protocolVersion"]);
                Assert.NotEqual(first, agent.Session);
                Assert.Equal("2025-06-18", agent.Version);
                Assert.Equal(2, access.Status.Agents.Count);
                // One that is not known gets the newest that the program has.
                Assert.Equal("2025-11-25", agent.Initialize(version: "2026-07-28")["protocolVersion"]);
                Assert.Equal("2025-11-25", agent.Initialize(version: "2024-11-05")["protocolVersion"]);
            }
        }

        /// <summary>One that knows the way without sessions tries it first, gets 400 without an error of its version, and falls back.</summary>
        [Fact]
        public void ANewerAgentFallsBack()
        {
            using (var access = new LocalAccess())
            using (var agent = new SimulatedMcpAgent(() => access.Connect()))
            {
                var answer = agent.Http.Ask("POST", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}", "MCP-Protocol-Version: 2026-07-28\r\n");
                Assert.Equal((400, 0), (answer.Status, answer.Body.Length));
                agent.Initialize();
                Assert.False(agent.Call("get_program_info").IsError);
            }
        }

        [Fact]
        public void AnswersEachKindOfMessage()
        {
            using (var access = new LocalAccess())
            using (var agent = access.CreateAgent())
            {
                Assert.Empty(agent.Request("ping"));
                var tool = (Dictionary<string, object>)((IList)agent.Request("tools/list")["tools"])[0];
                Assert.Equal("get_program_info", tool["name"]);
                Assert.Equal("object", ((Dictionary<string, object>)tool["inputSchema"])["type"]);
                Assert.Equal(202, agent.Http.Ask("POST", "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/anything\"}", agent.Fields).Status);
                Assert.Equal(202, agent.Http.Ask("POST", "{\"jsonrpc\":\"2.0\",\"id\":5,\"result\":{}}", agent.Fields).Status);
                AssertError(agent.Http.Ask("POST", "{\"jsonrpc\":\"2.0\",\"id\":\"a\\u0416\",\"method\":\"resources/list\"}", agent.Fields), 200, -32601, "aЖ");
                foreach (var parameters in new[] { "{\"name\":\"no_such_tool\"}", "{}", "{\"name\":5}", "[]", "{\"name\":\"get_program_info\",\"arguments\":[]}" })
                    AssertError(agent.Http.Ask("POST", agent.CreateRequest("tools/call", parameters), agent.Fields), 200, -32602, agent.LastId);
                AssertError(agent.Http.Ask("POST", agent.CreateRequest("tools/call"), agent.Fields), 200, -32602, agent.LastId);
                AssertError(agent.Http.Ask("POST", "{\"jsonrpc\":\"2.0\",\"id\":1000,\"method\":\"initialize\",\"params\":{}}"), 200, -32602, 1000);

                var get = agent.Http.Ask("GET", null, agent.Fields);
                Assert.Equal((405, "POST, DELETE"), (get.Status, get["Allow"]));
                Assert.Equal("1.2.3", agent.Call("get_program_info")["version"]);
            }
        }

        [Fact]
        public void TellsAboutTheProgram()
        {
            using (var access = new LocalAccess(AgentFunctions.Read | AgentFunctions.Search))
            using (var agent = access.CreateAgent())
            {
                var info = agent.Call("get_program_info");
                Assert.Equal("{\"name\":\"Configurator\",\"version\":\"1.2.3\",\"contract\":1,\"permitted\":[\"search\",\"read\"],\"connected\":false}", info.Text);
                Assert.False(agent.WasStream);
                access.Do(() => access.Server.SetFunctions(AgentFunctions.None));
                Assert.Empty(agent.Call("get_program_info").Texts("permitted"));
                var wrong = agent.Call("get_program_info", "{\"x\":1}");
                Assert.Equal(("invalid-argument", "x"), (wrong.Error, wrong["argument"]));
            }
        }

        [Theory]
        [InlineData("", -32700)]
        [InlineData("{", -32700)]
        [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"id\":2,\"method\":\"ping\"}", -32700)]
        [InlineData("[]", -32600)]
        [InlineData("[{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"},{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}]", -32600)]
        [InlineData("5", -32600)]
        [InlineData("{}", -32600)]
        [InlineData("{\"id\":1,\"method\":\"ping\"}", -32600)]
        [InlineData("{\"jsonrpc\":\"1.0\",\"id\":1,\"method\":\"ping\"}", -32600)]
        [InlineData("{\"jsonrpc\":\"2.0\",\"id\":null,\"method\":\"ping\"}", -32600)]
        [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1.5,\"method\":\"ping\"}", -32600)]
        [InlineData("{\"jsonrpc\":\"2.0\",\"id\":{},\"method\":\"ping\"}", -32600)]
        [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":5}", -32600)]
        [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1}", -32600)]
        public void WhatIsNoMessageIsRefused(string body, int code)
        {
            using (var access = new LocalAccess())
            using (var agent = access.CreateAgent())
            {
                AssertError(agent.Http.Ask("POST", body, agent.Fields), 400, code, null);
                var line = access.ReadLog().Single(l => (string)l["kind"] == "request");
                Assert.Equal((Encoding.UTF8.GetByteCount(body), "refused"), (line["length"], line["decision"]));
                Assert.False(line.ContainsKey("arguments"));
                // The next one works.
                Assert.False(agent.Call("get_program_info").IsError);
            }
        }

        [Fact]
        public void DeepAndLongMessagesAreRefused()
        {
            using (var access = new LocalAccess())
            using (var agent = access.CreateAgent())
            {
                foreach (var value in new[] { new string('[', 100000), new string('[', 40) + new string(']', 40), "[" + string.Join(",", Enumerable.Repeat("1", 30000)) + "]" })
                    AssertError(agent.Http.Ask("POST", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\",\"params\":" + value + "}", agent.Fields), 400, -32700, null);
                Assert.False(agent.Call("get_program_info").IsError);
            }
        }

        [Fact]
        public void NothingIsDoneWithoutASession()
        {
            using (var access = new LocalAccess())
            using (var agent = access.CreateAgent())
            {
                var request = agent.CreateRequest("tools/call", Info);
                foreach (var (fields, status) in new[] { ("", 400), ("Mcp-Session-Id: abc\r\n", 404), ("Mcp-Session-Id: " + agent.Session.ToUpperInvariant() + "x\r\n", 404) })
                {
                    Assert.Equal(status, agent.Http.Ask("POST", request, fields).Status);
                    Assert.Equal(status, agent.Http.Ask("POST", "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}", fields).Status);
                    Assert.Equal(status, agent.Http.Ask("DELETE", null, fields).Status);
                }

                Assert.Equal(new[] { "no-session", "unknown-session", "unknown-session" }, access.ReadLog().Where(l => (string)l["kind"] == "request").Select(l => l["reason"]));
                Assert.Equal(200, agent.Http.Ask("DELETE", null, agent.Fields).Status);
                Assert.Equal(404, agent.Http.Ask("POST", request, agent.Fields).Status);
                Assert.Equal(404, agent.Http.Ask("DELETE", null, agent.Fields).Status);
                Assert.Empty(access.Status.Agents);
            }
        }

        [Fact]
        public void ANumberIsUsedOnce()
        {
            using (var access = new LocalAccess())
            using (var agent = access.CreateAgent())
            {
                var request = agent.CreateRequest("tools/call", Info);
                Assert.Equal(200, agent.Http.Ask("POST", request, agent.Fields).Status);
                var id = agent.LastId;
                AssertError(agent.Http.Ask("POST", request, agent.Fields), 200, -32600, id);
                agent.Reconnect();
                AssertError(agent.Http.Ask("POST", request, agent.Fields), 200, -32600, id);
                // As a text it is another one, and in another session too.
                Assert.Equal(200, agent.Http.Ask("POST", request.Replace("\"id\":" + id, "\"id\":\"" + id + "\""), agent.Fields).Status);
                Assert.Equal(new[] { "permitted", "refused", "refused", "permitted" }, access.ReadLog().Where(l => (string)l["kind"] == "request").Select(l => l["decision"]));
                using (var other = access.CreateAgent())
                    Assert.Equal(200, other.Http.Ask("POST", request, other.Fields).Status);
            }
        }

        [Fact]
        public void TheLastNumbersAreRemembered()
        {
            var session = new McpSession("x", 1, null, null, null);
            for (var i = 0; i <= McpSession.MaxIds; i++)
                Assert.True(session.TryUse(i.ToString()));
            Assert.False(session.TryUse("1"));
            Assert.True(session.TryUse("0"));
        }

        /// <summary>The longest silent one goes, but never one that is working.</summary>
        [Fact]
        public void The17thSessionReplacesOne()
        {
            var slow = new Slow();
            using (var access = slow.Create())
            using (var working = access.CreateAgent("working"))
            {
                working.Begin("wait");
                Assert.True(slow.Begun.Wait(20000));
                var agents = Enumerable.Range(0, 15).Select(i => access.CreateAgent("agent " + i)).ToList();
                agents[0].Request("ping");
                using (var last = access.CreateAgent("last"))
                {
                    Assert.Equal(16, access.Status.Agents.Count);
                    Assert.Equal(404, agents[1].Http.Ask("POST", agents[1].CreateRequest("ping"), agents[1].Fields).Status);
                    agents[0].Request("ping");
                    last.Request("ping");
                    Assert.Equal(new[] { "last", "agent 0" }, access.Status.Agents.Take(2).Select(a => a.Name));
                }

                slow.End.SetResult(new JsonTree());
                Assert.False(working.End().IsError);
                agents.ForEach(a => a.Dispose());
            }
        }

        [Fact]
        public void LongToolsGiveSignsOfLife()
        {
            var slow = new Slow();
            using (var access = slow.Create())
            using (var agent = access.CreateAgent())
            {
                agent.Begin("wait", progressToken: "\"p-1\"");
                // The answer begins at once.
                Assert.True(slow.Begun.Wait(20000));
                foreach (var done in new[] { 1, 2, 2, 1, 3 })
                {
                    slow.Call.Report(done, 10);
                    Thread.Sleep(60);
                }

                var work = access.Status.Work;
                Assert.Equal(("Test agent", "wait", 3.0, 10.0), (work.Agent, work.Tool, work.Done, work.Total));
                Thread.Sleep(400);
                slow.End.SetResult(new JsonTree { { "x", "a\nb" } });
                Assert.Equal("a\nb", agent.End()["x"]);
                Assert.True(agent.WasStream);
                var progress = agent.Notifications.Select(n => (Dictionary<string, object>)n["params"]).ToList();
                Assert.All(agent.Notifications, n => Assert.Equal("notifications/progress", n["method"]));
                Assert.All(progress, p => Assert.Equal(("p-1", 10), (p["progressToken"], p["total"])));
                var numbers = progress.Select(p => (int)p["progress"]).ToList();
                Assert.Equal(numbers.Distinct().OrderBy(n => n), numbers);
                Assert.Equal(3, numbers.Last());
                Assert.True(agent.Comments >= 1);
                LocalAccess.Wait(() => access.Status.Work == null);
            }

            Assert.Equal((1, 10), (new McpTimes().Progress.TotalSeconds, new McpTimes().Alive.TotalSeconds));
        }

        [Fact]
        public void WithoutATokenThereAreOnlyComments()
        {
            var slow = new Slow();
            using (var access = slow.Create())
            using (var agent = access.CreateAgent())
            {
                agent.Begin("wait");
                Assert.True(slow.Begun.Wait(20000));
                slow.Call.Report(1, null);
                Thread.Sleep(500);
                slow.End.SetResult(new JsonTree());
                agent.End();
                Assert.Empty(agent.Notifications);
                Assert.True(agent.Comments >= 1);
            }
        }

        [Theory]
        [InlineData("wait")]
        [InlineData("wait_shortly")]
        public void TheAgentCancels(string tool)
        {
            var slow = new Slow();
            using (var access = slow.Create())
            using (var agent = access.CreateAgent())
            {
                var id = agent.Begin(tool);
                Assert.True(slow.Begun.Wait(20000));
                agent.Cancel(id + 1);
                Assert.False(slow.Call.Token.IsCancellationRequested);
                agent.Cancel(id);
                var answer = agent.End();
                Assert.Equal(("cancelled", "agent"), (answer.Error, answer["cause"]));
                Assert.Equal(tool == "wait", agent.WasStream);
            }
        }

        [Theory]
        [InlineData("wait")]
        [InlineData("wait_shortly")]
        public void AnAgentThatGoesAwayCancels(string tool)
        {
            var slow = new Slow();
            using (var access = slow.Create())
            using (var agent = access.CreateAgent())
            {
                agent.Begin(tool);
                Assert.True(slow.Begun.Wait(20000));
                agent.Reconnect();
                Assert.True(slow.Call.Token.WaitHandle.WaitOne(20000));
                Assert.Equal(CancelCause.Agent, slow.Call.Cause);
                // The session goes on, and the log is complete.
                Assert.False(agent.Call("get_program_info").IsError);
                LocalAccess.Wait(() => access.ReadLog().Any(l => (string)l["kind"] == "result" && (bool)l["ok"] == false));
            }
        }

        [Fact]
        public void TheEndOfTheSessionEndsItsWork()
        {
            var slow = new Slow();
            using (var access = slow.Create())
            using (var agent = access.CreateAgent())
            {
                agent.Begin("wait");
                Assert.True(slow.Begun.Wait(20000));
                using (var other = access.Connect())
                    Assert.Equal(200, other.Ask("DELETE", null, agent.Fields).Status);
                Assert.Equal("access", agent.End()["cause"]);
            }
        }

        /// <summary>A mistake of the program is an error of the protocol; what it is stands in the log.</summary>
        [Fact]
        public void AMistakeOfTheProgramIsTold()
        {
            using (var access = new Slow().Create())
            using (var agent = access.CreateAgent())
            {
                AssertError(agent.Http.Ask("POST", agent.CreateRequest("tools/call", "{\"name\":\"fail\"}"), agent.Fields), 200, -32603, agent.LastId);
                var line = access.ReadLog().Last();
                Assert.Equal(("result", false), (line["kind"], line["ok"]));
                Assert.Contains("DivideByZero", access.ReadLogText());
                Assert.False(agent.Call("get_program_info").IsError);
            }
        }
    }
}
