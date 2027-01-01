using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Agents;
using Configurator.Core.Communication;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Bridging;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>The same work directly and through the real bridge (FR-017, SC-008 of specs/008-mcp-server).</summary>
    public class BothWaysTests
    {
        private const string Drive = "\"description\":\"folder:example.drive22\"";
        private const string Settings = ",\"baudRate\":38400,\"frame\":\"8N1\",\"address\":1}";
        private const string OneChange = "{\"changes\":[{\"number\":\"F1.01\",\"value\":\"100\"}],\"reason\":\"Less current\"}";
        private static readonly string FileChange = OneChange.Replace("{\"changes\"", "{\"version\":1,\"changes\"").Replace("100", "55");
        private static readonly DescriptionEntry DriveEntry = OnlineFixtures.Describe(OnlineFixtures.DriveYaml);

        /// <summary>One after the other; "confirm", "refuse", "read only" and "all" are done by the person. Also what is refused.</summary>
        private static readonly (string Tool, string Arguments)[] Steps =
        {
            ("get_program_info", "{}"), ("list_interfaces", "{}"), ("get_connection", "{}"), ("read_parameters", "{\"numbers\":[\"F0.07\"]}"),
            ("search_devices", "{" + Drive + Settings), ("connect_device", "{" + Drive + ",\"adapter\":\"COM7\"" + Settings), ("get_connection", "{}"),
            ("list_parameters", "{}"), ("read_parameters", "{\"group\":\"F0\"}"), ("read_parameters", "{\"numbers\":[\"X9.99\"]}"),
            ("propose_device_changes", OneChange), ("propose_device_changes", OneChange), ("get_proposal", "{\"proposal\":1}"), ("confirm", null),
            ("get_proposal", "{\"proposal\":1}"), ("propose_device_changes", OneChange.Replace("100", "101")), ("withdraw_proposal", "{\"proposal\":2}"),
            ("propose_device_changes", OneChange.Replace("100", "102")), ("refuse", null), ("get_proposal", "{\"proposal\":3}"),
            ("propose_device_changes", OneChange.Replace("\"F1.01\"", "\"F0.02\"")), ("read only", null), ("propose_device_changes", OneChange), ("list_interfaces", "{}"), ("all", null),
            ("disconnect_device", "{}"), ("get_connection", "{}"),
            ("get_open_file", "{}"), ("open", null), ("get_open_file", "{}"), ("list_descriptions", "{}"), ("get_description", "{" + Drive + ",\"lines\":30}"),
            ("read_saved_values", "{\"version\":1,\"numbers\":[\"F1.01\"]}"), ("compare_saved_versions", "{\"first\":1,\"second\":1}"),
            ("connect_device", "{\"description\":\"open-file\",\"adapter\":\"COM7\"" + Settings), ("compare_with_device", "{\"version\":1}"), ("disconnect_device", "{}"),
            ("propose_file_values", FileChange), ("confirm file", null), ("get_proposal", "{\"proposal\":4}"), ("compare_saved_versions", "{\"first\":1,\"second\":2}"),
            ("propose_file_description", "{\"text\":\"format: 1\",\"reason\":\"x\"}"), ("create_file", "{\"name\":\"New one\"," + Drive + ",\"comment\":\"x\"}"), ("create_file", "{\"name\":\"New one\"," + Drive + "}")
        };

        /// <summary>What is different each time: times, places and the kind of the connection.</summary>
        private static string Simplify(string text, LocalAccess access)
        {
            text = text.Replace(access.Settings.Agents.Folder.Replace("\\", "\\\\"), "<folder>");
            text = Regex.Replace(text, "[0-9]{4}-[0-9]{2}-[0-9]{2}([T ][0-9:.]+([+-][0-9:]+|Z)?)?", "<time>");
            text = Regex.Replace(text, "[0-9]{8}-[0-9]{4,6}", "<time>");
            text = Regex.Replace(text, "\"durationMs\":[0-9]+", "\"durationMs\":0");
            // Of files with the time in them.
            text = Regex.Replace(text, "\"length\":[0-9]+,\"sha256\":\"[0-9a-f]+\"", "<content>");
            return Regex.Replace(text, "\"connection\":\"(direct|bridge)\",\"address\":\"[^\"]+\"", "<connection>");
        }

        private static (List<string> Answers, List<string> Log, List<string> Requests, List<string> Writes) Work(bool isThroughBridge)
        {
            var device = DriveFixtures.Create();
            var answers = new List<string>();
            using (var bridge = isThroughBridge ? new LocalBridge() : null)
            using (var access = new LocalAccess(AgentFunctions.All, () => OnlineFixtures.Create(device, true), new[] { DriveEntry }, bridge: bridge))
            {
                using (var agent = access.CreateAgent("Claude Code"))
                {
                    var tools = ((IList)agent.Request("tools/list")["tools"]).Cast<Dictionary<string, object>>().Select(t => (string)t["name"]).ToList();
                    // A new tool needs a step here.
                    Assert.Empty(tools.Except(Steps.Select(s => s.Tool)));
                    answers.Add(string.Join(" ", tools));
                    foreach (var (tool, arguments) in Steps)
                    {
                        if (arguments == null)
                        {
                            Act(access, tool, device);
                            continue;
                        }

                        var answer = agent.Call(tool, arguments);
                        // Not whether it was a stream: that depends on whether the result is there at once.
                        answers.Add(Simplify(tool + " " + answer.IsError + " " + answer.Text, access));
                    }

                    // The head of the answer is the same too, and so is what is no use of a tool.
                    foreach (var (method, body, fields) in new[]
                    {
                        ("POST", "{", agent.Fields), ("POST", "[]", agent.Fields), ("POST", agent.CreateRequest("ping"), agent.Fields), ("POST", agent.CreateRequest("x/y"), agent.Fields),
                        ("POST", agent.CreateRequest("ping"), ""), ("POST", agent.CreateRequest("ping"), "Mcp-Session-Id: x\r\n"),
                        ("POST", agent.CreateRequest("ping"), agent.Fields.Replace("2025-11-25", "1999-01-01")), ("DELETE", "", agent.Fields), ("DELETE", "", agent.Fields)
                    })
                    {
                        var answer = agent.Http.Ask(method, body, fields);
                        answers.Add(answer.Status + " " + string.Join(" ", answer.Fields.Select(f => f.Key + "=" + f.Value).OrderBy(f => f, StringComparer.Ordinal)) + " " + answer.Text);
                    }
                }

                access.Do(() => access.Server.Stop());
                LocalAccess.Wait(() => access.ReadLog().Any(l => (string)l["kind"] == "access" && (string)l["state"] == "off"));
                var log = Simplify(access.ReadLogText(), access).Split('\n').ToList();
                lock (device.Requests)
                    return (answers, log, device.Requests.Select(r => r.ToString()).ToList(), device.Writes.Select(w => w.ToString()).ToList());
            }
        }

        private static void Act(LocalAccess access, string action, SimulatedDevice device)
        {
            if (action == "open")
            {
                lock (device.Requests)
                {
                    var before = device.Requests.ToList();
                    OnlineFixtures.WriteDriveFile(access.GetPath("Drive.dpar"), device);
                    device.Requests.AddRange(before);
                }

                Assert.True(access.Open("Drive.dpar").Succeeded);
                return;
            }

            if (action == "read only" || action == "all")
            {
                access.Do(() => access.Server.SetFunctions(action == "all" ? AgentFunctions.All : AgentFunctions.Read));
                return;
            }

            var proposal = access.Do(() => access.Server.Proposal);
            if (action == "refuse")
            {
                access.Do(() => access.Server.Refuse(proposal));
                return;
            }

            if (action == "confirm file")
            {
                var change = access.Do(() => access.Server.ShowFile(proposal));
                Assert.Equal(FileChangeEnd.Saved, access.Do(() => access.Server.Confirm(proposal, change.Confirm(null))).End);
                return;
            }

            var plan = access.Do(() => access.Server.Show(proposal));
            var outcome = access.Do(() => access.Server.Confirm(proposal, ChangeFixtures.Confirm(plan, new Decisions { IncompleteCopyAccepted = true })));
            Assert.Equal(ChangeEnd.Finished, outcome.Report.End);
        }

        [Fact]
        public async Task AnswersLogAndRequestsToTheDeviceAreTheSame()
        {
            var works = await Task.WhenAll(new[] { false, true }.Select(b => LocalBridge.Run(() => Work(b))));
            var (direct, bridge) = (works[0], works[1]);
            Assert.Equal(direct.Answers, bridge.Answers);
            Assert.Equal(direct.Log, bridge.Log);
            Assert.NotEmpty(direct.Requests);
            Assert.Equal(direct.Requests, bridge.Requests);
            Assert.NotEmpty(direct.Writes);
            Assert.Equal(direct.Writes, bridge.Writes);
        }

        /// <summary>The log tells which way it was.</summary>
        [Fact]
        public void TheLogNamesTheConnection()
        {
            using (var bridge = new LocalBridge())
            using (var access = new LocalAccess(bridge: bridge))
            {
                var line = access.ReadLog().First(l => (string)l["kind"] == "access");
                Assert.Equal(("bridge", "127.0.0.1:" + bridge.Host.OuterPort), (line["connection"], line["address"]));
                Assert.DoesNotContain(bridge.Settings.Key.Text, access.ReadLogText());
            }
        }

        /// <summary>A session belongs to one connection: its proposal ends with it, and the agent learns that it needs a new one.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AProposalEndsWithTheConnectionToTheBridge(bool isShown)
        {
            var device = DriveFixtures.Create();
            using (var bridge = new LocalBridge(hasServerNetwork: true))
            using (var access = new LocalAccess(AgentFunctions.All, () => OnlineFixtures.Create(device, true), new[] { DriveEntry }, bridge: bridge))
            using (var agent = access.CreateAgent())
            {
                Assert.True(access.Do(() => access.Workspace.Connect(OnlineFixtures.Direct(DriveEntry))).Succeeded);
                Assert.Equal("open", agent.Call("propose_device_changes", OneChange)["state"]);
                var proposal = access.Do(() => access.Server.Proposal);
                var plan = isShown ? access.Do(() => access.Server.Show(proposal)) : null;
                bridge.ServerNetwork.Cut();
                LocalAccess.Wait(() => access.Do(() => access.Server.Proposal) == null);
                Assert.Equal((ProposalState.Cancelled, ProposalCause.Session), (proposal.State, proposal.Cause));
                Assert.Empty(access.Status.Agents);
                if (isShown)
                {
                    // Too late for the person too.
                    var outcome = access.Do(() => access.Server.Confirm(proposal, ChangeFixtures.Confirm(plan, new Decisions { IncompleteCopyAccepted = true })));
                    Assert.Equal((null, null), (outcome.Report, outcome.Again));
                }

                // The program calls again by itself.
                LocalAccess.Wait(() => access.Status.Bridge != null && bridge.Host.Status.State == Core.Bridging.BridgeState.Connected);
                Assert.Equal(("Office", null), (access.Status.Bridge.Name, access.Status.Failure));
                Assert.Equal(404, agent.Http.Ask("POST", agent.CreateRequest("tools/call", "{\"name\":\"get_proposal\",\"arguments\":{\"proposal\":1}}"), agent.Fields).Status);
                agent.Initialize();
                Assert.Equal("invalid-argument", agent.Call("get_proposal", "{\"proposal\":1}").Error);
                Assert.Equal("online", agent.Call("get_connection")["state"]);
                Assert.Empty(device.Writes);
                Assert.Equal(new[] { "1 begin", "1 end connection", "2 begin" }, access.ReadLog().Where(l => (string)l["kind"] == "session")
                    .Select(l => l["session"] + " " + l["state"] + (l.TryGetValue("cause", out var cause) ? " " + cause : "")));
            }
        }

        /// <summary>What the person has confirmed is finished.</summary>
        [Fact]
        public async Task AConfirmedWriteGoesOnWithoutTheBridge()
        {
            var device = DriveFixtures.Create();
            using (var bridge = new LocalBridge(hasServerNetwork: true))
            using (var access = new LocalAccess(AgentFunctions.All, () => OnlineFixtures.Create(device, true), new[] { DriveEntry }, bridge: bridge))
            using (var agent = access.CreateAgent())
            {
                Assert.True(access.Do(() => access.Workspace.Connect(OnlineFixtures.Direct(DriveEntry))).Succeeded);
                agent.Call("propose_device_changes", OneChange);
                var proposal = access.Do(() => access.Server.Proposal);
                var plan = access.Do(() => access.Server.Show(proposal));
                var (begun, goOn) = (new ManualResetEventSlim(), new ManualResetEventSlim());
                device.OnRequest = number =>
                {
                    begun.Set();
                    Assert.True(goOn.Wait(TimeSpan.FromSeconds(30)));
                };
                var confirming = Task.Run(() => access.Do(() => access.Server.Confirm(proposal, ChangeFixtures.Confirm(plan, new Decisions { IncompleteCopyAccepted = true }))));
                Assert.True(begun.Wait(20000));
                bridge.ServerNetwork.Cut();
                LocalAccess.Wait(() => access.Status.Agents.Count == 0);
                device.OnRequest = number => { };
                goOn.Set();
                Assert.Equal(ChangeEnd.Finished, (await confirming).Report.End);
                Assert.Equal(ProposalState.Done, proposal.State);
                Assert.Equal("F101", ChangeFixtures.WrittenRegisters(device));
            }
        }

        /// <summary>A reading that is running when the bridge is lost ends as well.</summary>
        [Fact]
        public void WhatIsRunningEndsWithTheConnection()
        {
            var parts = LocalAccess.CreateParts();
            var begun = new ManualResetEventSlim();
            parts.MoreTools = new[]
            {
                new Tool
                {
                    Name = "wait", Description = "x", IsLong = true, Run = async call =>
                    {
                        begun.Set();
                        await Task.Delay(Timeout.Infinite, call.Token);
                        return null;
                    }
                }
            };
            using (var bridge = new LocalBridge(hasServerNetwork: true))
            using (var access = new LocalAccess(parts: parts, bridge: bridge))
            using (var agent = access.CreateAgent())
            {
                agent.Begin("wait");
                Assert.True(begun.Wait(20000));
                Assert.Equal("wait", access.Status.Work.Tool);
                bridge.ServerNetwork.Cut();
                LocalAccess.Wait(() => access.Status.Work == null);
                LocalAccess.Wait(() => access.ReadLogText().Contains("\"cause\":\"access\""));
            }
        }

        [Fact]
        public void TheStateTellsWhyTheBridgeIsNotConnected()
        {
            using (var bridge = new LocalBridge())
            using (var access = new LocalAccess(isStarted: false, bridge: bridge))
            {
                var key = access.Settings.Agents.BridgeKey;
                access.Settings.Agents.BridgeKey = RouterKey.Create();
                access.Do(() =>
                {
                    access.Server.Start();
                    Assert.Equal((AgentConnectionKind.Bridge, null), (access.Server.Status.Kind, access.Server.Status.Failure));
                });
                LocalAccess.Wait(() => access.Status.Failure != null);
                Assert.Equal((AccessState.Waiting, true, AccessFailureKind.WrongKey), (access.Status.State, access.Status.IsCalling, access.Status.Failure.Kind));
                access.Do(() => access.Server.Stop());
                Assert.Equal((AccessState.Off, false, null), (access.Status.State, access.Status.IsCalling, access.Status.Failure));

                // Several times, each with the connection of the one before still ending.
                access.Settings.Agents.BridgeKey = key;
                for (var i = 0; i < 3; i++)
                {
                    access.Start();
                    access.Do(() => access.Server.Stop());
                }

                access.Start();
                Assert.Equal("Office", access.Status.Bridge.Name);

                // The key of agents at the direct port has nothing to do with this connection.
                using (var agent = access.CreateAgent())
                {
                    access.Do(() => access.Server.ReplaceToken());
                    Assert.False(agent.Call("get_program_info").IsError);
                }
            }
        }

        [Fact]
        public void WithoutAddressOrKeyNothingBegins()
        {
            using (var bridge = new LocalBridge())
            using (var access = new LocalAccess(isStarted: false, bridge: bridge))
            {
                access.Settings.Agents.BridgeKey = null;
                Assert.Throws<InvalidOperationException>(() => access.Do(() => access.Server.Start()));
                (access.Settings.Agents.BridgeKey, access.Settings.Agents.BridgeHost) = (bridge.Settings.Key, null);
                Assert.Throws<InvalidOperationException>(() => access.Do(() => access.Server.Start()));
                Assert.Equal(AccessState.Off, access.Status.State);
            }
        }
    }
}
