using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.Core.Tests.Workspaces.OnlineFixtures;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>Story 5: a version is written after the list was shown and confirmed (FR-031 to FR-035, SC-006).</summary>
    public class LoadIntoDeviceTests : TemporaryFolder
    {
        private readonly SimulatedDevice _device = ChangeFixtures.CreateLockable();

        /// <summary>Online with a file whose version 1 differs from the device in F1.01, F1.02 and three marked items.</summary>
        private async Task<Workspace> Start()
        {
            WriteDriveFile(ArchivePath, _device);
            var workspace = Create(_device);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            foreach (var key in new[] { "F1.01", "F1.02", "F0.20", "F0.23" })
                DriveFixtures.Set(_device, key, 2);
            _device.Requests.Clear();
            return workspace;
        }

        private static async Task<ChangePlan> Plan(Workspace workspace)
        {
            var planning = workspace.PlanRestore("1.2.3");
            Assert.Equal(WorkspaceOperation.Planning, workspace.Operation);
            Run(workspace);
            var plan = await planning;
            Assert.Equal(WorkspaceOperation.None, workspace.Operation);
            return plan;
        }

        private static async Task<ChangeReport> Execute(Workspace workspace, ChangePlan plan, Decisions decisions = null)
        {
            var writing = workspace.Execute(ChangeFixtures.Confirm(plan, decisions ?? ChangeFixtures.Decide()));
            Assert.Equal(WorkspaceOperation.Writing, workspace.Operation);
            Run(workspace);
            var report = await writing;
            Assert.Equal(WorkspaceOperation.None, workspace.Operation);
            return report;
        }

        private static string Describe(ChangePlan plan) => string.Join("; ",
            plan.Writes.Select(w => $"{w.Item.Key}:{w.Present}>{w.New}:{w.Condition}")
                .Concat(plan.Exclusions.Select(e => $"{e.Key}={e.Reason}"))
                .Concat(plan.Blocks.Select(b => b.ToString())).Concat(plan.NeededDecisions.Select(d => d.ToString()))
                .Concat(plan.Compared.Select(i => i.Key.ToString())).Concat(new[] { plan.EqualCount.ToString(), plan.Device.Serial, plan.Identity.State.ToString() }));

        [Fact]
        public async Task TellsTheMissingStep()
        {
            var workspace = Create(_device);
            Assert.Equal(MissingStep.OpenFile, workspace.CanDo(WorkspaceCommand.LoadInto));
            await Connect(workspace);
            Assert.Equal(MissingStep.OpenFile, workspace.CanDo(WorkspaceCommand.LoadInto));
            await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.PlanRestore("1"));
            var disconnecting = workspace.Disconnect();
            Run(workspace);
            await disconnecting;

            WriteDriveFile(ArchivePath, _device);
            await workspace.Open(ArchivePath);
            Assert.Equal(MissingStep.Connect, workspace.CanDo(WorkspaceCommand.LoadInto));
            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            Assert.Equal(MissingStep.None, workspace.CanDo(WorkspaceCommand.LoadInto));
            var planning = workspace.PlanRestore("1");
            Assert.Equal(MissingStep.WaitForOperation, workspace.CanDo(WorkspaceCommand.LoadInto));
            Run(workspace);
            await planning;
        }

        [Fact]
        public async Task NothingIsWrittenBeforeTheConfirmation()
        {
            var workspace = await Start();
            var file = File.ReadAllBytes(ArchivePath);
            var plan = await Plan(workspace);
            Assert.Equal("F1.01 F1.02", ChangeFixtures.Keys(plan.Writes));
            Assert.Same(workspace.Version, plan.Version);
            ChangePlanner.WithIncluded(plan, new[] { ArchiveFixtures.Key("F0.20") });
            Run(workspace);
            Assert.Empty(_device.Writes);
            Assert.Equal(file, File.ReadAllBytes(ArchivePath));
        }

        [Fact]
        public async Task EveryDecisionIsNeeded()
        {
            WriteDriveFile(ArchivePath, _device);
            _device.Registers.Remove(ChangeFixtures.Register("F0.00")); // the model
            _device.Registers.Remove(ChangeFixtures.Register("U0.00")); // whether the drive runs
            DriveFixtures.Set(_device, "F0.02", 0x4242); // the serial number
            DriveFixtures.Set(_device, "F1.04", 2);
            var workspace = Create(_device);
            await workspace.Open(ArchivePath);
            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            var plan = await Plan(workspace);
            Assert.Equal(Enum.GetValues(typeof(Decision)).Cast<Decision>().Where(d => d != Decision.CopyDeclined && d != Decision.ConverterAccepted).OrderBy(d => d), plan.NeededDecisions.OrderBy(d => d));

            foreach (var missing in plan.NeededDecisions)
            {
                var decisions = CreateAll();
                switch (missing)
                {
                    case Decision.ModelConfirmed: decisions.ModelConfirmed = false; break;
                    case Decision.OtherDeviceAccepted: decisions.OtherDeviceAccepted = false; break;
                    case Decision.UnknownConditionsAccepted: decisions.UnknownConditionsAccepted = null; break;
                    case Decision.IncompleteCopyAccepted: decisions.IncompleteCopyAccepted = false; break;
                    default: decisions.Passwords = null; break;
                }

                var result = plan.Confirm(decisions);
                Assert.Null(result.Confirmation);
                Assert.Equal(new[] { missing }, result.Missing);
                await AssertRefused<ArgumentNullException>(() => workspace.Execute(result.Confirmation));
            }

            Assert.Empty(_device.Writes);
            var report = await Execute(workspace, plan, CreateAll());
            Assert.Equal((ChangeEnd.Finished, "F1.04=Written"), (report.End, ChangeFixtures.Text(report)));

            Decisions CreateAll()
            {
                var decisions = ChangeFixtures.Decide();
                decisions.ModelConfirmed = decisions.OtherDeviceAccepted = true;
                decisions.UnknownConditionsAccepted = plan.Writes.Select(w => w.Item.Key).ToList();
                return decisions;
            }
        }

        [Theory]
        [InlineData("")]
        [InlineData("F0.20")]
        [InlineData("F0.23")]
        [InlineData("F0.20 F0.23")]
        public async Task IncludingMarkedItemsNeedsNoRequest(string include)
        {
            var workspace = await Start();
            var keys = include.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var plan = await Plan(workspace);
            var before = Describe(plan);
            Assert.Contains("F0.20=Dangerous", before);
            Assert.Contains("F0.23=Communication", before);
            var requests = _device.Requests.Count;
            var second = ChangePlanner.WithIncluded(plan, keys.Select(ArchiveFixtures.Key));
            Assert.Equal(requests, _device.Requests.Count);
            Assert.Equal(before, Describe(plan));
            Assert.Same(plan.Copy, second.Copy);
            Assert.Equal(2 + keys.Length, second.Writes.Count);

            using (var session = DriveFixtures.Open(_device))
                Assert.Equal(Describe(ChangeFixtures.PlanRestore(session, workspace.Version, keys)), Describe(second));
            // A choice can be taken back.
            Assert.Equal(before, Describe(ChangePlanner.WithIncluded(second, null)));
        }

        [Fact]
        public async Task OnlyAPlanOfARestoreCanBeExtended()
        {
            await Start();
            using (var session = DriveFixtures.Open(_device))
            {
                Assert.Throws<ArgumentException>(() => ChangePlanner.WithIncluded(ChangeFixtures.Plan(session, ("F1.01", 3)), null));
                Assert.Throws<ArgumentNullException>(() => ChangePlanner.WithIncluded(null, null));
            }
        }

        [Fact]
        public async Task TheChosenVersionStaysChosenAndTheTableIsReadAgain()
        {
            var workspace = await Start();
            workspace.SetVisible(FindAll(workspace, "F1.01", "F1.03"));
            Run(workspace);
            Assert.Equal("2 %", workspace.Values.Get(Find(workspace, "F1.01")).Text + " " + workspace.Values.Get(Find(workspace, "F1.01")).Unit);
            var plan = await Plan(workspace);
            // Writing one value changes another one.
            _device.OnWrite = (register, value) =>
            {
                if (register == ChangeFixtures.Register("F1.02"))
                    DriveFixtures.Set(_device, "F1.03", 123);
                return value;
            };
            var changes = WorkspaceChange.None;
            workspace.Changed += (sender, e) => changes |= e.Change;
            var report = await Execute(workspace, plan);

            Assert.Equal(ChangeEnd.DifferencesFound, report.End);
            Assert.Equal("F1.03", report.Differences.Single().Key.ToString());
            Assert.Equal(2, report.CopyNumber);
            Assert.True(changes.HasFlag(WorkspaceChange.Version | WorkspaceChange.Values | WorkspaceChange.Progress));
            Assert.Null(workspace.Progress);
            Assert.Equal((1, 2), (workspace.Version.Number, workspace.File.Versions.Count));
            Assert.Same(workspace.File.Versions[0], workspace.Version);
            Assert.Equal(ValueOrigin.BeforeRestore, workspace.File.Versions[1].Origin);
            Assert.Equal("1.2.3", workspace.File.Versions[1].Program);
            Assert.Equal(2, workspace.File.Versions[1].Find(ArchiveFixtures.Key("F1.01")).Integer);

            Assert.Equal(DriveFixtures.Expected(_device, DriveFixtures.Drive.Find("F1.01")).Integer.ToString(), TextOf(workspace, "F1.01"));
            Assert.Equal(1.23m.ToString("F2"), TextOf(workspace, "F1.03"));
            Assert.Equal(RowState.Normal, workspace.Values.Get(Find(workspace, "F1.03")).State);
            // It was written while it was not visible.
            Assert.Equal(_device.Registers[ChangeFixtures.Register("F1.02")].ToString(), TextOf(workspace, "F1.02"));

            // The file is not stale: another copy can be saved.
            DriveFixtures.Set(_device, "F1.01", 5);
            Assert.Equal(3, (await Execute(workspace, await Plan(workspace))).CopyNumber);
        }

        [Fact]
        public async Task AComparisonIsReadAgainAfterWriting()
        {
            var workspace = await Start();
            workspace.Compare(ComparisonSource.Device, workspace.GetComparisonOffer().First);
            Run(workspace);
            Assert.True(workspace.Rows.Differences > 2);
            var before = workspace.Rows.Differences;
            await Execute(workspace, await Plan(workspace));
            Assert.Null(workspace.ComparisonProgress);
            Assert.Equal(before - 2, workspace.Rows.Differences);
            Assert.Same(workspace.File, workspace.SecondSource.File);
        }

        [Fact]
        public async Task TheCopyCanBeDeclined()
        {
            var workspace = await Start();
            var report = await Execute(workspace, await Plan(workspace), ChangeFixtures.Decide(true));
            Assert.Equal((ChangeEnd.Finished, (int?)null), (report.End, report.CopyNumber));
            Assert.Single(workspace.File.Versions);
            Assert.Single(ParameterArchive.Open(ArchivePath).Value.Versions);
        }

        [Fact]
        public async Task WithoutTheCopyNothingIsWritten()
        {
            var workspace = await Start();
            var plan = await Plan(workspace);
            File.WriteAllText(ArchivePath + ".tmp", "another program is saving");
            var report = await Execute(workspace, plan);
            Assert.Equal(ChangeEnd.CopyFailed, report.End);
            Assert.IsType<ArchiveSaveException>(report.CopyError);
            Assert.Empty(_device.Writes);
            Assert.Single(workspace.File.Versions);
            Assert.Equal(ConnectionState.Online, workspace.Connection);
        }

        [Fact]
        public async Task ACancellationGivesAReport()
        {
            var workspace = await Start();
            var plan = await Plan(workspace);
            _device.OnWrite = (register, value) =>
            {
                if (register == ChangeFixtures.Register("F1.01"))
                {
                    workspace.Cancel();
                    Assert.Equal(MissingStep.WaitForOperation, workspace.CanDo(WorkspaceCommand.Cancel));
                }

                return value;
            };
            var report = await Execute(workspace, plan);
            Assert.Equal((ChangeEnd.Cancelled, "F1.01=Unknown F1.02=NotAttempted"), (report.End, ChangeFixtures.Text(report)));
            Assert.Equal(ConnectionState.Online, workspace.Connection);
            Assert.Equal(2, workspace.File.Versions.Count);
            // What is not known is read again.
            workspace.SetVisible(FindAll(workspace, "F1.01"));
            Run(workspace);
            Assert.Equal(_device.Registers[ChangeFixtures.Register("F1.01")].ToString(), TextOf(workspace, "F1.01"));
        }

        [Fact]
        public async Task PlanningCanBeCancelled()
        {
            var workspace = await Start();
            var planning = workspace.PlanRestore("1");
            workspace.Cancel();
            Run(workspace);
            var plan = await planning;
            Assert.Equal((ReadEnd.Cancelled, ConnectionState.Online), (plan.ReadEnd, workspace.Connection));
            Assert.Contains(BlockReason.ReadingInterrupted, plan.Blocks);
            Assert.Equal(MissingStep.None, workspace.CanDo(WorkspaceCommand.LoadInto));
        }

        [Fact]
        public async Task ALossGivesAReport()
        {
            var workspace = await Start();
            var plan = await Plan(workspace);
            _device.OnWrite = (register, value) =>
            {
                _device.RemovedAfter = register == ChangeFixtures.Register("F1.02") ? _device.Requests.Count : (int?)null;
                return value;
            };
            var report = await Execute(workspace, plan);
            Assert.Equal((ChangeEnd.PortError, "F1.01=Written"), (report.End, ChangeFixtures.Text(report).Split(' ')[0]));
            Assert.Equal((ConnectionState.Lost, 0), (workspace.Connection, _device.OpenPorts));
            Assert.Equal(ExchangeKind.PortError, workspace.LossReason.Kind);
            Assert.Equal(RowState.Old, workspace.Values.Get(Find(workspace, "F1.01")).State);
            Assert.NotNull(workspace.LostRequest);
        }

        [Fact]
        public async Task DisconnectingWhileWritingGivesTheReportFirst()
        {
            var workspace = await Start();
            var plan = await Plan(workspace);
            Task disconnecting = null;
            _device.OnWrite = (register, value) =>
            {
                disconnecting = disconnecting ?? workspace.Disconnect();
                return value;
            };
            var writing = workspace.Execute(ChangeFixtures.Confirm(plan, ChangeFixtures.Decide()));
            var isFirst = false;
            var reported = writing.ContinueWith(t => isFirst = !disconnecting.IsCompleted, TaskContinuationOptions.ExecuteSynchronously);
            Run(workspace);
            await reported;
            Assert.True(isFirst);
            Assert.Equal(ChangeEnd.Cancelled, (await writing).End);
            await disconnecting;
            Assert.Equal((ConnectionState.Offline, 0), (workspace.Connection, _device.OpenPorts));
            Assert.Equal((1, 2), (workspace.Version.Number, workspace.File.Versions.Count));
        }

        [Fact]
        public async Task NewCommunicationSettingsEndTheConnection()
        {
            var workspace = await Start();
            var plan = ChangePlanner.WithIncluded(await Plan(workspace), new[] { ArchiveFixtures.Key("F0.23") });
            _device.OnWrite = (register, value) =>
            {
                if (register == ChangeFixtures.Register("F0.23"))
                    _device.Connection = new ModbusRtuConnection(19200, DriveFixtures.Settings.Frame, 1);
                return value;
            };
            var report = await Execute(workspace, plan);
            Assert.Equal(Reconnection.Now, report.Reconnection);
            Assert.Equal(ConnectionState.Lost, workspace.Connection);
            // Trying the former settings again would be useless, but they are the ones to correct.
            Assert.Null(workspace.LostRequest);
            var proposal = workspace.GetProposal(null);
            Assert.Equal((DriveFixtures.Settings, "COM7"), ((ModbusRtuConnection)proposal.Saved.Settings, proposal.Saved.Adapter.LastPort));

            await Connect(workspace, Direct(proposal.Description, _device.Connection));
            workspace.CheckAdapter(new AdapterInfo[0]);
            Run(workspace);
            Assert.Equal(19200, ((ModbusRtuConnection)workspace.LostRequest.Attempt.Settings).BaudRate);
        }

        [Fact]
        public async Task CommunicationSettingsMayTakeEffectLater()
        {
            var workspace = await Start();
            var plan = ChangePlanner.WithIncluded(await Plan(workspace), new[] { ArchiveFixtures.Key("F0.23") });
            var report = await Execute(workspace, plan);
            Assert.Equal((ChangeEnd.Finished, Reconnection.Later), (report.End, report.Reconnection));
            Assert.Equal(ConnectionState.Online, workspace.Connection);
        }

        [Fact]
        public async Task AConfirmationIsOnlyForItsConnectionAndVersion()
        {
            var workspace = await Start();
            var confirmation = ChangeFixtures.Confirm(await Plan(workspace), ChangeFixtures.Decide());
            using (var session = DriveFixtures.Open(_device))
            {
                var foreign = ChangeFixtures.Confirm(ChangeFixtures.PlanRestore(session, workspace.Version), ChangeFixtures.Decide());
                await AssertRefused<ArgumentException>(() => workspace.Execute(foreign));
            }

            await Execute(workspace, confirmation.Plan);
            workspace.SelectVersion(2);
            await AssertRefused<ArgumentException>(() => workspace.Execute(confirmation));
            Assert.Equal(WorkspaceOperation.None, workspace.Operation);
        }

        [Fact]
        public async Task AConnectionThatEndsBeforeGivesNoReport()
        {
            var workspace = await Start();
            var plan = await Plan(workspace);
            _device.Requests.Clear();
            workspace.CheckAdapter(new AdapterInfo[0]);
            var writing = workspace.Execute(ChangeFixtures.Confirm(plan, ChangeFixtures.Decide()));
            Run(workspace);
            Assert.Null(await writing);
            Assert.Empty(_device.Requests);
            Assert.Equal(ConnectionState.Lost, workspace.Connection);
        }

        [Theory]
        [InlineData("23166", true)]
        [InlineData(" 23166 ", true)]
        [InlineData("65535", true)]
        [InlineData("65536", false)]
        [InlineData("-1", false)]
        [InlineData("1.5", false)]
        [InlineData("", false)]
        [InlineData("abc", false)]
        [InlineData(null, false)]
        public async Task APasswordMustFitTheStep(string text, bool fits)
        {
            var plan = await Plan(await Start());
            var value = plan.ReadPassword(plan.Unlock.Single(), text);
            Assert.Equal(fits, value != null);
            if (fits)
                Assert.Equal(RawValue.FromInteger(int.Parse(text)), value);
        }
    }
}
