using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Configurator.Core.Agents;
using Configurator.Core.Archives;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.Core.Tests.Agents.SimulatedMcpAgent;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>Changes of the open file that an agent proposes and only a person can confirm (FR-035, FR-036 to FR-037 of specs/008-mcp-server).</summary>
    public class FileProposalTests
    {
        private static readonly string AgentYaml = WorkspaceFixtures.Yaml.Replace("verified: false", "verified: false, agent: true");
        private static readonly string Harmless = AgentYaml.Replace("name: Rated current", "name: Rated motor current");
        private const string OneValue = "{\"version\":1,\"changes\":[{\"number\":\"B4\",\"value\":\"2\"}],\"reason\":\"More\\u0007precise\"}";

        private readonly VirtualClock _clock = new VirtualClock();
        private readonly SimulatedDevice _device = DeviceToolTests.CreatePanel();

        private LocalAccess Create(Action<AgentLog> onLog = null)
        {
            var parts = LocalAccess.CreateParts();
            (parts.Clock, parts.ProposalTimes.Check) = (_clock, TimeSpan.FromMilliseconds(10));
            parts.OnLog = onLog ?? parts.OnLog;
            var access = new LocalAccess(AgentFunctions.All, () => OnlineFixtures.Create(_device, true), new[] { OnlineFixtures.Describe(WorkspaceFixtures.Yaml) }, parts: parts);
            access.OpenPanel();
            return access;
        }

        private static string Describe(string yaml) => "{\"reason\":\"Clearer names\",\"text\":" + Quote(yaml) + "}";
        private static ToolAnswer Get(SimulatedMcpAgent agent, int number = 1) => agent.Call("get_proposal", "{\"proposal\":" + number + "}");
        private static FileChangePlan Show(LocalAccess access) => access.Do(() => access.Server.ShowFile(access.Server.Proposal));
        private static FileDecisions Everything(FileChangePlan plan) => new FileDecisions { AcceptedLosses = plan.Losses, MissingAccepted = true };
        private static byte[] ReadFile(LocalAccess access) => File.ReadAllBytes(access.GetPath("Panel.dpar"));
        private static string GetBackups(LocalAccess access) => Path.Combine(access.Settings.Agents.Folder, "backups");

        private static FileChangeResult Confirm(LocalAccess access, FileChangePlan plan)
        {
            var proposal = access.Do(() => access.Server.Proposal);
            return access.Do(() => access.Server.Confirm(proposal, plan.Confirm(Everything(plan))));
        }

        private static string[] States(LocalAccess access) => access.ReadLog().Where(l => (string)l["kind"] == "proposal" || (string)l["kind"] == "backup")
            .Select(l => (string)l["kind"] == "backup" ? "backup " + l["ok"] : l["state"] + (l.TryGetValue("cause", out var cause) ? " " + cause : "")).ToArray();

        [Fact]
        public void ConfirmedValuesAreANewVersion()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent("Agent 7"))
            {
                var before = ReadFile(access);
                var answer = agent.Call("propose_file_values", OneValue);
                Assert.Equal(("open", "Panel.dpar"), (answer["state"], answer["file"]));
                Assert.Contains("Nothing has been changed", (string)answer["message"]);
                Assert.Equal(new[] { "CODE" }, answer.Texts("leftOut"));
                var proposal = access.Do(() => access.Server.Proposal);
                Assert.Equal((ProposalKind.FileValues, access.GetPath("Panel.dpar"), 1), (proposal.Kind, proposal.FilePath, proposal.ChangeCount));

                var plan = Show(access);
                Assert.Equal("shown", Get(agent)["state"]);
                Assert.Equal(before, ReadFile(access));
                Assert.False(Directory.Exists(GetBackups(access)));
                Assert.Equal(FileChangeEnd.Saved, Confirm(access, plan).End);

                answer = Get(agent);
                var backup = (string)((Dictionary<string, object>)answer["backup"])["file"];
                Assert.Equal(("done", 4, GetBackups(access)), (answer["state"], answer["version"], Path.GetDirectoryName(backup)));
                Assert.Equal(before, File.ReadAllBytes(backup));
                var version = ParameterArchive.Open(access.GetPath("Panel.dpar")).Value.Versions.Last();
                Assert.Equal((4, "Agent 7", "More precise"), (version.Number, version.Agent, version.Comment));
                Assert.Equal(WorkspaceFixtures.Number(2), version.Find(ArchiveFixtures.Key("B4")));
                Assert.Equal(new[] { "open", "shown", "confirmed", "backup True", "done" }, States(access));
                Assert.Empty(_device.Requests);
                Assert.DoesNotContain("48151", access.ReadLogText());
            }
        }

        [Fact]
        public void AConfirmedDescriptionReplacesTheOldOne()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                var before = ReadFile(access);
                // Dangerous no more, and a wider limit.
                var yaml = Harmless.Replace("flags: [dangerous], ", "").Replace("max: 600,", "max: 655,");
                var answer = agent.Call("propose_file_description", Describe(yaml));
                Assert.True(answer.Error == null, answer.Text);
                Assert.Contains("M1[1] dangerous-mark", answer.List("protections").Select(l => l["number"] + " " + l["part"]));
                Assert.Contains("B2 limits", answer.List("protections").Select(l => l["number"] + " " + l["part"]));

                var plan = Show(access);
                // Each one has to be accepted.
                Assert.Null(plan.Confirm(new FileDecisions { AcceptedLosses = plan.Losses.Skip(1).ToList(), MissingAccepted = true }));
                Assert.Equal(FileChangeEnd.Saved, Confirm(access, plan).End);
                answer = Get(agent);
                Assert.Equal("done", answer["state"]);
                Assert.Null(answer["version"]);
                Assert.Null(answer["restartNeeded"]);
                Assert.Equal(before, File.ReadAllBytes(Directory.GetFiles(GetBackups(access)).Single()));
                Assert.Equal(yaml, Encoding.UTF8.GetString(ParameterArchive.Open(access.GetPath("Panel.dpar")).Value.DescriptionBytes));
                Assert.Equal("Rated motor current", access.Do(() => access.Workspace.Description.Find("M1[1]").Name.Get("en")));
                // The text itself is not in the log.
                Assert.DoesNotContain("Highest speed", access.ReadLogText());
            }
        }

        [Fact]
        public void WhatIsNotConfirmedChangesNothing()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                var before = ReadFile(access);
                agent.Call("propose_file_values", OneValue);
                Assert.Equal("proposal-open", agent.Call("propose_file_description", Describe(Harmless)).Error);
                Assert.Equal("withdrawn", agent.Call("withdraw_proposal", "{\"proposal\":1}")["state"]);

                agent.Call("propose_file_description", Describe(Harmless));
                var plan = Show(access);
                access.Do(() => access.Server.Refuse(access.Server.Proposal));
                Assert.Equal("refused", Get(agent, 2)["state"]);
                Assert.Contains("Nothing has been changed", (string)Get(agent, 2)["message"]);

                agent.Call("propose_file_values", OneValue);
                var proposal = access.Do(() => access.Server.Proposal);
                // A confirmation is only for its own proposal.
                Show(access);
                Assert.Throws<ArgumentException>(() => access.Do(() => access.Server.Confirm(proposal, plan.Confirm(Everything(plan)))));
                _clock.Wait(TimeSpan.FromMinutes(11));
                Assert.Equal("expired", Get(agent, 3)["state"]);

                agent.Call("propose_file_values", OneValue);
                access.Do(() => access.Server.SetFunctions(AgentFunctions.All & ~AgentFunctions.ChangeFiles));
                Assert.Equal(("cancelled", "permission"), (Get(agent, 4)["state"], Get(agent, 4)["cause"]));
                Assert.Equal(before, ReadFile(access));
                Assert.False(Directory.Exists(GetBackups(access)));
            }
        }

        /// <summary>A permission for files does not count for devices, and the other way round.</summary>
        [Fact]
        public void TakingAwayWritingLeavesAProposalForTheFile()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                agent.Call("propose_file_values", OneValue);
                access.Do(() => access.Server.SetFunctions(AgentFunctions.ChangeFiles));
                Assert.Equal("open", Get(agent)["state"]);
            }
        }

        [Fact]
        public void AnotherFileOrUnsavedValuesEndIt()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                File.Copy(access.GetPath("Panel.dpar"), access.GetPath("Other.dpar"));
                agent.Call("propose_file_values", OneValue);
                Assert.True(access.Open("Other.dpar").Succeeded);
                LocalAccess.Wait(() => (string)Get(agent)["state"] == "cancelled");
                Assert.Equal("file", Get(agent)["cause"]);

                agent.Call("propose_file_values", OneValue);
                access.Do(() => access.Workspace.SetValue(access.Workspace.Rows.Rows.Single(r => r.ToString() == "B4"), WorkspaceFixtures.Number(3)));
                LocalAccess.Wait(() => (string)Get(agent, 2)["state"] == "cancelled");
                Assert.Equal("unsaved-changes", agent.Call("propose_file_values", OneValue).Error);
                Assert.Equal("unsaved-changes", agent.Call("propose_file_description", Describe(Harmless)).Error);
            }
        }

        [Fact]
        public void AConnectionEndsOnlyAProposalForTheDescription()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                agent.Call("propose_file_description", Describe(Harmless));
                Assert.Null(agent.Call("connect_device", DeviceToolTests.ConnectPanel).Error);
                LocalAccess.Wait(() => (string)Get(agent)["state"] == "cancelled");
                Assert.Equal("file", Get(agent)["cause"]);
                Assert.Equal("busy", agent.Call("propose_file_description", Describe(Harmless)).Error);

                Assert.Null(agent.Call("propose_file_values", OneValue).Error);
                Assert.Equal(FileChangeEnd.Saved, Confirm(access, Show(access)).End);
                Assert.Empty(_device.Writes);
            }
        }

        [Fact]
        public void AFileThatAnotherProgramHasChanged()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                var path = access.GetPath("Panel.dpar");
                agent.Call("propose_file_values", OneValue);
                ParameterArchive.Open(path).Value.AddVersion(WorkspaceFixtures.Version());
                Assert.Null(Show(access));
                Assert.Equal(("cancelled", "file"), (Get(agent)["state"], Get(agent)["cause"]));
                Assert.Equal("not-saved", agent.Call("propose_file_description", Describe(Harmless)).Error);

                // Between the list and the confirmation.
                Assert.True(access.Open("Panel.dpar").Succeeded);
                agent.Call("propose_file_values", OneValue);
                var plan = Show(access);
                ParameterArchive.Open(path).Value.AddVersion(WorkspaceFixtures.Version());
                var before = ReadFile(access);
                Assert.Equal(FileChangeEnd.Changed, Confirm(access, plan).End);
                Assert.Equal(("failed", "file"), (Get(agent, 2)["state"], Get(agent, 2)["cause"]));
                Assert.Equal(before, ReadFile(access));
            }
        }

        [Fact]
        public void WithoutTheCopyNothingIsChanged()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                var before = ReadFile(access);
                // A file is in the place of the folder.
                Directory.CreateDirectory(access.Settings.Agents.Folder);
                File.WriteAllText(GetBackups(access), "");
                agent.Call("propose_file_values", OneValue);
                Assert.Equal(FileChangeEnd.BackupFailed, Confirm(access, Show(access)).End);
                Assert.Equal(("failed", "backup"), (Get(agent)["state"], Get(agent)["cause"]));
                Assert.Equal(before, ReadFile(access));
                Assert.Equal(new[] { "open", "shown", "confirmed", "backup False", "failed backup" }, States(access));
            }
        }

        /// <summary>FR-043: at the proposal, at the confirmation and at the line about the copy.</summary>
        [Fact]
        public void WithoutTheLogNothingIsChanged()
        {
            var (isBroken, failsAtBackup) = (false, false);
            using (var access = Create(log =>
            {
                log.MaxFile = 1;
                log.Open = path => isBroken || failsAtBackup && Directory.Exists(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(path)), "agent", "backups"))
                    ? throw new IOException() : new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            }))
            using (var agent = access.CreateAgent())
            {
                var before = ReadFile(access);
                isBroken = true;
                Assert.Equal("no-log", agent.Call("propose_file_values", OneValue).Error);
                Assert.Equal("no-log", agent.Call("propose_file_description", Describe(Harmless)).Error);
                isBroken = false;
                agent.Call("propose_file_values", OneValue);
                var plan = Show(access);
                isBroken = true;
                Assert.Null(Confirm(access, plan));
                isBroken = false;
                Assert.Equal(("failed", "log"), (Get(agent)["state"], Get(agent)["cause"]));
                Assert.False(Directory.Exists(GetBackups(access)));

                agent.Call("propose_file_values", OneValue);
                plan = Show(access);
                failsAtBackup = true;
                Assert.Null(Confirm(access, plan));
                failsAtBackup = false;
                Assert.Equal(("failed", "log"), (Get(agent, 2)["state"], Get(agent, 2)["cause"]));
                Assert.Equal(before, ReadFile(access));
            }
        }

        [Fact]
        public void WrongValuesAreRefusedTogether()
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                var answer = agent.Call("propose_file_values", "{\"version\":1,\"reason\":\"x\",\"changes\":[{\"number\":\"CODE\",\"value\":\"48151\"},{\"number\":\"LIM\",\"value\":\"1\"},{\"number\":\"B2\",\"value\":\"700\"}," +
                                                               "{\"number\":\"T\",\"value\":\"1\"},{\"number\":\"IO\",\"raw\":1},{\"number\":\"OLD.9\",\"value\":\"48152\"}]}");
                Assert.Equal("refused-proposal", answer.Error);
                Assert.Equal(new[] { "B2 invalid-value", "CODE secret", "IO read-only", "LIM depends-on-secret", "OLD.9 unknown-item", "T read-only" },
                    answer.List("reasons").Select(r => r["number"] + " " + r["reason"]).OrderBy(r => r, StringComparer.Ordinal));
                Assert.Null(access.Do(() => access.Server.Proposal));
                Assert.DoesNotContain("48151", answer.Text + access.ReadLogText());
                Assert.DoesNotContain("48152", access.ReadLogText());
                Assert.Equal("version", agent.Call("propose_file_values", OneValue.Replace("\"version\":1", "\"version\":9"))["argument"]);
                Assert.Equal("nothing-to-write", agent.Call("propose_file_values", OneValue.Replace("\"2\"", "\"1\"")).List("reasons").Single()["reason"]);
            }
        }

        public static IEnumerable<object[]> WrongDescriptions => new[]
        {
            new object[] { AgentYaml.Replace("bits16", "bits17"), "invalid-description", null },
            new object[] { WorkspaceFixtures.Yaml + "# x\n", "invalid-description", null },
            new object[] { AgentYaml.Replace("example.panel5", "example.panel6"), "other-description", null },
            new object[] { AgentYaml.Replace("  - { id: \"M2\"", "  - { id: \"M3\""), "refused-proposal", "value-lost" },
            // Whether it would fit would tell something about the value.
            new object[] { AgentYaml.Replace("register: 30 } }, type: uint16, max: 60000", "register: 30 } }, type: uint32, max: 60000"), "refused-proposal", "value-lost" },
            new object[] { AgentYaml.Replace("register: 30 } }, type: uint16, max: 60000", "register: 30 } }, type: int16, max: 30000"), "refused-proposal", "value-lost" }
        };

        [Theory]
        [MemberData(nameof(WrongDescriptions))]
        public void WrongDescriptionsAreRefused(string yaml, string code, string reason)
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                var answer = agent.Call("propose_file_description", Describe(yaml));
                Assert.True(answer.Error == code, answer.Text);
                Assert.Equal(reason, reason == null ? null : answer.List("reasons").Single()["reason"]);
                Assert.Null(access.Do(() => access.Server.Proposal));
                Assert.DoesNotContain("48151", answer.Text);
            }
        }

        /// <summary>Research R-10: it would be lost, because the agent does not get it.</summary>
        [Theory]
        [InlineData("max: 60000", "max: 60000, default: 31337")]
        [InlineData("max: 60000", "special: [ { value: 31337, name: None } ], default: { special: 31337 }")]
        [InlineData("conditions:", "restore: { unlock: [ { parameter: \"CODE\", value: 31337, publicCode: true } ] }\nconditions:")]
        [InlineData("equals: 1, text", "all: [ { parameter: \"B1\", equals: 1 }, { parameter: \"CODE\", equals: 31337 } ], text")]
        public void ADescriptionWithASecretValueCannotBeChanged(string old, string changed)
        {
            using (var access = Create())
            using (var agent = access.CreateAgent())
            {
                var yaml = WorkspaceFixtures.Yaml.Replace(old, changed).Replace("parameter: \"B1\", all", "all") + "# As in the manual: 31337.\n";
                Assert.NotEqual(WorkspaceFixtures.Yaml, yaml);
                var created = ParameterArchive.Create(access.GetPath("x.dpar"), Encoding.UTF8.GetBytes(yaml), WorkspaceFixtures.Version());
                Assert.True(created.Succeeded, string.Join("\n", created.Problems));
                Assert.True(access.Open("x.dpar").Succeeded);
                Assert.Equal("secret-default", agent.Call("propose_file_description", Describe(Harmless)).Error);
                var answer = agent.Call("get_description", "{\"description\":\"open-file\"}");
                Assert.DoesNotContain("31337", answer.Text);
                // The agent gets LF, whatever the file has; this source has CRLF where Git converts it.
                Assert.Equal(yaml.Replace("31337", "(hidden)").Replace("\r\n", "\n"), answer["text"]);
                Assert.NotNull(answer["note"]);
            }
        }
    }
}
