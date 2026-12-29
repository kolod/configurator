using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.Core.Tests.Workspaces.OnlineFixtures;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>Story 6 with a device: single values are written after a confirmation (FR-017, FR-037 to FR-039, SC-006, SC-008).</summary>
    public class OnlineEditTests : TemporaryFolder
    {
        private readonly SimulatedDevice _device = DriveFixtures.Create();

        private string NewPath => Path.Combine(Folder, "new.dpar");

        private async Task<Workspace> Start(params string[] visible)
        {
            WriteDriveFile(ArchivePath, _device);
            var workspace = Create(_device);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            workspace.SetVisible(FindAll(workspace, visible));
            Run(workspace);
            _device.Requests.Clear();
            return workspace;
        }

        private static async Task<ChangePlan> Plan(Workspace workspace, string name, string text)
        {
            var result = workspace.SetValue(Find(workspace, name), text);
            Assert.True(result.IsAccepted, result.Reason);
            var planning = workspace.PlanChange(Find(workspace, name), result.ToWrite);
            Assert.Equal(WorkspaceOperation.Planning, workspace.Operation);
            Run(workspace);
            return await planning;
        }

        private static async Task<ChangeReport> Execute(Workspace workspace, ChangePlan plan, Decisions decisions = null)
        {
            var writing = workspace.Execute(ChangeFixtures.Confirm(plan, decisions));
            Assert.Equal(WorkspaceOperation.Writing, workspace.Operation);
            Run(workspace);
            return await writing;
        }

        private static async Task<ChangeReport> Change(Workspace workspace, string name, string text) => await Execute(workspace, await Plan(workspace, name, text));

        private static async Task Disconnect(Workspace workspace, bool discard = false)
        {
            var disconnecting = workspace.Disconnect(discard);
            Run(workspace);
            await disconnecting;
        }

        private static RowValue ValueOf(Workspace workspace, string name) => workspace.Values.Get(Find(workspace, name));

        private static string Changed(Workspace workspace) => string.Join(" ", workspace.GetChangedInDevice().Select(c => c.Item.Key + "=" + c.Text));

        private int Register(string key) => _device.Registers[ChangeFixtures.Register(key)];

        [Fact]
        public async Task NothingIsWrittenBeforeTheConfirmation()
        {
            var workspace = await Start("F1.01");
            var before = Register("F1.01");
            var plan = await Plan(workspace, "F1.01", "11");
            Assert.Equal((ChangeKind.Change, "F1.01", (long)before, 11L), (plan.Kind, ChangeFixtures.Keys(plan.Writes), plan.Writes[0].Present.Integer, plan.Writes[0].New.Integer));
            Assert.Empty(plan.NeededDecisions);
            Assert.Empty(_device.Writes);
            // Declined: nothing else happens.
            Run(workspace);
            Assert.Empty(_device.Writes);
            Assert.Equal((before.ToString(), RowMarks.None, PendingLoss.None), (TextOf(workspace, "F1.01"), ValueOf(workspace, "F1.01").Marks, workspace.PendingLoss));
        }

        [Fact]
        public async Task TheValueIsWrittenReadBackAndShown()
        {
            var workspace = await Start("F1.01", "F1.02");
            var file = File.ReadAllBytes(ArchivePath);
            var report = await Change(workspace, "F1.01", "11");
            Assert.Equal((ChangeEnd.Finished, "F1.01=Written"), (report.End, ChangeFixtures.Text(report)));
            Assert.Equal((1, 11), (_device.Writes.Count(), Register("F1.01")));
            var value = ValueOf(workspace, "F1.01");
            Assert.Equal(("11", RowState.Normal, RowMarks.Written), (value.Text, value.State, value.Marks));
            Assert.Equal(DeviceText.Get(WriteState.Written, "en"), value.Outcome);
            Assert.Equal(RowMarks.None, ValueOf(workspace, "F1.02").Marks);
            // Only the device was changed (FR-038).
            Assert.Equal(file, File.ReadAllBytes(ArchivePath));
            Assert.Single(workspace.File.Versions);
            Assert.Equal((0, PendingLoss.ChangedInDevice, "F1.01=11 %"), (workspace.EditCount, workspace.PendingLoss, Changed(workspace)));
            workspace.ReadAgain();
            Run(workspace);
            Assert.Equal(RowMarks.None, ValueOf(workspace, "F1.01").Marks);
        }

        [Fact]
        public async Task EveryEntryNeedsItsOwnConfirmation()
        {
            var workspace = await Start("F1.01", "F1.02");
            var plan = await Plan(workspace, "F1.01", "11");
            var confirmation = ChangeFixtures.Confirm(plan);
            var writing = workspace.Execute(confirmation);
            Run(workspace);
            await writing;
            var second = workspace.Execute(confirmation);
            Run(workspace);
            await Assert.ThrowsAsync<InvalidOperationException>(() => second);
            Assert.Single(_device.Writes);
        }

        [Fact]
        public async Task WorksWithoutAFile()
        {
            var workspace = Create(_device);
            await Connect(workspace);
            Assert.Equal(EditObstacle.None, workspace.FindObstacle(Find(workspace, "F1.01")));
            Assert.Equal(ChangeEnd.Finished, (await Change(workspace, "F1.01", "11")).End);
            Assert.Equal(11, Register("F1.01"));
        }

        [Theory]
        [InlineData("F0.05", "Vector")] // while the drive runs, or it is not known
        [InlineData("F1.01", "11")]
        public async Task EveryDecisionIsNeeded(string name, string text)
        {
            DriveFixtures.Set(_device, "F0.05", 0);
            var workspace = await Start();
            _device.Registers.Remove(ChangeFixtures.Register("F0.00")); // the model
            _device.Registers.Remove(ChangeFixtures.Register("U0.00")); // whether the drive runs
            var plan = await Plan(workspace, name, text);
            var needed = name == "F0.05" ? new[] { Decision.ModelConfirmed, Decision.UnknownConditionsAccepted } : new[] { Decision.ModelConfirmed };
            Assert.Equal(needed, plan.NeededDecisions);
            foreach (var decision in needed)
            {
                var result = plan.Confirm(new Decisions
                {
                    ModelConfirmed = decision != Decision.ModelConfirmed,
                    UnknownConditionsAccepted = decision == Decision.UnknownConditionsAccepted ? null : plan.Writes.Select(w => w.Item.Key).ToList()
                });
                Assert.Null(result.Confirmation);
                Assert.Equal(new[] { decision }, result.Missing);
            }

            Assert.Empty(_device.Writes);
        }

        [Fact]
        public async Task ARefusalShowsTheValueOfTheDevice()
        {
            var workspace = await Start("F1.01");
            var before = Register("F1.01").ToString();
            _device.OnWrite = (register, sent) => null;
            var report = await Change(workspace, "F1.01", "11");
            Assert.Equal((ChangeEnd.WriteFailed, "F1.01=Refused"), (report.End, ChangeFixtures.Text(report)));
            var value = ValueOf(workspace, "F1.01");
            Assert.Equal((before, RowMarks.NotWritten, PendingLoss.None), (value.Text, value.Marks, workspace.PendingLoss));
            Assert.NotEmpty(value.Outcome);
        }

        [Fact]
        public async Task ADeviceThatHoldsAnotherValueIsShown()
        {
            var workspace = await Start("F1.01");
            _device.OnWrite = (register, value) => 10;
            var report = await Change(workspace, "F1.01", "11");
            Assert.Equal("F1.01=Different", ChangeFixtures.Text(report));
            Assert.Equal(("10", RowMarks.NotWritten, "F1.01=10 %"), (TextOf(workspace, "F1.01"), ValueOf(workspace, "F1.01").Marks, Changed(workspace)));
        }

        [Fact]
        public async Task AValueChangedMeanwhileIsNotOverwritten()
        {
            var workspace = await Start("F1.01");
            var plan = await Plan(workspace, "F1.01", "11");
            DriveFixtures.Set(_device, "F1.01", 77);
            var report = await Execute(workspace, plan);
            Assert.Equal((ChangeEnd.ValuesChanged, 0, "77"), (report.End, _device.Writes.Count(), TextOf(workspace, "F1.01")));
            Assert.Equal((RowMarks.NotWritten, DeviceText.Get(report, "en")), (ValueOf(workspace, "F1.01").Marks, ValueOf(workspace, "F1.01").Outcome));
            Assert.Equal(PendingLoss.None, workspace.PendingLoss);
        }

        [Fact]
        public async Task DependingRowsAreReadAgain()
        {
            // F0.06 holds the decimals of F0.10 and F0.11.
            var workspace = await Start("F0.06", "F0.10", "F0.11", "F1.01");
            var plan = await Plan(workspace, "F0.06", "0.01 s");
            _device.OnWrite = (register, value) =>
            {
                DriveFixtures.Set(_device, "F0.10", 500);
                DriveFixtures.Set(_device, "F1.01", 500);
                _device.Requests.Clear();
                return value;
            };
            await Execute(workspace, plan);
            Assert.Equal(5m.ToString("F2"), TextOf(workspace, "F0.10"));
            // This one does not depend on it, and nothing is read continuously.
            Assert.NotEqual("500", TextOf(workspace, "F1.01"));
            Assert.DoesNotContain(_device.Requests, r => r.Register == ChangeFixtures.Register("F1.01"));
        }

        [Fact]
        public async Task TheNewScaleDecidesWhatIsWritten()
        {
            var workspace = await Start("F0.10");
            // Somebody changes the number of decimals at the panel of the device: 5.0 is no longer 50.
            var entry = workspace.SetValue(Find(workspace, "F0.10"), "5.0");
            DriveFixtures.Set(_device, "F0.06", 2);
            var planning = workspace.PlanChange(Find(workspace, "F0.10"), entry.ToWrite);
            Run(workspace);
            var plan = await planning;
            // The user sees before the confirmation what the device will understand.
            Assert.Equal(0.5m.ToString("F2") + " s", workspace.Values.Format(plan.Writes[0].Item, plan.Writes[0].New, plan.PlannedValues));
            Assert.Equal(RowState.Normal, ValueOf(workspace, "F0.10").State);
        }

        [Fact]
        public async Task ALimitOfAnotherParameterIsReadAgain()
        {
            // F0.07 limits F0.08. It is not visible, so it is not known.
            var workspace = await Start("F0.08");
            var plan = await Plan(workspace, "F0.08", "51");
            Assert.Equal(new[] { BlockReason.NothingToWrite }, plan.Blocks);
            var exclusion = Assert.Single(plan.Exclusions);
            Assert.Equal((ExclusionReason.InvalidValue, ValueReason.AboveMaximum), (exclusion.Reason, exclusion.Input.Reason));
            // Now it is known, but was changed at the device.
            DriveFixtures.Set(_device, "F0.07", 6000);
            Assert.Equal("F0.08", ChangeFixtures.Keys((await Plan(workspace, "F0.08", "51")).Writes));
            // A fixed limit refuses at once.
            _device.Requests.Clear();
            Assert.False(workspace.SetValue(Find(workspace, "F1.01"), "1001").IsAccepted);
            Assert.Empty(_device.Requests);
        }

        [Fact]
        public async Task ASecretStaysMasked()
        {
            var workspace = await Start("F0.21");
            Assert.True(workspace.GetEntryOffer(Find(workspace, "F0.21")).IsSecret);
            var plan = await Plan(workspace, "F0.21", "4711");
            Assert.Equal(RowValues.Mask, workspace.Values.Format(plan.Writes[0].Item, plan.Writes[0].New, plan.PlannedValues));
            await Execute(workspace, plan);
            Assert.Equal(4711, Register("F0.21"));
            var value = ValueOf(workspace, "F0.21");
            Assert.Equal((RowState.Masked, RowValues.Mask, "F0.21=" + RowValues.Mask), (value.State, value.Text, Changed(workspace)));
            Assert.DoesNotContain("4711", value.Outcome);
        }

        [Fact]
        public async Task TellsWhyARowCannotBeEdited()
        {
            var workspace = await Start();
            foreach (var (name, obstacle) in new[]
            {
                ("F0.02", EditObstacle.ReadOnly), ("F0.13", EditObstacle.NotWritable), ("F0.15", EditObstacle.NotWritable), ("F0.99", EditObstacle.None), ("F1.01", EditObstacle.None)
            })
                Assert.Equal(obstacle, workspace.FindObstacle(Find(workspace, name)));

            var result = workspace.SetValue(Find(workspace, "F1.01"), "11");
            var planning = workspace.PlanChange(Find(workspace, "F1.01"), result.ToWrite);
            Assert.Equal(EditObstacle.WaitForOperation, workspace.FindObstacle(Find(workspace, "F1.01")));
            workspace.Cancel();
            Run(workspace);
            Assert.Contains(BlockReason.ReadingInterrupted, (await planning).Blocks);
            _device.RemovedAfter = _device.Requests.Count;
            workspace.SetVisible(FindAll(workspace, "F1.01", "F1.02", "F1.03", "F1.04"));
            Run(workspace);
            Assert.Equal((ConnectionState.Lost, EditObstacle.Lost), (workspace.Connection, workspace.FindObstacle(Find(workspace, "F1.01"))));
        }

        [Fact]
        public async Task AWriteOnlyValueIsNotWaitedFor()
        {
            _device.Registers[0xF063] = 0;
            var workspace = await Start();
            var report = await Change(workspace, "F0.99", "5");
            Assert.Equal("F0.99=NotVerified", ChangeFixtures.Text(report));
            // It cannot be loaded into a file, so a question about it would be useless.
            Assert.Equal(PendingLoss.None, workspace.PendingLoss);
        }

        [Fact]
        public async Task NoWayOfLeavingLosesTheChangesWithoutAQuestion()
        {
            var workspace = await Start("F1.01");
            var saving = workspace.Save(SaveTarget.NewFile, NewPath);
            Assert.True((await saving).Succeeded);
            await Change(workspace, "F1.01", "11");
            await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.Disconnect());
            await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.Open(ArchivePath));
            Assert.Equal((ConnectionState.Online, PendingLoss.ChangedInDevice), (workspace.Connection, workspace.PendingLoss));
            // Another version is not affected, and neither is saving.
            Assert.True((await workspace.Save(SaveTarget.NewFile, Path.Combine(Folder, "copy.dpar"))).Succeeded);
            Assert.Equal("F1.01=11 %", Changed(workspace));

            // The user agreed; the connection is kept, because the description is the same.
            Assert.True((await workspace.Open(ArchivePath, discard: true)).Succeeded);
            Assert.Equal((ConnectionState.Online, PendingLoss.None), (workspace.Connection, workspace.PendingLoss));
            await Change(workspace, "F1.01", "12");
            await Disconnect(workspace, true);
            Assert.Equal((ConnectionState.Offline, PendingLoss.None, 0), (workspace.Connection, workspace.PendingLoss, _device.OpenPorts));
        }

        [Fact]
        public async Task OpeningTheFirstFileKeepsTheKnowledge()
        {
            WriteDriveFile(ArchivePath, _device);
            var workspace = Create(_device);
            await Connect(workspace);
            await Change(workspace, "F1.01", "11");
            await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.Open(ArchivePath));
            await workspace.Open(ArchivePath, discard: true);
            Assert.Equal("F1.01=11 %", Changed(workspace));
        }

        [Fact]
        public async Task LoadingBringsTheChangesIntoTheFile()
        {
            var workspace = await Start("F1.01");
            await Change(workspace, "F1.01", "11");
            var loading = workspace.Load("1");
            workspace.Cancel();
            Run(workspace);
            await loading;
            Assert.Equal(PendingLoss.ChangedInDevice, workspace.PendingLoss);
            loading = workspace.Load("1");
            Run(workspace);
            await loading;
            Assert.Equal(PendingLoss.LoadedValues, workspace.PendingLoss);
            // A later change is not in the loaded values.
            await Change(workspace, "F1.02", "12");
            Assert.True((await workspace.Save(SaveTarget.NewVersion)).Succeeded);
            Assert.Equal((11L, PendingLoss.ChangedInDevice, "F1.02=12"), (workspace.Version.Find(ArchiveFixtures.Key("F1.01")).Integer, workspace.PendingLoss, Changed(workspace)));
        }

        /// <summary>What was not reached is still only in the device.</summary>
        [Fact]
        public async Task ACancelledLoadingForgetsOnlyWhatItHasRead()
        {
            var workspace = await Start("F1.01");
            await Change(workspace, "F1.01", "11");
            await Change(workspace, "F9.01", "12");
            _device.Requests.Clear();
            _device.OnRequest = number =>
            {
                if (_device.Requests.Count == 12)
                    workspace.Cancel();
            };
            var loading = workspace.Load("1");
            Run(workspace);
            Assert.Equal(ReadEnd.Cancelled, (await loading).End);
            Assert.Equal(11, workspace.Loaded.Find(ArchiveFixtures.Key("F1.01")).Integer);
            Assert.Null(workspace.Loaded.Find(ArchiveFixtures.Key("F9.01")));
            Assert.Equal((PendingLoss.LoadedValues | PendingLoss.ChangedInDevice, "F9.01=12"), (workspace.PendingLoss, Changed(workspace)));
        }

        [Fact]
        public async Task LoadingTheFileIntoTheDeviceEndsTheDifference()
        {
            _device.Registers[0xF063] = 0;
            _device.Registers[0x2000] = 0;
            var workspace = await Start("F1.01");
            await Change(workspace, "F1.01", "11");
            await Change(workspace, "F0.20", "2");
            var planning = workspace.PlanRestore("1");
            Run(workspace);
            var writing = workspace.Execute(ChangeFixtures.Confirm(await planning, ChangeFixtures.Decide()));
            Run(workspace);
            await writing;
            // The dangerous one was not included, so it still differs.
            Assert.Equal("F0.20=2", Changed(workspace));
        }

        [Fact]
        public async Task AfterALossTheKnownValuesCanBeSaved()
        {
            var workspace = await Start("F1.01", "F0.21", "U0.01");
            Assert.Throws<InvalidOperationException>(() => workspace.KeepKnown());
            await Change(workspace, "F1.01", "11");
            _device.RemovedAfter = _device.Requests.Count;
            workspace.SetVisible(FindAll(workspace, "F1.02", "F1.03", "F1.04", "F1.05"));
            Run(workspace);
            Assert.Equal((ConnectionState.Lost, PendingLoss.ChangedInDevice, "F1.01=11 %"), (workspace.Connection, workspace.PendingLoss, Changed(workspace)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.Disconnect());

            workspace.Program = "1.2.3";
            workspace.KeepKnown();
            Assert.Equal(PendingLoss.LoadedValues, workspace.PendingLoss);
            Assert.False(workspace.Loaded.IsComplete);
            Assert.Contains(workspace.GetSaveOffer().Missing, m => m.Key.Key.ToString() == "F1.30");
            Assert.True((await workspace.Save(SaveTarget.NewVersion)).Succeeded);
            var saved = ParameterArchive.Open(ArchivePath).Value.Versions.Last();
            Assert.Equal((ValueOrigin.Device, "1.2.3", 11L, false, "SN-0042"), (saved.Origin, saved.Program, saved.Find(ArchiveFixtures.Key("F1.01")).Integer, saved.IsComplete, saved.Device.Serial));
            Assert.Null(saved.Find(ArchiveFixtures.Key("F1.30")));
            Assert.Equal(DriveFixtures.Expected(_device, DriveFixtures.Drive.Find("U0.01")), saved.Find(ArchiveFixtures.Key("U0.01"))); // measured
            await workspace.Disconnect();
        }

        [Fact]
        public async Task ConnectingAgainKeepsTheKnowledgeOnlyOfTheSameDevice()
        {
            foreach (var isOther in new[] { false, true })
            {
                var workspace = await Start("F1.01");
                await Change(workspace, "F1.01", isOther ? "12" : "11");
                workspace.CheckAdapter(new AdapterInfo[0]);
                Run(workspace);
                Assert.Equal(ConnectionState.Lost, workspace.Connection);
                if (isOther)
                    DriveFixtures.Set(_device, "F0.02", 0x4242);
                await Connect(workspace, workspace.LostRequest);
                Assert.Equal(isOther ? "" : "F1.01=11 %", Changed(workspace));
                await Disconnect(workspace, true);
                File.Delete(ArchivePath);
            }
        }

        [Fact]
        public async Task ALossWhileWritingIsRemembered()
        {
            var workspace = await Start("F1.01");
            var plan = await Plan(workspace, "F1.01", "11");
            _device.OnWrite = (register, value) =>
            {
                _device.RemovedAfter = _device.Requests.Count;
                return value;
            };
            var report = await Execute(workspace, plan);
            Assert.Equal((ChangeEnd.PortError, ConnectionState.Lost), (report.End, workspace.Connection));
            // Nobody knows whether the device has the value.
            Assert.Equal(("F1.01=", PendingLoss.ChangedInDevice), (Changed(workspace), workspace.PendingLoss));
        }

        [Fact]
        public async Task APlanBelongsToItsConnection()
        {
            var workspace = await Start("F1.01");
            var plan = await Plan(workspace, "F1.01", "11");
            await Assert.ThrowsAsync<ArgumentNullException>(() => workspace.PlanChange(Find(workspace, "F1.01"), null));
            await Disconnect(workspace);
            await AssertRefused<InvalidOperationException>(() => workspace.Execute(ChangeFixtures.Confirm(plan)));
            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            // The plan belongs to the connection before.
            await AssertRefused<ArgumentException>(() => workspace.Execute(ChangeFixtures.Confirm(plan)));
            Assert.Empty(_device.Writes);
        }

        /// <summary>The three rows that are shown, with a sign for each one that differs, and the value of the file.</summary>
        private static string Differences(Workspace workspace) => string.Join(" ", new[] { "F1.01", "F1.02", "U0.01" }.Select(n => (n, ValueOf(workspace, n)))
            .Where(v => v.Item2.IsDifferent).Select(v => v.n + "=" + v.Item2.FileValue?.Text));

        [Fact]
        public async Task WhatDiffersFromTheFileIsEmphasisedWithoutFurtherRequests()
        {
            var workspace = await Start();
            Assert.Equal("", Differences(workspace));
            foreach (var key in new[] { "F1.01", "U0.01" })
                DriveFixtures.Set(_device, key, 11);
            workspace.SetVisible(FindAll(workspace, "F1.01", "F1.02", "U0.01"));
            Assert.Equal("", Differences(workspace)); // still waiting
            Run(workspace);
            var file = workspace.Version.Find(ArchiveFixtures.Key("F1.01")).ToString();
            Assert.Equal("F1.01=" + file, Differences(workspace));
            // Nothing is counted, because only the visible rows are read.
            Assert.Equal((0, 0), (workspace.Rows.Differences, workspace.Rows.NotComparable));
            var requests = _device.Requests.Select(r => (r.Register, r.Value)).ToList();
            Assert.NotEmpty(requests);

            // Without a file the same requests, and nothing to compare with.
            var without = Create(_device);
            await Disconnect(workspace);
            Assert.False(ValueOf(workspace, "F1.01").IsDifferent);
            await Connect(without, Direct(Describe(DriveYaml)));
            _device.Requests.Clear();
            without.SetVisible(FindAll(without, "F1.01", "F1.02", "U0.01"));
            Run(without);
            Assert.Equal("", Differences(without));
            Assert.Equal(requests, _device.Requests.Select(r => (r.Register, r.Value)));
            await Disconnect(without);
        }

        [Fact]
        public async Task TheDifferenceFollowsTheDisplayAndTheDevice()
        {
            var workspace = await Start();
            var file = workspace.Version.Find(ArchiveFixtures.Key("F1.01")).ToString();
            foreach (var key in new[] { "F1.01", "U0.01" })
                DriveFixtures.Set(_device, key, 11);
            workspace.SetVisible(FindAll(workspace, "F1.01", "F1.02", "U0.01"));
            Run(workspace);

            workspace.Show(WorkspaceDisplay.FileAndDevice);
            Assert.Equal("F1.01=", Differences(workspace));
            var offer = workspace.GetComparisonOffer();
            workspace.Compare(offer.First, offer.Second);
            Assert.Equal("F1.01=", Differences(workspace));
            workspace.SetComparisonMode(ComparisonMode.Everything);
            Assert.Equal("F1.01= U0.01=", Differences(workspace));
            workspace.Show(WorkspaceDisplay.Values);
            Assert.Equal("F1.01=" + file, Differences(workspace));

            workspace.ReadAgain();
            Assert.Equal("", Differences(workspace));
            Run(workspace);
            Assert.Equal("F1.01=" + file, Differences(workspace));

            // The old value stays emphasised after a loss, but not while it is read again.
            workspace.CheckAdapter(new AdapterInfo[0]);
            Run(workspace);
            Assert.Equal((ConnectionState.Lost, RowState.Old), (workspace.Connection, ValueOf(workspace, "F1.01").State));
            Assert.Equal("F1.01=" + file, Differences(workspace));
            workspace.Show(WorkspaceDisplay.FileAndDevice);
            Assert.Equal("F1.01=", Differences(workspace));
            workspace.Show(WorkspaceDisplay.Values);
            Assert.Equal("F1.01=" + file, Differences(workspace));
            var connecting = workspace.Connect(workspace.LostRequest);
            workspace.Worker.RunNext();
            await connecting;
            Assert.Equal((RowState.Waiting, ""), (ValueOf(workspace, "F1.01").State, Differences(workspace)));
            Run(workspace);
            Assert.Equal("F1.01=" + file, Differences(workspace));

            await Change(workspace, "F1.02", "12");
            Run(workspace);
            Assert.StartsWith("F1.01=" + file + " F1.02=", Differences(workspace));
            await Change(workspace, "F1.01", file);
            Run(workspace);
            Assert.StartsWith("F1.02=", Differences(workspace));
        }

        [Fact]
        public async Task ChangesOfTheFileThatAreNotSavedCount()
        {
            WriteDriveFile(ArchivePath, _device);
            var workspace = Create(_device);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            Assert.True(workspace.SetValue(Find(workspace, "F1.01"), "7").IsAccepted);
            Assert.False(ValueOf(workspace, "F1.01").IsDifferent);
            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            workspace.SetVisible(FindAll(workspace, "F1.01", "F1.02", "U0.01"));
            Run(workspace);
            Assert.Equal("F1.01=7", Differences(workspace));
            Assert.Equal(RowMarks.Edited, ValueOf(workspace, "F1.01").FileValue.Marks);
            workspace.UndoAll();
            Assert.Equal("", Differences(workspace));
        }
    }
}
