using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Agents;
using Configurator.Core.Bridging;
using Xunit;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>What the log tells about whole runs (contracts/agent-log.md, FR-041, FR-043, FR-045, SC-006).</summary>
    public class LoggedRunTests
    {
        private static readonly string WrongToken = AgentToken.Create().Text;

        /// <summary>The fields of a line in one text, without its time.</summary>
        private static string Describe(Dictionary<string, object> line, params string[] without) => string.Join(" ", line.Where(f => f.Key != "time" && !without.Contains(f.Key))
            .Select(f => f.Key == "kind" ? f.Value : f.Key + "=" + (f.Value is IList list ? string.Join("+", list.Cast<object>()) : f.Value)));

        private static List<Dictionary<string, object>> Lines(LocalAccess access, params string[] kinds) => access.ReadLog().Where(l => kinds.Contains((string)l["kind"])).ToList();

        /// <summary>It goes on until it is cancelled.</summary>
        private static Tool CreateWaiting(ManualResetEventSlim begun, Func<ToolCall, Task> wait = null) => new Tool
        {
            Name = "wait", Description = "x", IsLong = true, Run = async call =>
            {
                begun.Set();
                await (wait?.Invoke(call) ?? Task.Delay(Timeout.Infinite, call.Token));
                return new JsonTree();
            }
        };

        private static void AskWrongly(LocalAccess access, string fields = "", string token = null)
        {
            using (var agent = access.Connect(token))
                Assert.NotEqual(200, agent.Ask("POST", "{}", fields).Status);
        }

        [Fact]
        public void AKnownSeriesHasOneRequestWithTheRightDecisionForEach()
        {
            using (var access = new LocalAccess(AgentFunctions.Interfaces))
            using (var agent = access.CreateAgent())
            {
                Assert.False(agent.Call("get_program_info").IsError);
                Assert.False(agent.Call("list_interfaces").IsError);
                Assert.Equal("not-permitted", agent.Call("get_connection").Error);
                Assert.Equal("invalid-argument", agent.Call("list_interfaces", "{\"x\":1}").Error);
                // These have no line of their own.
                agent.Request("ping");
                agent.Request("tools/list");
                var call = "{\"name\":\"get_program_info\",\"arguments\":{}}";
                string Ask(string body, string fields = null) => agent.Http.Ask("POST", body, fields ?? agent.Fields).Text;
                Assert.Contains("error", Ask(agent.CreateRequest("tools/call", "{\"name\":\"no_such_tool\"}")));
                var twice = agent.CreateRequest("tools/call", call);
                Assert.Contains("result", Ask(twice));
                Assert.Contains("error", Ask(twice));
                Ask("{");
                Ask("[]");
                Ask(agent.CreateRequest("tools/call", call), "");
                Ask(agent.CreateRequest("tools/call", call), "Mcp-Session-Id: x\r\n");
                Assert.False(agent.Call("get_program_info").IsError);

                var requests = Lines(access, "request");
                Assert.Equal(new[]
                {
                    "session=1 tool=get_program_info decision=permitted",
                    "session=1 tool=list_interfaces decision=permitted",
                    "session=1 tool=get_connection decision=refused reason=not-permitted",
                    "session=1 tool=list_interfaces decision=refused reason=invalid-argument",
                    "session=1 decision=refused reason=unknown-tool",
                    "session=1 tool=get_program_info decision=permitted",
                    "session=1 tool=get_program_info decision=refused reason=repeated",
                    "session=1 decision=refused reason=not-json",
                    "session=1 decision=refused reason=not-a-request",
                    "decision=refused reason=no-session",
                    "decision=refused reason=unknown-session",
                    "session=1 tool=get_program_info decision=permitted"
                }, requests.Select(r => Describe(r, "kind", "request", "arguments", "length")));
                Assert.Equal(Enumerable.Range(1, requests.Count).Cast<object>(), requests.Select(r => r["request"]));

                // Each has exactly one result, later than itself.
                var lines = Lines(access, "request", "result");
                foreach (var request in requests)
                {
                    var result = Assert.Single(lines, l => (string)l["kind"] == "result" && l["request"].Equals(request["request"]));
                    Assert.True(lines.IndexOf(result) > lines.IndexOf(request));
                    Assert.Equal((string)request["decision"] == "permitted", result["ok"]);
                }
            }
        }

        /// <summary>The file as it is while the tool works is what an end by force leaves behind.</summary>
        [Fact]
        public void AnInterruptedRequestCanBeRecognised()
        {
            var parts = LocalAccess.CreateParts();
            var begun = new ManualResetEventSlim();
            parts.MoreTools = new[] { CreateWaiting(begun) };
            using (var access = new LocalAccess(parts: parts))
            using (var agent = access.CreateAgent())
            {
                Assert.False(agent.Call("get_program_info").IsError);
                var id = agent.Begin("wait");
                Assert.True(begun.Wait(20000));
                var left = access.ReadLog();
                Assert.Equal("start", left[0]["kind"]);
                var open = Assert.Single(left, l => (string)l["kind"] == "request" && !left.Any(r => (string)r["kind"] == "result" && r["request"].Equals(l["request"])));
                Assert.Equal(("wait", "permitted", 2), (open["tool"], open["decision"], open["request"]));
                Assert.DoesNotContain(left, l => (string)l["kind"] == "access" && (string)l["state"] == "off");

                agent.Cancel(id);
                Assert.Equal("cancelled", agent.End().Error);
                var end = Assert.Single(Lines(access, "result"), l => l["request"].Equals(2));
                Assert.Equal((false, "agent"), (end["ok"], ((Dictionary<string, object>)end["answer"])["cause"]));
            }
        }

        [Fact]
        public void RefusedCallersAreCounted()
        {
            var parts = LocalAccess.CreateParts();
            parts.RefusedEvery = TimeSpan.FromHours(1);
            using (var access = new LocalAccess(parts: parts))
            {
                for (var i = 0; i < 5; i++)
                    AskWrongly(access, token: WrongToken);
                for (var i = 0; i < 3; i++)
                    AskWrongly(access, "Origin: http://evil\r\n");
                using (var agent = access.CreateAgent())
                    Assert.False(agent.Call("get_program_info").IsError);
                using (var client = new TcpClient("127.0.0.1", access.Settings.Agents.Port))
                {
                    client.Client.Send(new byte[] { 71, 69, 84, 32, 47, 13, 10, 13, 10 });
                    LocalAccess.Wait(() => Lines(access, "refused").Count == 3);
                }

                string[] first = { "refused cause=token address=127.0.0.1 count=1", "refused cause=web-page address=127.0.0.1 count=1", "refused cause=protection address=127.0.0.1 count=1" };
                Assert.Equal(first, Lines(access, "refused").Select(l => Describe(l)));
                Assert.Single(Lines(access, "request"));

                // The rest is not lost, although the hour is not over.
                access.Do(() => access.Server.Stop());
                LocalAccess.Wait(() => Lines(access, "access").Count == 2);
                Assert.Equal(first.Concat(new[] { "refused cause=token address=127.0.0.1 count=4", "refused cause=web-page address=127.0.0.1 count=2" }).OrderBy(t => t, StringComparer.Ordinal),
                    Lines(access, "refused").Select(l => Describe(l)).OrderBy(t => t, StringComparer.Ordinal));
                Assert.Equal("off", access.ReadLog().Last()["state"]);
                Assert.DoesNotContain(WrongToken, access.ReadLogText());
            }
        }

        [Fact]
        public void RefusedCallersAreWrittenOnceInATime()
        {
            var parts = LocalAccess.CreateParts();
            parts.RefusedEvery = TimeSpan.FromSeconds(1);
            using (var access = new LocalAccess(parts: parts))
            {
                for (var i = 0; i < 12; i++)
                    AskWrongly(access, token: WrongToken);
                // The last ones too, without another caller.
                LocalAccess.Wait(() => Lines(access, "refused").Sum(l => (int)l["count"]) == 12);
                var lines = Lines(access, "refused");
                Assert.InRange(lines.Count, 2, 11);
                var times = lines.Select(l => DateTimeOffset.Parse((string)l["time"], System.Globalization.CultureInfo.InvariantCulture)).ToList();
                Assert.All(times.Zip(times.Skip(1), (a, b) => b - a), t => Assert.True(t > TimeSpan.FromSeconds(0.9), t.ToString()));
            }
        }

        [Fact]
        public void EveryChangeOfTheFunctionsIsWrittenBeforeItsEffect()
        {
            using (var access = new LocalAccess(AgentFunctions.Interfaces))
            using (var agent = access.CreateAgent())
            {
                Assert.False(agent.Call("list_interfaces").IsError);
                access.Do(() => access.Server.SetFunctions(AgentFunctions.Files | AgentFunctions.Read));
                Assert.True(agent.Call("list_interfaces").IsError);
                access.Do(() => access.Server.SetFunctions(AgentFunctions.Files | AgentFunctions.Read));
                access.Do(() => access.Server.SetFunctions(AgentFunctions.None));
                Assert.True(agent.Call("get_connection").IsError);
                Assert.Equal(new[]
                {
                    $"access state=on connection=direct address=127.0.0.1:{access.Settings.Agents.Port} functions=interfaces",
                    "request tool=list_interfaces decision=permitted",
                    "functions functions=files+read",
                    "request tool=list_interfaces decision=refused reason=not-permitted",
                    "functions functions=",
                    "request tool=get_connection decision=refused reason=not-permitted"
                }, Lines(access, "access", "functions", "request").Select(l => Describe(l, "request", "session", "arguments")));
            }
        }

        /// <summary>The numbers begin again with each start, also within one file.</summary>
        [Fact]
        public void SessionsAndStartsAreSeparated()
        {
            using (var access = new LocalAccess())
            {
                using (var first = access.CreateAgent("First"))
                using (var second = access.CreateAgent("Second"))
                {
                    Assert.False(second.Call("get_program_info").IsError);
                    Assert.Equal(200, first.Http.Ask("DELETE", null, first.Fields).Status);
                    access.Do(() => access.Server.ReplaceToken());
                }

                using (var third = access.CreateAgent("Third"))
                {
                    Assert.False(third.Call("get_program_info").IsError);
                    access.Do(() => access.Server.Stop());
                }

                access.Start();
                using (var fourth = access.CreateAgent("Fourth"))
                    Assert.False(fourth.Call("get_program_info").IsError);
                access.Do(() => access.Server.Dispose());

                Assert.Equal(new[]
                {
                    "access state=on",
                    "session session=1 state=begin agent=First version=9.9",
                    "session session=2 state=begin agent=Second version=9.9",
                    "request request=1 session=2",
                    "session session=1 state=end cause=agent",
                    "session session=2 state=end cause=token",
                    "session session=3 state=begin agent=Third version=9.9",
                    "request request=2 session=3",
                    "session session=3 state=end cause=access",
                    "access state=off cause=person",
                    "access state=on",
                    "session session=1 state=begin agent=Fourth version=9.9",
                    "request request=1 session=1",
                    "session session=1 state=end cause=access",
                    "access state=off cause=program"
                }, Lines(access, "access", "session", "request").Select(l => Describe(l, "connection", "address", "functions", "tool", "arguments", "decision")));
                Assert.Single(Directory.GetFiles(access.LogFolder));
            }
        }

        [Fact]
        public void ASessionThatHadToGiveWayIsWritten()
        {
            using (var access = new LocalAccess())
            using (var agent = access.CreateAgent())
            {
                for (var i = 0; i < McpEndpoint.MaxSessions; i++)
                    agent.Initialize();
                Assert.Equal("session session=1 state=end cause=too-many", Describe(Assert.Single(Lines(access, "session"), l => (string)l["state"] == "end")));
            }
        }

        /// <summary>FR-043: reading goes on, but nothing can be changed.</summary>
        [Fact]
        public void WithoutALogChangesAreRefused()
        {
            var parts = LocalAccess.CreateParts();
            var changes = 0;
            parts.MoreTools = new[] { new Tool { Name = "change", Description = "x", IsReadOnly = false, Run = call => Task.FromResult(new JsonTree { { "changes", ++changes } }) } };
            using (var access = new LocalAccess(isStarted: false, parts: parts))
            {
                File.WriteAllText(access.LogFolder, "a file");
                access.Start();
                // Known before an agent comes.
                LocalAccess.Wait(() => !access.Status.IsLogWorking);
                using (var agent = access.CreateAgent())
                {
                    Assert.False(agent.Call("get_program_info").IsError);
                    Assert.Equal("no-log", agent.Call("change").Error);
                    Assert.Equal(0, changes);
                    access.Do(() => access.Server.SetFunctions(AgentFunctions.Read));

                    File.Delete(access.LogFolder);
                    Assert.False(agent.Call("change").IsError);
                    Assert.Equal(1, changes);
                    Assert.True(access.Status.IsLogWorking);
                    // The start is made up for, with what is permitted now.
                    Assert.Equal(new[] { "start", "access", "request", "result" }, access.ReadLog().Select(l => l["kind"]));
                    Assert.Equal("read", Assert.Single((IList)access.ReadLog()[1]["functions"]));
                }
            }
        }

        /// <summary>A change that could not be written is not lost either.</summary>
        [Fact]
        public void AChangeOfTheFunctionsIsMadeUpFor()
        {
            var folder = Path.Combine(Path.GetTempPath(), "configurator-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                var isBroken = false;
                using (var log = new AgentLog(folder, "x", () => DateTimeOffset.Now, () => new string[0]))
                {
                    log.Open = path => isBroken ? throw new IOException() : new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
                    log.MaxFile = 1;
                    var tools = new ToolCatalog(new Tool[0], log, AgentFunctions.None, "direct", "a:1");
                    tools.NoteOn();
                    isBroken = true;
                    tools.Functions = AgentFunctions.Read;
                    tools.Functions = AgentFunctions.Files;
                    Assert.False(log.IsWorking);
                    isBroken = false;
                    tools.NoteRefused(null, null, "no-session", 1);
                }

                Assert.Equal(new[] { "access", "functions", "request", "result" },
                    Directory.GetFiles(folder).OrderBy(f => f, StringComparer.Ordinal).SelectMany(AgentLogTests.Read).Select(l => (string)l["kind"]).Where(k => k != "start"));
                Assert.Contains("\"functions\":[\"files\"]", string.Concat(Directory.GetFiles(folder).Select(File.ReadAllText)));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void AStartThatFailedHasNoLine()
        {
            using (var access = new LocalAccess(isStarted: false))
            {
                var other = new TcpListener(IPAddress.Loopback, access.Settings.Agents.Port) { ExclusiveAddressUse = true };
                other.Start();
                try
                {
                    access.Do(() => access.Server.Start());
                    LocalAccess.Wait(() => access.Status.State == AccessState.Off);
                    access.Do(() => access.Server.Dispose());
                    Assert.Empty(access.ReadLog());
                }
                finally
                {
                    other.Stop();
                }
            }
        }

        /// <summary>The program ends without waiting long, and its last line is there, also if a tool needs the thread of the window that ends.</summary>
        [Fact]
        public void TheEndOfTheProgramIsWritten()
        {
            var parts = LocalAccess.CreateParts();
            var begun = new ManualResetEventSlim();
            var end = new TaskCompletionSource<bool>();
            parts.MoreTools = new[] { CreateWaiting(begun, call => end.Task) };
            using (var access = new LocalAccess(parts: parts))
            using (var agent = access.CreateAgent())
            {
                agent.Begin("wait");
                Assert.True(begun.Wait(20000));
                try
                {
                    var watch = Stopwatch.StartNew();
                    access.Do(() => access.Server.Dispose());
                    Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
                    Assert.Equal("access state=off cause=program", Describe(access.ReadLog().Last()));
                    Assert.Empty(Lines(access, "result"));
                }
                finally
                {
                    end.SetResult(true);
                }
            }
        }

        /// <summary>FR-045.</summary>
        [Fact]
        public void TheLogIsNotOfferedToAgents()
        {
            using (var access = new LocalAccess(AgentFunctions.All))
            using (var agent = access.CreateAgent())
            {
                var texts = new[]
                {
                    agent.Http.Ask("POST", agent.CreateRequest("tools/list"), agent.Fields).Text, agent.Call("get_program_info").Text, agent.Call("list_interfaces").Text,
                    agent.Call("get_connection").Text, agent.Call("read_parameters", "{\"numbers\":[\"1\"]}").Text
                };
                Assert.All(texts, t => Assert.DoesNotMatch("(?i)agent-log|\\blogs?\\b|jsonl", t));
            }
        }
    }
}
