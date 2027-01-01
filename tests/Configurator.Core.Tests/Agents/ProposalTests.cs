using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Agents;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>
    /// Changes that an agent proposes and only a person can confirm (data-model.md, "Proposal", of specs/008-mcp-server; FR-024 to FR-034, SC-002, SC-010).
    /// </summary>
    public class ProposalTests
    {
        private const string OneChange = "{\"changes\":[{\"number\":\"F1.01\",\"value\":\"100\"}],\"reason\":\"Less current\"}";
        private static readonly DescriptionEntry DriveEntry = OnlineFixtures.Describe(OnlineFixtures.DriveYaml);

        private readonly SimulatedDevice _device = DriveFixtures.Create();

        /// <summary>Of proposals; that of the device is another one.</summary>
        private readonly VirtualClock _clock = new VirtualClock();

        private AgentAccessParts CreateParts()
        {
            var parts = LocalAccess.CreateParts();
            (parts.Clock, parts.ProposalTimes.Check) = (_clock, TimeSpan.FromMilliseconds(10));
            return parts;
        }

        /// <summary>The person has connected the device.</summary>
        private LocalAccess Create(AgentAccessParts parts = null, DescriptionEntry entry = null, string file = null)
        {
            var access = new LocalAccess(AgentFunctions.All, () => OnlineFixtures.Create(_device, true), new[] { DriveEntry }, parts: parts ?? CreateParts());
            if (file != null)
                Assert.True(access.Do(() => access.Workspace.Open(file)).Succeeded);
            Assert.True(access.Do(() => access.Workspace.Connect(OnlineFixtures.Direct(entry ?? (file == null ? DriveEntry : access.Workspace.GetPresentEntry())))).Succeeded);
            return access;
        }

        private static string Changes(params (string Number, string Value)[] changes) => "{\"changes\":[" + string.Join(",", changes.Select(c =>
            "{\"number\":\"" + c.Number + "\"," + (c.Value.StartsWith("raw:") ? "\"raw\":" + c.Value.Substring(4) : "\"value\":\"" + c.Value + "\"") + "}")) + "],\"reason\":\"x\"}";

        private static string Number(int proposal, int? wait = null) => "{\"proposal\":" + proposal + (wait == null ? "" : ",\"waitSeconds\":" + wait) + "}";
        private static ToolAnswer Get(SimulatedMcpAgent agent, int proposal = 1) => agent.Call("get_proposal", Number(proposal));

        private static ChangePlan Show(LocalAccess access) => access.Do(() => access.Server.Show(access.Server.Proposal));

        private static Confirmation Agree(ChangePlan plan, params string[] include) => ChangeFixtures.Confirm(ChangePlanner.WithIncluded(plan, include.Select(ArchiveFixtures.Key)),
            new Decisions { IncompleteCopyAccepted = true });

        private static ProposalOutcome Confirm(LocalAccess access, ChangePlan plan, params string[] include)
        {
            var proposal = access.Do(() => access.Server.Proposal);
            return access.Do(() => access.Server.Confirm(proposal, Agree(plan, include)));
        }

        /// <summary>"F1.01=written" for each result.</summary>
        private static string Results(ToolAnswer answer) => string.Join(" ", answer.List("results").Select(r => r["number"] + "=" + r["result"]));

        private static string[] States(LocalAccess access) => access.ReadLog().Where(l => (string)l["kind"] == "proposal")
            .Select(l => l["proposal"] + " " + l["state"] + (l.TryGetValue("cause", out var cause) ? " " + cause : "")).ToArray();

        [Fact]
        public void WhatThePersonConfirmsIsSavedWrittenAndTold()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent("Claude Code"))
            {
                var open = agent.Call("propose_device_changes", "{\"changes\":[{\"number\":\"F1.01\",\"value\":\"100\"},{\"number\":\"F1.02\",\"raw\":-5}],\"reason\":\"Less\\ncurrent\"}");
                Assert.Equal((1, "open", null), (open["proposal"], open["state"], open["needsChoice"]));
                Assert.Equal(_clock.Now.AddMinutes(10).ToString("yyyy-MM-dd'T'HH:mm:sszzz"), open["expires"]);
                var proposal = access.Do(() => access.Server.Proposal);
                Assert.Equal((1, "Claude Code", "Less\ncurrent", 2, ProposalState.Open), (proposal.Number, proposal.Agent, proposal.Reason, proposal.ChangeCount, proposal.State));

                var plan = Show(access);
                Assert.Equal("shown", Get(agent)["state"]);
                Assert.Equal("F1.01 F1.02", ChangeFixtures.Keys(plan.Writes));
                Assert.Empty(_device.Writes);
                Assert.True(proposal.Target.IsNewFile);
                Assert.Equal(access.Settings.Agents.Folder, Path.GetDirectoryName(proposal.Target.Path));

                var outcome = Confirm(access, plan);
                Assert.Equal((ChangeEnd.Finished, null), (outcome.Report.End, outcome.Again));
                Assert.Equal("F101 F102", ChangeFixtures.WrittenRegisters(_device));
                Assert.Null(access.Do(() => access.Server.Proposal));
                var done = Get(agent);
                Assert.Equal(("done", "F1.01=written F1.02=written", true), (done["state"], Results(done), done["restartNeeded"]));
                Assert.Equal((100, "100 %"), (((Dictionary<string, object>)done.List("results")[0]["present"])["raw"], ((Dictionary<string, object>)done.List("results")[0]["present"])["value"]));
                var backup = (Dictionary<string, object>)done["backup"];
                Assert.Equal((proposal.Target.Path, 1), (backup["file"], backup["version"]));
                var saved = ParameterArchive.Open((string)backup["file"]).Value.Versions.Single();
                Assert.Equal(("Claude Code", 879L), (saved.Agent, saved.Find(ArchiveFixtures.Key("F1.01")).Integer));
                // The window has no file, and gets none by this. The new values are not in any file.
                Assert.Null(access.Do(() => access.Workspace.File));
                Assert.Equal(PendingLoss.ChangedInDevice, access.Do(() => access.Workspace.PendingLoss));

                var lines = access.ReadLog().Where(l => new[] { "proposal", "backup", "write" }.Contains((string)l["kind"])).ToList();
                Assert.Equal(new[] { "proposal open", "proposal shown", "proposal confirmed", "backup True", "write F1.01 written", "write F1.02 written", "proposal done" },
                    lines.Select(l => l["kind"] + " " + ((string)l["kind"] == "proposal" ? l["state"] : (string)l["kind"] == "backup" ? l["ok"] : l["number"] + " " + l["result"])));
                Assert.Equal((879, 100, 100), (Raw("before"), Raw("new"), Raw("present")));
                object Raw(string name) => ((Dictionary<string, object>)lines[4][name])["raw"];
            }
        }

        [Fact]
        public void TheCopyGoesIntoTheOpenFileOfThisDevice()
        {
            var path = Path.Combine(Path.GetTempPath(), "configurator-tests-" + Guid.NewGuid().ToString("N") + ".dpar");
            try
            {
                OnlineFixtures.WriteDriveFile(path, _device);
                using (var access = Create(file: path))
                using (var agent = access.CreateAgent())
                {
                    agent.Call("propose_device_changes", OneChange);
                    Assert.Equal(ChangeEnd.Finished, Confirm(access, Show(access)).Report.End);
                    var backup = (Dictionary<string, object>)Get(agent)["backup"];
                    Assert.Equal((path, 2), (backup["file"], backup["version"]));
                    Assert.Equal((2, 1), access.Do(() => (access.Workspace.File.Versions.Count, access.Workspace.Version.Number)));
                    // Nobody has agreed to keep the secret value (FR-033).
                    var saved = ParameterArchive.Open(path).Value.Versions[1];
                    Assert.Equal((null, UnreadReason.Secret), (saved.Find(ArchiveFixtures.Key("F0.21")), saved.Unread[ArchiveFixtures.Key("F0.21")]));

                    // Values that are not saved: the open file stays as it is.
                    access.Do(() => access.Workspace.Load("1"));
                    agent.Call("propose_device_changes", Changes(("F1.01", "101")));
                    Assert.Equal(ChangeEnd.Finished, Confirm(access, Show(access)).Report.End);
                    Assert.Equal(access.Settings.Agents.Folder, Path.GetDirectoryName((string)((Dictionary<string, object>)Get(agent, 2)["backup"])["file"]));
                    Assert.Equal(2, ParameterArchive.Open(path).Value.Versions.Count);
                    Assert.NotNull(access.Do(() => access.Workspace.Loaded));
                }

                // The same with an edit that is not saved, made before the device was connected.
                using (var access = new LocalAccess(AgentFunctions.All, () => OnlineFixtures.Create(_device, true), parts: CreateParts()))
                using (var agent = access.CreateAgent())
                {
                    Assert.True(access.Do(() => access.Workspace.Open(path)).Succeeded);
                    access.Do(() => access.Workspace.SetValue(OnlineFixtures.Find(access.Workspace, "F1.02"), "7"));
                    Assert.Equal(1, access.Do(() => access.Workspace.EditCount));
                    Assert.True(access.Do(() => access.Workspace.Connect(OnlineFixtures.Direct(access.Workspace.GetPresentEntry()))).Succeeded);
                    agent.Call("propose_device_changes", Changes(("F1.01", "103")));
                    Show(access);
                    Assert.Equal(access.Settings.Agents.Folder, Path.GetDirectoryName(access.Do(() => access.Server.Proposal.Target.Path)));
                }

                // The file of another device.
                DriveFixtures.SetText(_device, "F0.02", "OTHER");
                using (var access = Create(file: path))
                using (var agent = access.CreateAgent())
                {
                    agent.Call("propose_device_changes", Changes(("F1.01", "102")));
                    Show(access);
                    Assert.Contains("OTHER", Path.GetFileName(access.Do(() => access.Server.Proposal.Target.Path)));
                }
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>Written, not written and unknown are told apart (FR-029).</summary>
        [Theory]
        [InlineData("refused", "F1.01=not-written F1.02=not-written")]
        [InlineData("other", "F1.01=different F1.02=not-written")]
        [InlineData("silent", "F1.01=unknown F1.02=not-written")]
        [InlineData("second", "F1.01=written F1.02=not-written")]
        [InlineData("lost", "F1.01=unknown F1.02=not-written")]
        public void EveryResultIsTold(string way, string expected)
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                agent.Call("propose_device_changes", Changes(("F1.01", "100"), ("F1.02", "5")));
                var plan = Show(access);
                if (way == "silent")
                    _device.GetFault = (n, r) => r.IsWrite || _device.Writes.Any() ? Fault.Silent : null;
                else if (way == "lost")
                    _device.OnWrite = (register, value) =>
                    {
                        _device.RemovedAfter = _device.Requests.Count + 1;
                        return value;
                    };
                else
                    _device.OnWrite = (register, value) => way == "other" ? (ushort)7 : way == "refused" || register == 0xF102 ? (ushort?)null : value;
                Confirm(access, plan);
                var answer = Get(agent);
                Assert.Equal(("done", expected), (answer["state"], Results(answer)));
                Assert.All(answer.List("results").Where(r => (string)r["result"] != "written"), r => Assert.NotEmpty((string)r["cause"]));
                if (way == "other")
                    Assert.Equal(7, ((Dictionary<string, object>)answer.List("results")[0]["present"])["raw"]);
                Assert.All(_device.Writes.GroupBy(w => w.Register), g => Assert.Single(g));
            }
        }

        [Fact]
        public void AChangeThatCannotBeReadBackIsTold()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                Assert.Equal(new[] { "F0.23" }, agent.Call("propose_device_changes", Changes(("F0.23", "4"))).Texts("needsChoice"));
                var plan = Show(access);
                _device.GetFault = (n, r) =>
                {
                    if (r.IsWrite)
                        _device.Connection = new ModbusRtuConnection(9600, new SerialFrame('N', 1), 1);
                    return null;
                };
                Confirm(access, plan, "F0.23");
                Assert.Equal(("done", "F0.23=not-verified"), (Get(agent)["state"], Results(Get(agent))));
            }
        }

        /// <summary>Naming a marked parameter is not choosing it (R-7).</summary>
        [Fact]
        public void WhatThePersonDoesNotChooseIsNotWritten()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                Assert.Equal(new[] { "F0.20", "F0.22" }, agent.Call("propose_device_changes", Changes(("F1.01", "100"), ("F0.20", "1"), ("F0.22", "2"), ("F0.07", "50.00"))).Texts("needsChoice"));
                var plan = Show(access);
                Assert.Equal("F1.01", ChangeFixtures.Keys(plan.Writes));
                Confirm(access, plan, "F0.22");
                var answer = Get(agent);
                Assert.Equal("F0.07=not-written F0.20=not-written F0.22=written F1.01=written", Results(answer));
                Assert.Equal(new[] { "The device already had this value.", "The person has not chosen this parameter." }, answer.List("results").Take(2).Select(r => r["cause"]));
                Assert.Equal("F101 F01C", ChangeFixtures.WrittenRegisters(_device));
            }
        }

        /// <summary>All reasons at once, and the person is not disturbed.</summary>
        [Fact]
        public void WhatIsNotPossibleIsRefusedWithoutAskingThePerson()
        {
            DriveFixtures.Set(_device, "U0.00", 1);
            _device.Registers.Remove(ChangeFixtures.Register("F1.07"));
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                var answer = agent.Call("propose_device_changes", Changes(("F7.77", "123456"), ("U0.01", "1"), ("F0.00", "23"), ("F0.21", "4711"), ("F1.01", "100"), ("F1.03", "20"),
                    ("F1.04", "5"), ("F1.07", "4"), ("F1.02", "much"), ("F1.06", "raw:\"x\""), ("F0.12", "0.3")));
                Assert.Equal("refused-proposal", answer.Error);
                Assert.Equal(new[]
                {
                    "F0.00 read-only", "F0.12 invalid-value", "F0.21 secret", "F1.02 invalid-value", "F1.03 invalid-value", "F1.04 condition-not-met", "F1.06 invalid-value", "F1.07 present-value-unknown",
                    "F7.77 unknown-item", "U0.01 volatile"
                }, answer.List("reasons").Select(r => r["number"] + " " + r["reason"]).OrderBy(r => r, StringComparer.Ordinal));
                Assert.All(answer.List("reasons"), r => Assert.NotEmpty((string)r["message"]));
                var step = answer.List("reasons").Single(r => (string)r["number"] == "F0.12");
                Assert.Equal(("0.00 Hz", "0.50 Hz"), (step["below"], step["above"]));
                Assert.Null(access.Do(() => access.Server.Proposal));
                Assert.Empty(States(access));

                Assert.Equal("nothing-to-write", agent.Call("propose_device_changes", Changes(("F0.07", "50"))).List("reasons").Single()["reason"]);
                foreach (var wrong in new[]
                         {
                             "{\"changes\":[],\"reason\":\"x\"}", "{\"changes\":[{\"number\":\"F1.01\",\"value\":\"1\"}]}", "{\"changes\":[{\"number\":\"F1.01\"}],\"reason\":\"x\"}",
                             "{\"changes\":[{\"number\":\"F1.01\",\"value\":\"1\",\"raw\":1}],\"reason\":\"x\"}", "{\"changes\":[{\"number\":\"F1.01\",\"value\":\"1\",\"force\":true}],\"reason\":\"x\"}",
                             "{\"changes\":[\"F1.01\"],\"reason\":\"x\"}", Changes(("F1.01", "1"), ("F1.01", "2")), "{\"changes\":[{\"number\":\"F1.01\",\"value\":\"1\"}],\"reason\":\"" + new string('x', 2001) + "\"}",
                             Changes(Enumerable.Range(0, 201).Select(i => ("X" + i, "1")).ToArray())
                         })
                    Assert.Equal("invalid-argument", agent.Call("propose_device_changes", wrong).Error);
                // The device does not fit its description any more, for example because it was exchanged.
                DriveFixtures.Set(_device, "F0.00", 23);
                Assert.Equal("identity-mismatch", agent.Call("propose_device_changes", OneChange).List("reasons").Single()["reason"]);
                Assert.Empty(_device.Writes);
                // Neither the value of a secret parameter nor of one that does not exist is in the log.
                Assert.DoesNotContain("4711", access.ReadLogText());
                Assert.DoesNotContain("123456", access.ReadLogText());
            }
        }

        /// <summary>By trying values an agent could otherwise find out a secret limit.</summary>
        [Fact]
        public void NothingIsToldAboutASecretLimit()
        {
            var yaml = OnlineFixtures.DriveYaml.Replace("name: \"Motor setting 1\", address: { modbus: { area: holding, register: 0xF101 } }, type: uint16, unit: \"%\", min: 0, max: 1000",
                "name: \"Motor setting 1\", address: { modbus: { area: holding, register: 0xF101 } }, type: uint16, unit: \"%\", min: 0, max: { parameter: \"F0.21\" }");
            Assert.NotEqual(OnlineFixtures.DriveYaml, yaml);
            DriveFixtures.Set(_device, "F0.21", 500);
            using (var access = Create(entry: OnlineFixtures.Describe(yaml)))
            using (var agent = access.CreateAgent())
            {
                var requests = _device.Requests.Count;
                var (possible, impossible) = (agent.Call("propose_device_changes", Changes(("F1.01", "499"))), agent.Call("propose_device_changes", Changes(("F1.01", "501"))));
                Assert.Equal("depends-on-secret", possible.List("reasons").Single()["reason"]);
                Assert.Equal(possible.Text, impossible.Text);
                Assert.Equal(requests, _device.Requests.Count);
            }
        }

        /// <summary>A text is a number in the scale that will be valid together with it.</summary>
        [Theory]
        [InlineData("12.5", null, 125)]
        [InlineData("12.5", "0.01 s", 1250)]
        [InlineData("12", "0", 12)]
        public void ATextIsReadInTheNewScale(string time, string unit, int raw)
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                var changes = new[] { ("F0.10", time) }.Concat(unit == null ? new (string, string)[0] : new[] { ("F0.06", unit) }).ToArray();
                Assert.Null(agent.Call("propose_device_changes", Changes(changes)).Error);
                Assert.Equal(raw, Show(access).Writes.Single(w => w.Item.Key.ToString() == "F0.10").New.Integer);
            }
        }

        [Fact]
        public void OneProposalIsOpenAtATime()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            using (var other = access.CreateAgent("Other"))
            {
                agent.Call("propose_device_changes", OneChange);
                var again = agent.Call("propose_device_changes", OneChange);
                Assert.Equal(("proposal-open", 1), (again.Error, again["proposal"]));
                again = other.Call("propose_device_changes", OneChange);
                Assert.Equal(("proposal-open", null), (again.Error, again["proposal"]));
                // It cannot learn or end that of the other one.
                Assert.Equal("invalid-argument", Get(other).Error);
                Assert.Equal("invalid-argument", other.Call("withdraw_proposal", Number(1)).Error);
                access.Do(() => access.Server.Refuse(access.Server.Proposal));
                Assert.Equal("refused", Get(agent)["state"]);
                Assert.Equal((2, "open"), (other.Call("propose_device_changes", OneChange)["proposal"], Get(other, 2)["state"]));
                Assert.Equal(new[] { "1 open", "1 refused", "2 open" }, States(access));
                Assert.Empty(_device.Writes);
            }
        }

        [Fact]
        public void ARepeatedRequestDoesNotProposeAgain()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                var request = agent.CreateRequest("tools/call", "{\"name\":\"propose_device_changes\",\"arguments\":" + OneChange + "}");
                Assert.Contains("\\\"state\\\":\\\"open\\\"", agent.Http.Ask("POST", request, agent.Fields).Text);
                Confirm(access, Show(access));
                agent.Reconnect();
                Assert.Contains("already used", agent.Http.Ask("POST", request, agent.Fields).Text);
                Assert.Equal(404, agent.Http.Ask("POST", request, "Mcp-Session-Id: x\r\n").Status);
                Assert.Null(access.Do(() => access.Server.Proposal));
                Assert.Single(_device.Writes);
            }
        }

        [Fact]
        public void TheAgentCanTakeItBack()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                agent.Call("propose_device_changes", OneChange);
                var plan = Show(access);
                var proposal = access.Do(() => access.Server.Proposal);
                Assert.Equal("withdrawn", agent.Call("withdraw_proposal", Number(1))["state"]);
                var outcome = access.Do(() => access.Server.Confirm(proposal, Agree(plan)));
                Assert.Equal((null, null, ProposalState.Withdrawn), (outcome.Report, outcome.Again, proposal.State));
                Assert.Empty(_device.Writes);

                // After the confirmation it has no effect.
                agent.Call("propose_device_changes", OneChange);
                Confirm(access, Show(access));
                Assert.Equal("done", agent.Call("withdraw_proposal", Number(2))["state"]);
                Assert.Equal(new[] { "1 open", "1 shown", "1 withdrawn", "2 open", "2 shown", "2 confirmed", "2 done" }, States(access));
            }
        }

        [Fact]
        public void TheAgentCanWaitForTheDecision()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                agent.Call("propose_device_changes", OneChange);
                agent.Begin("get_proposal", Number(1, 30));
                LocalAccess.Wait(() => access.Status.Work?.Tool == "get_proposal");
                Confirm(access, Show(access));
                Assert.Equal("done", agent.End()["state"]);
                Assert.Equal("invalid-argument", agent.Call("get_proposal", Number(1, 31)).Error);
                Assert.Equal("done", agent.Call("get_proposal", Number(1, 30))["state"]);
            }
        }

        [Fact]
        public void ClosingTheListLeavesItOpen()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                agent.Call("propose_device_changes", OneChange);
                Show(access);
                access.Do(() => access.Server.Close(access.Server.Proposal));
                Assert.Equal("open", Get(agent)["state"]);
                Assert.Equal(ChangeEnd.Finished, Confirm(access, Show(access)).Report.End);
                Assert.Equal(new[] { "1 open", "1 shown", "1 open", "1 shown", "1 confirmed", "1 done" }, States(access));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheTimeRunsOut(bool isShown)
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                agent.Call("propose_device_changes", OneChange);
                var proposal = access.Do(() => access.Server.Proposal);
                _clock.Wait(TimeSpan.FromMinutes(9));
                Assert.Equal(TimeSpan.FromMinutes(1), access.Do(() => access.Server.GetTimeLeft(proposal)));
                var plan = isShown ? Show(access) : null;
                _clock.Wait(TimeSpan.FromMinutes(1));
                // Without any request or click.
                LocalAccess.Wait(() => access.Do(() => proposal.State) == ProposalState.Expired);
                if (isShown)
                    Assert.Null(access.Do(() => access.Server.Confirm(proposal, Agree(plan))).Report);
                Assert.Null(access.Do(() => access.Server.Show(proposal)));
                Assert.Equal("expired", Get(agent)["state"]);
                Assert.Empty(_device.Writes);
            }
        }

        /// <summary>FR-028: nothing is written, and the person sees the new values. There is time enough to look at them.</summary>
        [Fact]
        public void OtherValuesAreShownAgain()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                agent.Call("propose_device_changes", OneChange);
                var plan = Show(access);
                _clock.Wait(TimeSpan.FromMinutes(9.5));
                DriveFixtures.Set(_device, "F1.01", 700);
                var outcome = Confirm(access, plan);
                Assert.Equal((ChangeEnd.ValuesChanged, 700), (outcome.Report.End, outcome.Again.Writes.Single().Present.Integer));
                Assert.Empty(_device.Writes);
                var proposal = access.Do(() => access.Server.Proposal);
                Assert.Equal(TimeSpan.FromMinutes(2), access.Do(() => access.Server.GetTimeLeft(proposal)));
                Assert.Equal(("shown", "values-changed"), (Get(agent)["state"], Get(agent)["cause"]));
                // The former list is not valid any more.
                Assert.Throws<ArgumentException>(() => access.Do(() => access.Server.Confirm(proposal, Agree(plan))));
                Assert.Equal(ChangeEnd.Finished, Confirm(access, outcome.Again).Report.End);
                Assert.Equal(700, ParameterArchive.Open(proposal.BackupPath).Value.Versions.Single().Find(ArchiveFixtures.Key("F1.01")).Integer);
                Assert.Equal(new[] { "1 open", "1 shown", "1 confirmed", "1 shown values-changed", "1 confirmed", "1 done" }, States(access));
            }
        }

        [Fact]
        public void AConfirmationOfSomethingElseIsNotTaken()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                agent.Call("propose_device_changes", OneChange);
                var proposal = access.Do(() => access.Server.Proposal);
                var row = access.Do(() => access.Workspace.Rows.Rows.Single(r => r.ToString() == "F1.02"));
                var change = access.Do(() => access.Workspace.PlanChange(row, Configurator.Core.Values.RawValue.FromInteger(3)));
                Assert.Throws<ArgumentException>(() => access.Do(() => access.Server.Confirm(proposal, ChangeFixtures.Confirm(change))));
                Show(access);
                Assert.Throws<ArgumentException>(() => access.Do(() => access.Server.Confirm(proposal, ChangeFixtures.Confirm(change))));
                Assert.Empty(_device.Writes);
            }
        }

        /// <summary>The end of the session, the access, the permission or the connection, before and after the list was shown.</summary>
        [Theory]
        [InlineData("agent", "session")]
        [InlineData("token", "session")]
        [InlineData("access", "session")]
        [InlineData("permission", "permission")]
        [InlineData("disconnected", "connection")]
        [InlineData("lost", "connection")]
        public void WithoutItsAgentOrDeviceItEnds(string way, string cause)
        {
            foreach (var isShown in new[] { false, true })
            {
                _device.RemovedAfter = null;
                using (var access = Create())
                using (var agent = access.CreateAgent())
                {
                    agent.Call("propose_device_changes", OneChange);
                    var proposal = access.Do(() => access.Server.Proposal);
                    var confirmation = isShown ? Agree(Show(access)) : null;
                    if (way == "agent")
                        Assert.Equal(200, agent.Http.Ask("DELETE", null, agent.Fields).Status);
                    else if (way == "token")
                        access.Do(() => access.Server.ReplaceToken());
                    else if (way == "access")
                        access.Do(() => access.Server.Stop());
                    else if (way == "permission")
                        access.Do(() => access.Server.SetFunctions(AgentFunctions.All & ~AgentFunctions.Write));
                    else if (way == "disconnected")
                        access.Do(async () =>
                        {
                            await access.Workspace.Disconnect();
                            return true;
                        });
                    else
                    {
                        _device.RemovedAfter = _device.Requests.Count;
                        access.Do(() => access.Workspace.Load("1", true));
                    }

                    LocalAccess.Wait(() => access.Do(() => proposal.State) == ProposalState.Cancelled);
                    if (isShown)
                        Assert.Null(access.Do(() => access.Server.Confirm(proposal, confirmation)).Report);
                    Assert.Null(access.Do(() => access.Server.Proposal));
                    Assert.Empty(_device.Writes);
                    LocalAccess.Wait(() => States(access).LastOrDefault() == "1 cancelled " + cause);
                }
            }
        }

        /// <summary>At each request of the check, the agent goes away or takes the request back.</summary>
        [Fact]
        public void ACancelledRequestProposesNothing()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            using (var begun = new ManualResetEventSlim())
            using (var goOn = new ManualResetEventSlim())
            {
                var before = _device.Requests.Count;
                _device.OnRequest = number =>
                {
                    begun.Set();
                    Assert.True(goOn.Wait(TimeSpan.FromSeconds(30)));
                };
                agent.Begin("propose_device_changes", OneChange);
                Assert.True(begun.Wait(TimeSpan.FromSeconds(30)));
                agent.Cancel(agent.LastId);
                access.Do(() => { });
                goOn.Set();
                Assert.Equal("cancelled", agent.End().Error);
                Assert.Equal(before + 1, _device.Requests.Count);
                Assert.Null(access.Do(() => access.Server.Proposal));
                Assert.Empty(States(access));
            }
        }

        /// <summary>FR-030: without anybody who waits for the answer nothing is proposed, and an answer that is lost later changes nothing.</summary>
        [Fact]
        public void AConnectionThatIsCutBeforeTheAnswerLosesAndDoublesNothing()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            using (var begun = new ManualResetEventSlim())
            using (var goOn = new ManualResetEventSlim())
            {
                _device.OnRequest = number =>
                {
                    begun.Set();
                    Assert.True(goOn.Wait(TimeSpan.FromSeconds(30)));
                };
                var request = agent.CreateRequest("tools/call", "{\"name\":\"propose_device_changes\",\"arguments\":" + OneChange + "}");
                agent.Http.Send("POST", request, agent.Fields);
                Assert.True(begun.Wait(TimeSpan.FromSeconds(30)));
                agent.Reconnect();
                // The program notices it while the device still answers.
                LocalAccess.Wait(() => access.Do(() => access.Workspace.CanDo(WorkspaceCommand.Cancel)) != MissingStep.None);
                goOn.Set();
                LocalAccess.Wait(() => access.ReadLog().Any(l => (string)l["kind"] == "result"));
                Assert.Empty(States(access));
                Assert.Contains("already used", agent.Http.Ask("POST", request, agent.Fields).Text);
                Assert.Null(access.Do(() => access.Server.Proposal));
                Assert.Equal((1, "open"), (agent.Call("propose_device_changes", OneChange)["proposal"], Get(agent)["state"]));

                // The answer to a question about the state can be lost too, also while the person decides.
                agent.Begin("get_proposal", Number(1, 30));
                LocalAccess.Wait(() => access.Status.Work?.Tool == "get_proposal");
                agent.Reconnect();
                Confirm(access, Show(access));
                Assert.Equal("done", Get(agent)["state"]);
                Assert.Single(_device.Writes);
                Assert.Equal(new[] { "1 open", "1 shown", "1 confirmed", "1 done" }, States(access));
            }
        }

        /// <summary>What the person has confirmed goes on without the agent, and the log tells it.</summary>
        [Fact]
        public async Task TheEndOfTheAccessDoesNotStopAConfirmedWrite()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            using (var begun = new ManualResetEventSlim())
            using (var goOn = new ManualResetEventSlim())
            {
                agent.Call("propose_device_changes", Changes(("F1.01", "100"), ("F1.02", "5")));
                var proposal = access.Do(() => access.Server.Proposal);
                var plan = Show(access);
                _device.OnWrite = (register, value) =>
                {
                    begun.Set();
                    Assert.True(goOn.Wait(TimeSpan.FromSeconds(30)));
                    return value;
                };
                Task<ProposalOutcome> writing = null;
                access.Do(() => { writing = access.Server.Confirm(proposal, Agree(plan)); });
                Assert.True(begun.Wait(TimeSpan.FromSeconds(30)));
                access.Do(() => access.Server.Stop());
                Assert.Equal(ProposalState.Confirmed, access.Do(() => access.Server.Proposal.State));
                goOn.Set();
                LocalAccess.Wait(() => writing.IsCompleted);
                Assert.Equal("F1.01=Written F1.02=Written", ChangeFixtures.Text((await writing).Report));
                LocalAccess.Wait(() => (string)access.ReadLog().Last()["kind"] == "access");
                Assert.Equal(new[] { "write", "write", "proposal", "access" }, access.ReadLog().Select(l => (string)l["kind"]).Reverse().Take(4).Reverse());
            }
        }

        /// <summary>FR-043: before the proposal, at the confirmation and at the line about the copy.</summary>
        [Fact]
        public void WithoutTheLogNothingIsWritten()
        {
            var (isBroken, failsAtBackup) = (false, false);
            var parts = CreateParts();
            parts.OnLog = log =>
            {
                // So that every line opens a file.
                log.MaxFile = 1;
                log.Open = path => isBroken || failsAtBackup && Directory.GetFiles(Path.GetDirectoryName(path)).Length > 0 && Directory.Exists(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(path)), "agent"))
                    ? throw new IOException() : new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            };
            using (var access = Create(parts))
            using (var agent = access.CreateAgent())
            {
                isBroken = true;
                Assert.Equal("no-log", agent.Call("propose_device_changes", OneChange).Error);
                Assert.Null(access.Do(() => access.Server.Proposal));

                isBroken = false;
                Assert.Null(agent.Call("propose_device_changes", OneChange).Error);
                var proposal = access.Do(() => access.Server.Proposal);
                var plan = Show(access);
                isBroken = true;
                Assert.Null(Confirm(access, plan).Report);
                Assert.Equal((ProposalState.Failed, ProposalCause.Log), (proposal.State, proposal.Cause));
                Assert.False(Directory.Exists(access.Settings.Agents.Folder));

                isBroken = false;
                Assert.Null(agent.Call("propose_device_changes", OneChange).Error);
                proposal = access.Do(() => access.Server.Proposal);
                plan = Show(access);
                // The folder for the copy is made just before.
                failsAtBackup = true;
                Assert.Null(Confirm(access, plan).Report);
                Assert.Equal((ProposalState.Failed, ProposalCause.Log), (proposal.State, proposal.Cause));
                Assert.Single(Directory.GetFiles(access.Settings.Agents.Folder));
                failsAtBackup = false;
                Assert.Equal(("failed", "log"), (Get(agent, 2)["state"], Get(agent, 2)["cause"]));
                Assert.Empty(_device.Writes);
            }
        }

        [Theory]
        [InlineData("backup")]
        [InlineData("execution")]
        [InlineData("connection")]
        public void WhatCannotBeginFails(string cause)
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                agent.Call("propose_device_changes", Changes(("F1.04", "5")));
                var plan = Show(access);
                if (cause == "backup")
                    File.WriteAllText(access.Settings.Agents.Folder, "a file");
                else if (cause == "execution")
                    DriveFixtures.Set(_device, "U0.00", 1);
                else
                    _device.RemovedAfter = _device.Requests.Count;
                Confirm(access, plan);
                var answer = Get(agent);
                Assert.Equal(("failed", cause, "F1.04=not-written"), (answer["state"], answer["cause"], Results(answer)));
                Assert.Empty(_device.Writes);
                if (cause == "backup")
                    Assert.Equal(false, access.ReadLog().Single(l => (string)l["kind"] == "backup")["ok"]);
            }
        }

        [Fact]
        public void AFurtherSessionDoesNotReplaceOneWithAnOpenProposal()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            using (var others = access.CreateAgent())
            {
                agent.Call("propose_device_changes", OneChange);
                _clock.Wait(TimeSpan.FromSeconds(1));
                for (var i = 0; i < McpEndpoint.MaxSessions + 2; i++)
                {
                    others.Initialize();
                    _clock.Wait(TimeSpan.FromSeconds(1));
                }

                Assert.Equal("open", Get(agent)["state"]);
            }
        }

        [Fact]
        public void OnlyWhatChangesNothingIsReadOnly()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                var tools = ((System.Collections.IList)agent.Request("tools/list")["tools"]).Cast<Dictionary<string, object>>().ToList();
                Assert.Equal(new[] { "create_file", "propose_device_changes", "propose_file_description", "propose_file_values", "withdraw_proposal" },
                    tools.Where(t => !(bool)((Dictionary<string, object>)t["annotations"])["readOnlyHint"]).Select(t => (string)t["name"]).OrderBy(n => n));
            }
        }
    }
}
