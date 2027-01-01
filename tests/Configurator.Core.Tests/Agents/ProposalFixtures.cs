using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Agents;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>Proposals of a simulated agent for the tests of the windows.</summary>
    internal static class ProposalFixtures
    {
        /// <summary>Long, with everything that a person has to decide.</summary>
        private static readonly Lazy<(LocalAccess Access, Proposal Proposal, ChangePlan Plan)> Rich = new Lazy<(LocalAccess, Proposal, ChangePlan)>(CreateRich);

        private static readonly Dictionary<FileChangeKind, Lazy<(LocalAccess Access, Proposal Proposal, FileChangePlan Plan)>> Files =
            new[] { FileChangeKind.Values, FileChangeKind.Description }.ToDictionary(k => k, k => new Lazy<(LocalAccess, Proposal, FileChangePlan)>(() => CreateFile(k)));

        /// <summary>For the thread of the window that calls it. The time of proposals is that of the clock.</summary>
        public static AgentServer CreateServer(Workspace workspace, AgentAccessSettings settings, VirtualClock clock)
        {
            var parts = LocalAccess.CreateParts();
            (parts.Clock, parts.ProposalTimes.Check) = (clock, TimeSpan.FromMilliseconds(10));
            return new AgentServer(workspace, settings, () => new DescriptionEntry[0], "1.0", parts);
        }

        /// <summary>The same one each time, which never ends; made on another thread than that of the window.</summary>
        public static (AgentServer Server, Proposal Proposal, ChangePlan Plan) GetRich() => (Rich.Value.Access.Server, Rich.Value.Proposal, Rich.Value.Plan);

        /// <summary>The same for the open file, with everything that a person has to decide.</summary>
        public static (AgentServer Server, Proposal Proposal, FileChangePlan Plan) GetFile(FileChangeKind kind)
        {
            var (access, proposal, plan) = Files[kind].Value;
            return (access.Server, proposal, plan);
        }

        /// <summary>The description of the panel as an agent would change it: two marks less, another limit, and a name with an invisible character.</summary>
        public static readonly string ChangedPanel = WorkspaceFixtures.Yaml.Replace("verified: false", "verified: false, agent: true").Replace("flags: [dangerous], ", "")
            .Replace(", flags: [secret]", "").Replace("max: 600,", "max: 655,").Replace("name: Minimum speed", "name: Minimum\u200B speed");

        /// <summary>The arguments of propose_file_description.</summary>
        public static string Describe(string reason, string yaml) => new JsonTree { { "text", yaml }, { "reason", reason } }.ToString();

        /// <summary>The arguments of create_file.</summary>
        public static string NameFile(string name, string yaml) => new JsonTree { { "name", name }, { "text", yaml } }.ToString();

        /// <summary>The arguments of propose_file_values.</summary>
        public static string ProposeValues(string reason, int version, params (string Number, string Value)[] changes) => new JsonTree
        {
            { "version", version }, { "changes", JsonTree.List(changes.Select(c => new JsonTree { { "number", c.Number }, { "value", c.Value } })) }, { "reason", reason }
        }.ToString();

        private static (LocalAccess, Proposal, FileChangePlan) CreateFile(FileChangeKind kind)
        {
            var parts = LocalAccess.CreateParts();
            parts.Clock = new VirtualClock();
            var access = new LocalAccess(AgentFunctions.All, () => OnlineFixtures.Create(DeviceToolTests.CreatePanel(), true), new[] { OnlineFixtures.Describe(WorkspaceFixtures.Yaml) }, parts: parts);
            access.OpenPanel();
            var agent = access.CreateAgent("An agent with a long name of its own choice");
            var reason = string.Join(" ", Enumerable.Repeat("The manual of this device gives other limits than the description, and the names are clearer now.", 20));
            var answer = kind == FileChangeKind.Values ? agent.Call("propose_file_values", ProposeValues(reason, 1, ("B2", "300"), ("M1[1]", "2.5"))) :
                agent.Call("propose_file_description", Describe(reason, ChangedPanel));
            Assert.True(answer.Error == null, answer.Text);
            var proposal = access.Do(() => access.Server.Proposal);
            return (access, proposal, access.Do(() => access.Server.ShowFile(proposal)));
        }

        /// <summary>The arguments of propose_device_changes.</summary>
        public static string Propose(string reason, params (string Number, string Value)[] changes) =>
            new JsonTree { { "changes", JsonTree.List(changes.Select(c => new JsonTree { { "number", c.Number }, { "value", c.Value } })) }, { "reason", reason } }.ToString();

        private static (LocalAccess, Proposal, ChangePlan) CreateRich()
        {
            var device = ChangeFixtures.CreateLockable();
            // Neither the model nor the condition is known.
            device.Registers.Remove(ChangeFixtures.Register("F0.00"));
            device.Registers.Remove(ChangeFixtures.Register("U0.00"));
            var parts = LocalAccess.CreateParts();
            parts.Clock = new VirtualClock();
            var entry = OnlineFixtures.Describe(OnlineFixtures.DriveYaml);
            var access = new LocalAccess(AgentFunctions.All, () => OnlineFixtures.Create(device, true), new[] { entry }, parts: parts);
            Assert.True(access.Do(() => access.Workspace.Connect(OnlineFixtures.Direct(entry))).Succeeded);
            var agent = access.CreateAgent("An agent with a long name of its own choice");
            var answer = agent.Call("propose_device_changes", Propose(string.Join(" ", Enumerable.Repeat("The motor becomes too warm at low speed, so the current should be lower.", 20)),
                ("F1.01", "100"), ("F1.04", "5"), ("F0.20", "1"), ("F0.23", "4")));
            Assert.True(answer.Error == null, answer.Text);
            var proposal = access.Do(() => access.Server.Proposal);
            return (access, proposal, access.Do(() => access.Server.Show(proposal)));
        }
    }
}
