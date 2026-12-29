using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.Core.Tests.Workspaces.OnlineFixtures;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>Story 6 without a device: changes stay in memory until they are saved (FR-003, FR-004, FR-006, FR-036).</summary>
    public class OfflineEditTests : TemporaryFolder
    {
        private readonly SimulatedDevice _device = DriveFixtures.Create();

        private string NewPath => Path.Combine(Folder, "new.dpar");

        private async Task<Workspace> OpenPanel(int version = 1)
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            var workspace = new Workspace { Program = "1.2.3" };
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            workspace.SelectVersion(version);
            workspace.Rows.ShowHidden = true;
            workspace.Rows.OpenAll();
            return workspace;
        }

        private async Task<Workspace> OpenDrive()
        {
            WriteDriveFile(ArchivePath, _device);
            var workspace = Create(_device);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            return workspace;
        }

        private static void Set(Workspace workspace, string name, string text)
        {
            var result = workspace.SetValue(Find(workspace, name), text);
            Assert.True(result.IsAccepted, result.Reason);
            Assert.Null(result.ToWrite);
        }

        private static RowValue ValueOf(Workspace workspace, string name) => workspace.Values.Get(Find(workspace, name));

        private static ParameterArchive Read(string path) => ParameterArchive.Open(path).Value;

        [Fact]
        public async Task TheFileIsUnchangedBeforeSaving()
        {
            var workspace = await OpenPanel();
            var before = File.ReadAllBytes(ArchivePath);
            var changes = WorkspaceChange.None;
            workspace.Changed += (sender, e) => changes |= e.Change;
            Assert.Equal(MissingStep.NothingToSave, workspace.CanDo(WorkspaceCommand.Save));
            Set(workspace, "B2", "20,5");
            Assert.Equal(WorkspaceChange.Values | WorkspaceChange.State, changes);
            Assert.Equal((RowMarks.Edited, 20.5m.ToString("F2")), (ValueOf(workspace, "B2").Marks, ValueOf(workspace, "B2").Text));
            Assert.Equal(RowMarks.None, ValueOf(workspace, "B1").Marks);
            Assert.Equal((1, PendingLoss.OfflineEdits), (workspace.EditCount, workspace.PendingLoss));
            Assert.Equal(MissingStep.None, workspace.CanDo(WorkspaceCommand.Save));
            Assert.Equal(before, File.ReadAllBytes(ArchivePath));
            // The version itself is never changed.
            Assert.Equal(24690, workspace.Version.Find(ArchiveFixtures.Key("B2")).Integer);
        }

        [Fact]
        public async Task OneChangeAndAllChangesCanBeTakenBack()
        {
            var workspace = await OpenPanel();
            Assert.Equal(MissingStep.NothingToUndo, workspace.CanDo(WorkspaceCommand.Undo));
            Assert.Throws<InvalidOperationException>(() => workspace.Undo(null));
            Set(workspace, "B2", "20");
            Set(workspace, "M1[1]", "7");
            Set(workspace, "LIM", "9");
            // That of the row, although it was not the last one.
            Assert.Equal("B2", workspace.Undo(Find(workspace, "B2")).ToString());
            Assert.Equal(246.9m.ToString("F2"), TextOf(workspace, "B2"));
            Assert.Equal(RowMarks.None, ValueOf(workspace, "B2").Marks);
            // The row is not changed, so it is the last one.
            Assert.Equal("LIM", workspace.Undo(Find(workspace, "B1")).ToString());
            Assert.Equal(1, workspace.EditCount);
            Set(workspace, "LIM", "9");
            Set(workspace, "LIM", "10");
            Assert.Equal(2, workspace.EditCount);
            workspace.UndoAll();
            Assert.Equal((0, PendingLoss.None, "5"), (workspace.EditCount, workspace.PendingLoss, TextOf(workspace, "LIM")));
            Assert.Equal(MissingStep.NothingToUndo, workspace.CanDo(WorkspaceCommand.UndoAll));
        }

        [Fact]
        public async Task TheOldValueAgainIsNoChange()
        {
            var workspace = await OpenPanel();
            Set(workspace, "B2", "20");
            Set(workspace, "B2", "246,9");
            Assert.Equal(0, workspace.EditCount);
            Set(workspace, "B2", "246,90");
            Assert.Equal((0, PendingLoss.None), (workspace.EditCount, workspace.PendingLoss));
        }

        [Fact]
        public async Task OtherRowsFollow()
        {
            var workspace = await OpenPanel();
            workspace.Rows.ShowHidden = false;
            Assert.Equal(12.5m.ToString("F1"), TextOf(workspace, "B3"));
            // B4 holds the decimals of B3, and B3 is the lower limit of B2.
            Set(workspace, "B2", "12.5");
            Set(workspace, "B4", "0");
            Assert.Equal("125", TextOf(workspace, "B3"));
            Assert.Contains("125 rpm (B3)", workspace.Values.GetDetails(Find(workspace, "B2")).Single(d => d.Kind == DetailKind.Minimum).Text);
            Assert.Equal(RowMarks.Edited | RowMarks.Invalid, ValueOf(workspace, "B2").Marks);
            Assert.Contains("125", ValueOf(workspace, "B2").Reason);
            var refused = workspace.SetValue(Find(workspace, "B2"), "100");
            Assert.False(refused.IsAccepted);
            Assert.Equal(new[] { 125m.ToString("F2") + " rpm" }, refused.Nearest);
            Set(workspace, "B4", "1");
            Assert.Equal(RowMarks.Edited, ValueOf(workspace, "B2").Marks);
            // A visibility condition too.
            Set(workspace, "B1", "Simple");
            Assert.DoesNotContain(workspace.Rows.Rows, r => r.ToString() == "B2");
        }

        [Theory]
        [InlineData("B2", "20.3", "does not fit the step")]
        [InlineData("B2", "1.234,5", "Enter a number")]
        [InlineData("B2", "601", "above the maximum 600")]
        [InlineData("B1", "7", "no such option")]
        public async Task ARefusedEntryChangesNothing(string name, string text, string reason)
        {
            var workspace = await OpenPanel();
            var before = TextOf(workspace, name);
            var changes = 0;
            workspace.Changed += (sender, e) => changes++;
            var result = workspace.SetValue(Find(workspace, name), text);
            Assert.False(result.IsAccepted);
            Assert.Contains(reason, result.Reason);
            Assert.Equal((0, 0, before), (changes, workspace.EditCount, TextOf(workspace, name)));
        }

        [Fact]
        public async Task ASecretLimitIsNotTold()
        {
            var workspace = await OpenPanel();
            var result = workspace.SetValue(Find(workspace, "LIM"), "50000");
            Assert.False(result.IsAccepted);
            Assert.Empty(result.Nearest);
            Assert.Contains(RowValues.Mask, result.Reason);
            Assert.DoesNotContain(WorkspaceFixtures.SecretValue.ToString(), result.Reason);
            Set(workspace, "CODE", "50001");
            Assert.Equal((RowState.Masked, RowValues.Mask, RowMarks.Edited), (ValueOf(workspace, "CODE").State, TextOf(workspace, "CODE"), ValueOf(workspace, "CODE").Marks));
            var offer = workspace.GetEntryOffer(Find(workspace, "CODE"));
            Assert.Equal((true, "", 0), (offer.IsSecret, offer.Text, offer.Choices.Count));
            Assert.Empty(workspace.SetValue(Find(workspace, "CODE"), "60001").Nearest);
        }

        [Fact]
        public async Task TellsWhyARowCannotBeEdited()
        {
            var workspace = await OpenPanel(2);
            foreach (var (name, obstacle) in new[]
            {
                ("Basic", EditObstacle.NoValue), ("M1", EditObstacle.NoValue), ("B3", EditObstacle.ReadOnly), ("IO", EditObstacle.ReadOnly),
                ("OLD.9", EditObstacle.UnknownItem), ("RST", EditObstacle.NotInFile), ("T", EditObstacle.ReadOnly), ("B2", EditObstacle.None), ("M1[2]", EditObstacle.None)
            })
            {
                var row = Find(workspace, name);
                Assert.Equal(obstacle, workspace.FindObstacle(row));
                Assert.Equal(obstacle != EditObstacle.None, workspace.GetEntryOffer(row) == null);
                if (obstacle != EditObstacle.None)
                    Assert.Throws<InvalidOperationException>(() => workspace.SetValue(row, "1"));
            }

            Assert.Equal(EditObstacle.NoValue, workspace.FindObstacle(null));
            var offer = workspace.GetComparisonOffer();
            workspace.Compare(offer.First, offer.Second);
            Assert.Equal(EditObstacle.Comparison, workspace.FindObstacle(Find(workspace, "B1")));
        }

        [Fact]
        public async Task AMeasuredValueCannotBeEditedAlsoIfItCouldBeWritten()
        {
            WriteDriveFile(ArchivePath, _device, DriveYaml.Replace("access: read, flags: [volatile]", "access: read-write, flags: [volatile]"));
            var workspace = Create(_device);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            Assert.Equal(EditObstacle.Diagnostic, workspace.FindObstacle(Find(workspace, "U0.01")));
            Assert.Throws<InvalidOperationException>(() => workspace.SetValue(Find(workspace, "U0.01"), "1"));
            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            Assert.Equal(EditObstacle.Diagnostic, workspace.FindObstacle(Find(workspace, "U0.01")));
        }

        /// <summary>They tell how the device was when it was read, so an edited version has them as well.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task AnEditedVersionTakesOverTheMeasuredValues(bool wasRead)
        {
            var version = wasRead ? WorkspaceFixtures.Version() : WorkspaceFixtures.Version(values: WorkspaceFixtures.PanelValues(("T", null)), unread: ("T", UnreadReason.Timeout));
            Assert.True(ParameterArchive.Create(ArchivePath, Encoding.UTF8.GetBytes(WorkspaceFixtures.Yaml), version, true).Succeeded);
            var workspace = new Workspace { Program = "1" };
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            Assert.Equal((wasRead ? 21.5m.ToString() : DeviceText.Get(UnreadReason.Timeout, "en"), wasRead ? RowState.Normal : RowState.Unread), (TextOf(workspace, "T"), ValueOf(workspace, "T").State));
            Set(workspace, "B4", "2");
            var offer = workspace.GetSaveOffer();
            Assert.DoesNotContain(offer.Missing, m => m.Key.IsDiagnostic);
            Assert.Equal(wasRead ? new UnreadReason?[0] : new UnreadReason?[] { UnreadReason.Timeout }, offer.MissingMeasured.Select(m => m.Value));
            Assert.True((await workspace.Save(SaveTarget.NewVersion, includeSecrets: true)).Succeeded);
            var saved = Read(ArchivePath).Versions.Last();
            Assert.Equal((2, ValueOrigin.Manual, true), (saved.Number, saved.Origin, saved.IsComplete));
            if (wasRead)
                Assert.Equal(21.5f, saved.Find(ArchiveFixtures.Key("T")).Float);
            else
                Assert.Equal(UnreadReason.Timeout, saved.Unread[ArchiveFixtures.Key("T")]);
        }

        [Fact]
        public async Task AnEditorStartsWithThePresentValue()
        {
            var workspace = await OpenPanel(2);
            var mode = workspace.GetEntryOffer(Find(workspace, "B1"));
            // The value 7 is no option.
            Assert.Equal(("", -1, false), (mode.Text, mode.Chosen, mode.IsTextPossible));
            Assert.Equal(new[] { "Simple", "Expert" }, mode.Choices.Select(c => c.Text));
            Assert.True(workspace.SetValue(Find(workspace, "B1"), mode.Choices[1].Value).IsAccepted);
            Assert.Equal(("Expert", 1), (workspace.GetEntryOffer(Find(workspace, "B1")).Text, workspace.GetEntryOffer(Find(workspace, "B1")).Chosen));

            var speed = workspace.GetEntryOffer(Find(workspace, "B2"));
            Assert.Equal((246.9m.ToString("F2"), -1, true, false), (speed.Text, speed.Chosen, speed.IsTextPossible, speed.IsSecret));
            Assert.Equal("Off", speed.Choices.Single().Text);
            // Without a value.
            Assert.Equal("", workspace.GetEntryOffer(Find(workspace, "M1[2]")).Text);
            Set(workspace, "M1[2]", "1");
            Assert.Equal(RowState.Normal, ValueOf(workspace, "M1[2]").State);
        }

        [Fact]
        public async Task ChangesOfTheLastVersionBecomeANewOne()
        {
            var workspace = await OpenDrive();
            var before = Read(ArchivePath);
            Set(workspace, "F1.01", "11");
            var offer = workspace.GetSaveOffer();
            Assert.Equal(new[] { SaveTarget.NewVersion, SaveTarget.UpdateLast, SaveTarget.NewFile }, offer.Targets);
            Assert.Empty(offer.LeftOut);
            workspace.Program = "1.2.3";
            Assert.True((await workspace.Save(SaveTarget.NewVersion, comment: "tuned")).Succeeded);
            Assert.Equal((2, 0, PendingLoss.None, "11"), (workspace.Version.Number, workspace.EditCount, workspace.PendingLoss, TextOf(workspace, "F1.01")));
            Assert.Equal(MissingStep.NothingToSave, workspace.CanDo(WorkspaceCommand.Save));

            var saved = Read(ArchivePath).Versions;
            Assert.Equal(before.Versions[0].Values, saved[0].Values);
            var version = saved[1];
            Assert.Equal((ValueOrigin.Manual, "tuned", "1.2.3", "SN-0042"), (version.Origin, version.Comment, version.Program, version.Device.Serial));
            Assert.Equal(_device.Clock.Now.ToUnixTimeSeconds(), version.Created.ToUnixTimeSeconds());
            Assert.NotNull(version.Connection);
            var different = version.Values.Where(v => !v.Value.Equals(saved[0].Find(v.Key))).ToList();
            Assert.Equal("F1.01", Assert.Single(different).Key.ToString());
            Assert.Equal(saved[0].Values.Count, version.Values.Count);
        }

        [Fact]
        public async Task TheLastVersionCanBeUpdated()
        {
            var workspace = await OpenDrive();
            Set(workspace, "F1.01", "11");
            Assert.Equal(1, workspace.GetSaveOffer().LastVersion.Number);
            Assert.True((await workspace.Save(SaveTarget.UpdateLast)).Succeeded);
            var saved = Read(ArchivePath).Versions;
            Assert.Equal((2, ValueOrigin.Manual, 11L), (Assert.Single(saved).Number, saved[0].Origin, saved[0].Find(ArchiveFixtures.Key("F1.01")).Integer));
        }

        [Fact]
        public async Task ChangesOfAnOlderVersionDoNotReplaceTheLastOne()
        {
            var workspace = await OpenPanel(2);
            Set(workspace, "M1[1]", "7");
            var offer = workspace.GetSaveOffer();
            Assert.Equal(new[] { SaveTarget.NewVersion, SaveTarget.NewFile }, offer.Targets);
            Assert.Equal("OLD.9", Assert.Single(offer.LeftOut).ToString());
            await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.Save(SaveTarget.UpdateLast));
            Assert.Equal(1, workspace.EditCount);
            var result = await workspace.Save(SaveTarget.NewVersion);
            Assert.True(result.Succeeded, result.GetText("en"));
            var saved = Read(ArchivePath).Versions;
            Assert.Equal(new[] { 1, 2, 3, 4 }, saved.Select(v => v.Number));
            Assert.Equal((70L, UnreadReason.Timeout, false), (saved[3].Find(ArchiveFixtures.Key("M1[1]")).Integer, saved[3].Unread[ArchiveFixtures.Key("M1[2]")], saved[3].IsComplete));
            Assert.NotNull(saved[1].Find(ArchiveFixtures.Key("OLD.9")));
        }

        [Fact]
        public async Task ChangesCanBecomeANewFile()
        {
            var workspace = await OpenPanel();
            var before = File.ReadAllBytes(ArchivePath);
            Set(workspace, "LIM", "9");
            Assert.True((await workspace.Save(SaveTarget.NewFile, NewPath)).Succeeded);
            Assert.Equal((NewPath, 1, 0), (workspace.File.Path, workspace.Version.Number, workspace.EditCount));
            Assert.Equal(before, File.ReadAllBytes(ArchivePath));
            Assert.Equal((ValueOrigin.Manual, 9L), (Read(NewPath).Versions[0].Origin, Read(NewPath).Versions[0].Find(ArchiveFixtures.Key("LIM")).Integer));
        }

        [Fact]
        public async Task SaveAsCopiesAVersionWithoutChanges()
        {
            var workspace = new Workspace();
            Assert.Equal(MissingStep.OpenFile, workspace.CanDo(WorkspaceCommand.SaveAs));
            workspace = await OpenPanel(2);
            Assert.Throws<InvalidOperationException>(() => workspace.GetSaveOffer());
            var offer = workspace.GetSaveOffer(true);
            Assert.Equal(new[] { SaveTarget.NewFile }, offer.Targets);
            Assert.Single(offer.LeftOut);
            var original = workspace.Version;
            Assert.True((await workspace.Save(SaveTarget.NewFile, NewPath, "copy")).Succeeded);
            var copy = Assert.Single(Read(NewPath).Versions);
            Assert.Equal((1, original.Origin, original.Program, original.Created, "copy"), (copy.Number, copy.Origin, copy.Program, copy.Created, copy.Comment));
            // Secrets only with consent.
            Assert.Equal(UnreadReason.Secret, copy.Unread[ArchiveFixtures.Key("CODE")]);
        }

        [Fact]
        public async Task ASecretChangeIsSavedOnlyWithConsent()
        {
            foreach (var includes in new[] { false, true })
            {
                var workspace = await OpenDrive();
                Set(workspace, "F0.21", "4711");
                Assert.True(workspace.GetSaveOffer().HasSecrets);
                Assert.True((await workspace.Save(SaveTarget.NewVersion, includeSecrets: includes)).Succeeded);
                Assert.Equal(includes ? 4711 : (long?)null, Read(ArchivePath).Versions.Last().Find(ArchiveFixtures.Key("F0.21"))?.Integer);
                File.Delete(ArchivePath);
            }
        }

        [Fact]
        public async Task AfterAFailureTheChangesAreKept()
        {
            var workspace = await OpenDrive();
            Set(workspace, "F1.01", "11");
            File.WriteAllText(ArchivePath + ".tmp", "another program is saving");
            var result = await workspace.Save(SaveTarget.NewVersion);
            Assert.False(result.Succeeded);
            Assert.NotEqual("", result.GetText("en"));
            Assert.Equal((1, "11", PendingLoss.OfflineEdits), (workspace.EditCount, TextOf(workspace, "F1.01"), workspace.PendingLoss));
            File.Delete(ArchivePath + ".tmp");
            Assert.True((await workspace.Save(SaveTarget.NewVersion)).Succeeded);
        }

        [Fact]
        public async Task NothingLosesChangesWithoutAQuestion()
        {
            var workspace = await OpenDrive();
            Assert.True((await workspace.Save(SaveTarget.NewFile, NewPath)).Succeeded);
            await workspace.Open(ArchivePath);
            Set(workspace, "F1.01", "11");
            Assert.True((await workspace.Save(SaveTarget.NewVersion)).Succeeded);
            Set(workspace, "F1.01", "12");
            // The same version again is no loss.
            workspace.SelectVersion(2);
            Assert.Throws<InvalidOperationException>(() => workspace.SelectVersion(1));
            await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.Open(NewPath));
            Assert.False((await workspace.Open(Path.Combine(Folder, "missing.dpar"), discard: true)).Succeeded);
            Assert.Equal(1, workspace.EditCount);

            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.Load("1"));
            Assert.Equal(1, workspace.EditCount);
            workspace.SelectVersion(1, true);
            Assert.Equal((0, 1), (workspace.EditCount, workspace.Version.Number));

            var row = Find(workspace, "F1.01");
            var disconnecting = workspace.Disconnect();
            Run(workspace);
            await disconnecting;
            Set(workspace, "F1.01", "12");
            Assert.True((await workspace.Open(NewPath, discard: true)).Succeeded);
            Assert.Equal(PendingLoss.None, workspace.PendingLoss);
        }

        [Fact]
        public async Task ChangesAreKeptWhenGoingOnline()
        {
            var workspace = await OpenDrive();
            Set(workspace, "F1.01", "11");
            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            workspace.SetVisible(FindAll(workspace, "F1.01"));
            Run(workspace);
            var held = DriveFixtures.Expected(_device, DriveFixtures.Drive.Find("F1.01")).Integer.ToString();
            Assert.Equal((held, 1, PendingLoss.OfflineEdits), (TextOf(workspace, "F1.01"), workspace.EditCount, workspace.PendingLoss));
            // The file must show what is loaded into the device (FR-031).
            Assert.Equal(MissingStep.SaveEdits, workspace.CanDo(WorkspaceCommand.LoadInto));
            await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.PlanRestore("1"));

            workspace.Show(WorkspaceDisplay.FileAndDevice);
            var value = ValueOf(workspace, "F1.01");
            Assert.Equal(("11", RowMarks.Edited, held, RowMarks.None, RowResult.Different), (value.Text, value.Marks, value.Second.Text, value.Second.Marks, value.Result));
            var disconnecting = workspace.Disconnect();
            Run(workspace);
            await disconnecting;
            Assert.Equal(("11", 1), (TextOf(workspace, "F1.01"), workspace.EditCount));
            Assert.Empty(_device.Writes);

            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            Assert.True((await workspace.Save(SaveTarget.NewVersion)).Succeeded);
            Assert.Equal(MissingStep.None, workspace.CanDo(WorkspaceCommand.LoadInto));
        }

        [Fact]
        public async Task LoadingReplacesChangesOnlyIfSomethingWasRead()
        {
            var workspace = await OpenDrive();
            Set(workspace, "F1.01", "11");
            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            var loading = workspace.Load("1", true);
            workspace.Cancel();
            Run(workspace);
            Assert.Empty((await loading).Version.Values);
            Assert.Equal(1, workspace.EditCount);
            loading = workspace.Load("1", true);
            Run(workspace);
            await loading;
            Assert.Equal(PendingLoss.LoadedValues, workspace.PendingLoss);

            // Loaded values are not changed before they are saved.
            var disconnecting = workspace.Disconnect();
            Run(workspace);
            await disconnecting;
            Assert.Equal(EditObstacle.SaveFirst, workspace.FindObstacle(Find(workspace, "F1.01")));
        }
    }
}
