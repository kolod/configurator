using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.Core.Tests.Workspaces.OnlineFixtures;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>What agents need from the workspace (research R-8 of specs/008-mcp-server).</summary>
    public class AgentReadingTests
    {
        private static IReadOnlyList<ItemKey> Keys(params string[] keys) => keys.Select(k => new ItemKey(k)).ToList();

        private static async Task<(SimulatedDevice Device, Workspace Workspace)> Connect()
        {
            var device = DriveFixtures.Create();
            var workspace = Create(device);
            await OnlineFixtures.Connect(workspace);
            device.Requests.Clear();
            return (device, workspace);
        }

        [Fact]
        public async Task ItemsAreReadAnewWithWhatTheyNeedAndShown()
        {
            var (device, workspace) = await Connect();
            using (workspace)
            {
                for (var value = 100; value < 103; value++)
                {
                    DriveFixtures.Set(device, "F0.10", (ushort)value);
                    DriveFixtures.Set(device, "F0.06", (ushort)(value - 100));
                    var changes = new List<WorkspaceChange>();
                    void Note(object sender, WorkspaceChangedEventArgs e) => changes.Add(e.Change);
                    workspace.Changed += Note;
                    var reading = workspace.ReadItems(Keys("F0.10"));
                    Assert.Equal((WorkspaceOperation.Reading, MissingStep.WaitForOperation), (workspace.Operation, workspace.CanDo(WorkspaceCommand.ReadAgain)));
                    Run(workspace);
                    var read = await reading;
                    workspace.Changed -= Note;
                    Assert.Equal((ReadEnd.Finished, 2), (read.End, read.Values.Count));
                    Assert.Equal(new[] { "100", "10.1", "1.02" }[value - 100], TextOf(workspace, "F0.10").Replace(',', '.'));
                    Assert.Contains(changes, c => c.HasFlag(WorkspaceChange.Progress));
                    Assert.Contains(changes, c => c.HasFlag(WorkspaceChange.Values));
                    Assert.Equal((WorkspaceOperation.None, null), (workspace.Operation, workspace.Progress));
                }

                Assert.Empty(device.Writes);
            }
        }

        [Fact]
        public async Task TheReasonOfAMissingValueIsShownToo()
        {
            var (device, workspace) = await Connect();
            using (workspace)
            {
                device.Registers.Remove(DriveFixtures.Address(DriveFixtures.Drive.Find("F0.07")).Register);
                var reading = workspace.ReadItems(Keys("F0.07", "F0.99"));
                Run(workspace);
                var read = await reading;
                Assert.Equal(new[] { UnreadReason.Rejected, UnreadReason.WriteOnly }, new[] { "F0.07", "F0.99" }.Select(k => read.Unread[new ItemKey(k)]));
                Assert.Equal(RowState.Unread, workspace.Values.Get(Find(workspace, "F0.07")).State);
            }
        }

        [Fact]
        public async Task ACancelledReadingKeepsWhatIsKnown()
        {
            var (device, workspace) = await Connect();
            using (workspace)
            {
                device.RefusesJointReads = true;
                var keys = workspace.Description.Items.Where(i => i.Key.Number.StartsWith("F1.", StringComparison.Ordinal)).Select(i => i.Key).ToList();
                var first = workspace.ReadItems(keys);
                Run(workspace);
                Assert.Equal(ReadEnd.Finished, (await first).End);

                device.Requests.Clear();
                device.OnRequest = number =>
                {
                    if (number == 5)
                        workspace.Cancel();
                };
                var second = workspace.ReadItems(keys);
                Run(workspace);
                Assert.Equal((ReadEnd.Cancelled, 5), ((await second).End, device.Requests.Count));
                Assert.Equal(ConnectionState.Online, workspace.Connection);
                Assert.All(keys, k => Assert.NotNull(workspace.DeviceValues.Find(k)));
                Assert.All(keys, k => Assert.Null(workspace.DeviceValues.FindUnread(k)));
            }
        }

        [Fact]
        public async Task ALostConnectionEndsTheReading()
        {
            var (device, workspace) = await Connect();
            using (workspace)
            {
                device.IsAbsent = true;
                var reading = workspace.ReadItems(workspace.Description.Items.Select(i => i.Key).ToList());
                Run(workspace);
                Assert.Equal(ReadEnd.DeviceLost, (await reading).End);
                Assert.Equal((ConnectionState.Lost, WorkspaceOperation.None), (workspace.Connection, workspace.Operation));
                await AssertRefused<InvalidOperationException>(() => workspace.ReadItems(Keys("F0.07")));
            }
        }

        [Fact]
        public async Task DisconnectingEndsTheReading()
        {
            var (_, workspace) = await Connect();
            using (workspace)
            {
                var reading = workspace.ReadItems(Keys("F0.07"));
                var disconnecting = workspace.Disconnect();
                Run(workspace);
                await disconnecting;
                Assert.NotEqual(ReadEnd.Finished, (await reading)?.End);
                Assert.Equal(ConnectionState.Offline, workspace.Connection);
            }
        }

        [Fact]
        public async Task ACommandOfThePersonEndsAReadingOfAnAgent()
        {
            var (device, workspace) = await Connect();
            using (workspace)
            {
                Assert.False(workspace.IsYielding);
                await workspace.YieldToPerson();
                var reading = workspace.RunYielding(() => workspace.ReadItems(workspace.Description.Items.Select(i => i.Key).ToList()));
                Assert.True(workspace.IsYielding);
                Assert.Equal((MissingStep.WaitForOperation, MissingStep.None), (workspace.CanDo(WorkspaceCommand.Load), workspace.CanDoAfterYielding(WorkspaceCommand.Load)));
                Assert.Equal(MissingStep.Disconnect, workspace.CanDoAfterYielding(WorkspaceCommand.Connect));
                Assert.Equal(EditObstacle.None, workspace.FindObstacle(Find(workspace, "F0.07")));
                Task yielding = null;
                device.OnRequest = number => yielding = yielding ?? workspace.YieldToPerson();
                Run(workspace);
                await yielding;
                Assert.Equal((ReadEnd.Cancelled, 1), ((await reading).End, device.Requests.Count));
                Assert.Equal((false, MissingStep.None), (workspace.IsYielding, workspace.CanDo(WorkspaceCommand.Load)));
            }
        }

        /// <summary>That of the person is never ended by it.</summary>
        [Fact]
        public async Task WorkOfThePersonDoesNotYield()
        {
            var (_, workspace) = await Connect();
            using (workspace)
            {
                var loading = workspace.Load("1.0");
                Assert.False(workspace.IsYielding);
                Assert.Equal(MissingStep.WaitForOperation, workspace.CanDoAfterYielding(WorkspaceCommand.Load));
                await workspace.YieldToPerson();
                Run(workspace);
                Assert.Equal(ReadEnd.Finished, (await loading).End);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task AfterASearchOrConnectingOfAnAgentTheStateIsTheOneBefore(bool isConnecting)
        {
            var device = DriveFixtures.Create();
            using (var workspace = Create(device))
            {
                var entry = Describe(DriveYaml);
                var proposal = workspace.GetProposal(null, entry);
                Task work = isConnecting ? workspace.RunYielding(() => workspace.Connect(Direct(entry))) :
                    (Task)workspace.RunYielding(() => workspace.Search(new SearchRequest(proposal, proposal.Interface, workspace.GetAdapters())));
                // As if nothing had begun.
                using (var idle = Create(DriveFixtures.Create()))
                    foreach (var command in Enum.GetValues(typeof(WorkspaceCommand)).Cast<WorkspaceCommand>().Where(c => c != WorkspaceCommand.Cancel))
                        Assert.Equal((command, idle.CanDo(command)), (command, workspace.CanDoAfterYielding(command)));
                var yielding = workspace.YieldToPerson();
                Run(workspace);
                await yielding;
                await work;
                Assert.Equal((ConnectionState.Offline, WorkspaceOperation.None), (workspace.Connection, workspace.Operation));
                Assert.Equal(0, device.OpenPorts);
                await OnlineFixtures.Connect(workspace);
            }
        }

        [Fact]
        public void BeingReservedLimitsNothingHere()
        {
            using (var workspace = Create(DriveFixtures.Create()))
            {
                workspace.IsReserved = true;
                Assert.Equal(MissingStep.None, workspace.CanDo(WorkspaceCommand.Connect));
            }
        }
    }
}
