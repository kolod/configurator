using System;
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

        /// <summary>For the thread of the window that calls it. The time of proposals is that of the clock.</summary>
        public static AgentServer CreateServer(Workspace workspace, AgentAccessSettings settings, VirtualClock clock)
        {
            var parts = LocalAccess.CreateParts();
            (parts.Clock, parts.ProposalTimes.Check) = (clock, TimeSpan.FromMilliseconds(10));
            return new AgentServer(workspace, settings, () => new DescriptionEntry[0], "1.0", parts);
        }

        /// <summary>The same one each time, which never ends; made on another thread than that of the window.</summary>
        public static (AgentServer Server, Proposal Proposal, ChangePlan Plan) GetRich() => (Rich.Value.Access.Server, Rich.Value.Proposal, Rich.Value.Plan);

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
