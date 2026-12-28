using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.Core.Tests.Workspaces.OnlineFixtures;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>In what order the rows are read (FR-016, FR-017, research R-4 and R-5).</summary>
    public class DeviceWorkerTests
    {
        private readonly SimulatedDevice _device = DriveFixtures.Create();

        private async Task<Workspace> Connect()
        {
            var workspace = Create(_device);
            await OnlineFixtures.Connect(workspace);
            _device.Requests.Clear();
            return workspace;
        }

        /// <summary>The registers that were asked for, each as often as it was.</summary>
        private List<int> Asked => _device.Requests.SelectMany(r => Enumerable.Range(r.Register, r.Value)).ToList();

        private static int Register(string name) => DriveFixtures.Address(DriveFixtures.Drive.Find(name)).Register;

        private void Expect(params string[] names) => Assert.Equal(names.Select(Register).OrderBy(r => r), Asked.OrderBy(r => r));

        [Fact]
        public async Task ReadsOnlyTheVisibleRowsAndEachOnce()
        {
            var workspace = await Connect();
            Assert.Equal(0, Run(workspace));
            workspace.SetVisible(FindAll(workspace, "F1.00", "F1.01", "F1.02"));
            Assert.Equal(RowState.Waiting, workspace.Values.Get(Find(workspace, "F1.00")).State);
            Assert.Equal(RowState.NotRead, workspace.Values.Get(Find(workspace, "F1.05")).State);
            Assert.Equal(1, Run(workspace));
            Expect("F1.00", "F1.01", "F1.02");
            foreach (var name in new[] { "F1.00", "F1.01", "F1.02" })
                Assert.Equal(DriveFixtures.Expected(_device, DriveFixtures.Drive.Find(name)), workspace.Values.Source.Find(Find(workspace, name).Key));

            // Rows that are shown again keep their values.
            workspace.SetVisible(FindAll(workspace, "F1.02", "F1.03"));
            Run(workspace);
            Expect("F1.00", "F1.01", "F1.02", "F1.03");
            Assert.Empty(_device.Writes);
        }

        [Fact]
        public async Task ReadsAtMostFourRowsInOneStep()
        {
            var workspace = await Connect();
            var names = Enumerable.Range(10, 10).Select(n => "F1." + n).ToArray();
            workspace.SetVisible(FindAll(workspace, names));
            var steps = new List<int>();
            while (workspace.Worker.RunNext())
                steps.Add(names.Count(n => workspace.Values.Get(Find(workspace, n)).State == RowState.Normal));
            Assert.Equal(new[] { 4, 8, 10 }, steps);
        }

        [Fact]
        public async Task ARowThatLeftTheViewIsNotRead()
        {
            var workspace = await Connect();
            workspace.SetVisible(FindAll(workspace, Enumerable.Range(10, 9).Select(n => "F1." + n).ToArray()));
            Assert.True(workspace.Worker.RunNext());
            workspace.SetVisible(FindAll(workspace, "F1.32", "F1.33"));
            Run(workspace);
            Expect("F1.10", "F1.11", "F1.12", "F1.13", "F1.32", "F1.33");
            Assert.Equal(RowState.NotRead, workspace.Values.Get(Find(workspace, "F1.15")).State);
        }

        [Fact]
        public async Task ReadsTheScaleWithTheRow()
        {
            var workspace = await Connect();
            workspace.SetVisible(FindAll(workspace, "F0.10"));
            Assert.True(workspace.Worker.RunNext());
            Expect("F0.06", "F0.10");
            Assert.Equal(RowState.Normal, workspace.Values.Get(Find(workspace, "F0.10")).State);
        }

        [Fact]
        public async Task ReadsWhatDecidesWhetherTheRowIsHidden()
        {
            var device = new SimulatedDevice(new ModbusRtuConnection(9600, DriveFixtures.Settings.Frame, 1));
            foreach (var register in new[] { 0, 1, 2, 3, 10, 11, 12, 20, 21, 30, 31, 32 })
                device.Registers[register] = 1;
            var workspace = Create(device);
            await OnlineFixtures.Connect(workspace, Direct(Describe(WorkspaceFixtures.Yaml), device.Connection));
            device.Requests.Clear();
            workspace.SetVisible(FindAll(workspace, "B2"));
            Run(workspace);
            Assert.Equal(new[] { 0, 1 }, device.Requests.SelectMany(r => Enumerable.Range(r.Register, r.Value)).OrderBy(r => r));
            Assert.False(Find(workspace, "B2").IsHidden);

            // "Read again" also asks for the condition, and the row disappears.
            device.Registers[0] = 0;
            workspace.ReadAgain();
            Assert.Equal(RowState.Waiting, workspace.Values.Get(Find(workspace, "B2")).State);
            Run(workspace);
            Assert.DoesNotContain(workspace.Rows.Rows, r => r.ToString() == "B2");
            Assert.Empty(device.Writes);
        }

        [Fact]
        public async Task ReadsTheVisibleRowsAgainOnRequest()
        {
            var workspace = await Connect();
            workspace.SetVisible(FindAll(workspace, "F1.00"));
            Run(workspace);
            workspace.SetVisible(FindAll(workspace, "F1.01"));
            Run(workspace);
            _device.Requests.Clear();
            DriveFixtures.Set(_device, "F1.00", 77);
            DriveFixtures.Set(_device, "F1.01", 78);
            workspace.ReadAgain();
            Assert.Equal("…", TextOf(workspace, "F1.01"));
            Assert.Equal(2, Run(workspace));
            Expect("F1.01");
            Assert.Equal("78", TextOf(workspace, "F1.01"));
            Assert.NotEqual("7.7", TextOf(workspace, "F1.00"));
        }

        [Fact]
        public async Task ReadingAgainIsDoneBeforeFurtherRows()
        {
            var workspace = await Connect();
            workspace.SetVisible(FindAll(workspace, Enumerable.Range(10, 9).Select(n => "F1." + n).ToArray()));
            Assert.True(workspace.Worker.RunNext());
            _device.Requests.Clear();
            workspace.ReadAgain();
            Assert.True(workspace.Worker.RunNext());
            Assert.Empty(_device.Requests);
            Assert.True(workspace.Worker.RunNext());
            Expect("F1.10", "F1.11", "F1.12", "F1.13");
        }

        [Fact]
        public async Task ARefusedRowHasAReasonAndIsNotAskedAgain()
        {
            var workspace = await Connect();
            _device.Registers.Remove(Register("F1.01"));
            workspace.SetVisible(FindAll(workspace, "F0.99", "F1.00", "F1.01", "U0.02"));
            Run(workspace);
            Assert.Equal(RowState.Unread, workspace.Values.Get(Find(workspace, "F1.01")).State);
            Assert.Equal(DeviceText.Get(UnreadReason.Rejected, "en"), TextOf(workspace, "F1.01"));
            Assert.Equal(DeviceText.Get(UnreadReason.WriteOnly, "en"), TextOf(workspace, "F0.99"));
            Assert.Equal(DeviceText.Get(UnreadReason.Unsupported, "en"), TextOf(workspace, "U0.02"));
            Assert.Equal(RowState.Normal, workspace.Values.Get(Find(workspace, "F1.00")).State);
            var count = _device.Requests.Count;
            workspace.SetVisible(FindAll(workspace, "F1.01", "F1.02"));
            workspace.SetVisible(FindAll(workspace, "F1.01"));
            Assert.Equal(0, Run(workspace));
            Assert.Equal(count, _device.Requests.Count);
        }

        [Fact]
        public async Task RemembersThatJointRequestsAreIgnored()
        {
            var workspace = await Connect();
            _device.IgnoresJointReads = true;
            workspace.SetVisible(FindAll(workspace, Enumerable.Range(10, 9).Select(n => "F1." + n).ToArray()));
            Run(workspace);
            Assert.Equal(ConnectionState.Online, workspace.Connection);
            Assert.All(FindAll(workspace, "F1.10", "F1.18"), r => Assert.Equal(RowState.Normal, workspace.Values.Get(r).State));
            // The first joint request with its repetitions, and none after that.
            Assert.Equal(3, _device.Requests.Count(r => r.Value > 1));
            Assert.Equal(9, _device.Requests.Count(r => r.Value == 1));
        }

        [Fact]
        public async Task ASilentDeviceIsLostAfterThreeRequests()
        {
            var workspace = await Connect();
            _device.IsAbsent = true;
            workspace.SetVisible(FindAll(workspace, Enumerable.Range(10, 20).Where(n => n != 20).Select(n => "F1." + n).ToArray()));
            Run(workspace);
            Assert.Equal(ConnectionState.Lost, workspace.Connection);
            Assert.True(_device.Requests.Count <= 9, _device.Requests.Count.ToString());
            Assert.Equal(ExchangeKind.NoAnswer, workspace.LossReason.Kind);
            Assert.Equal(0, _device.OpenPorts);
            // The four rows that were asked for say so; nothing is claimed about the others.
            var states = workspace.Rows.Rows.Where(r => r.Key != null).Select(r => workspace.Values.Get(r)).Where(v => v.State != RowState.NotRead).ToList();
            Assert.Equal(4, states.Count);
            Assert.All(states, v => Assert.Equal(DeviceText.Get(UnreadReason.Timeout, "en"), v.Text));
        }

        /// <summary>SC-002 with the answer times of a real converter: 9600 baud would be slower, 38400 is its setting.</summary>
        [Fact]
        public async Task ThirtyRowsAreThereInFiveSeconds()
        {
            _device.AnswerMs = 50;
            var workspace = await Connect();
            var names = workspace.Rows.Rows.Where(r => r.Item != null).Take(30).ToList();
            var start = _device.Clock.Elapsed;
            TimeSpan? first = null;
            workspace.Changed += (sender, e) =>
            {
                if (first == null && names.Any(r => workspace.Values.Get(r).State == RowState.Normal))
                    first = _device.Clock.Elapsed - start;
            };
            workspace.SetVisible(names);
            Run(workspace);
            Assert.All(names, r => Assert.DoesNotContain(workspace.Values.Get(r).State, new[] { RowState.Waiting, RowState.NotRead }));
            Assert.True(first < TimeSpan.FromSeconds(1), first.ToString());
            Assert.True(_device.Clock.Elapsed - start < TimeSpan.FromSeconds(5), (_device.Clock.Elapsed - start).ToString());
        }

        [Fact]
        public async Task OnlyOneOperationAtATime()
        {
            var workspace = Create(_device);
            var request = Direct(Describe(DriveYaml));
            Assert.Throws<InvalidOperationException>(() => workspace.ReadAgain());
            var connecting = workspace.Connect(request);
            Assert.Equal((ConnectionState.Connecting, WorkspaceOperation.Connecting), (workspace.Connection, workspace.Operation));
            Assert.Equal(MissingStep.WaitForOperation, workspace.CanDo(WorkspaceCommand.Open));
            Assert.Equal(MissingStep.WaitForOperation, workspace.CanDo(WorkspaceCommand.Connect));
            Assert.Equal(MissingStep.None, workspace.CanDo(WorkspaceCommand.Cancel));
            await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.Connect(request));
            await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.Open("other"));
            Run(workspace);
            Assert.True((await connecting).Succeeded);
            Assert.Equal(MissingStep.Disconnect, workspace.CanDo(WorkspaceCommand.Connect));
            Assert.Equal(MissingStep.OpenFile, workspace.CanDo(WorkspaceCommand.ShowFileAndDevice));
            Assert.Equal(MissingStep.None, workspace.CanDo(WorkspaceCommand.ReadAgain));
            Assert.Equal(MissingStep.WaitForOperation, workspace.CanDo(WorkspaceCommand.Cancel));
        }
    }
}
