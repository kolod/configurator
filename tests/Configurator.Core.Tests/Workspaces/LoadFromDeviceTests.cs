using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.Core.Tests.Workspaces.OnlineFixtures;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>Story 3: a backup in a new or an open file (FR-004, FR-006, FR-022 to FR-025).</summary>
    public class LoadFromDeviceTests : TemporaryFolder
    {
        private static readonly ItemKey Secret = ArchiveFixtures.Key("F0.21");
        private static readonly ItemKey Changed = ArchiveFixtures.Key("F1.00");

        private readonly SimulatedDevice _device = DriveFixtures.Create();

        private string NewPath => Path.Combine(Folder, "new.dpar");

        private async Task<Workspace> Start(bool withFile)
        {
            var workspace = Create(_device);
            if (withFile)
            {
                WriteDriveFile(ArchivePath, _device);
                Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            }

            await Connect(workspace, withFile ? Direct(workspace.GetProposal(null).Description) : null);
            DriveFixtures.Set(_device, "F1.00", 99);
            _device.Requests.Clear();
            return workspace;
        }

        private static async Task<ReadOutcome> Load(Workspace workspace, bool discard = false)
        {
            var loading = workspace.Load("1.2.3", discard);
            Run(workspace);
            return await loading;
        }

        /// <summary>The saved values are those of the registers.</summary>
        private void AssertEqualsDevice(ValueVersion version, bool withSecrets = false)
        {
            foreach (var item in DriveFixtures.Drive.Items)
            {
                if (item.Access == Access.Write || item.Flags.HasFlag(ItemFlags.Secret) && !withSecrets || version.Unread.ContainsKey(item.Key))
                    Assert.Null(version.Find(item.Key));
                else
                    Assert.Equal(DriveFixtures.Expected(_device, item), version.Find(item.Key));
            }

            Assert.Empty(_device.Writes);
        }

        [Theory]
        [InlineData(SaveTarget.NewVersion)]
        [InlineData(SaveTarget.UpdateLast)]
        [InlineData(SaveTarget.NewFile)]
        public async Task SavesInTheOpenFileOrANewOne(SaveTarget target)
        {
            var workspace = await Start(true);
            var before = ArchiveFixtures.Unzip(ArchivePath);
            var rows = workspace.Rows;
            Assert.Equal(MissingStep.NothingToSave, workspace.CanDo(WorkspaceCommand.Save));
            var outcome = await Load(workspace);
            Assert.Equal(ReadEnd.Finished, outcome.End);
            Assert.Same(outcome.Version, workspace.Loaded);
            Assert.Equal(PendingLoss.LoadedValues, workspace.PendingLoss);

            var offer = workspace.GetSaveOffer();
            Assert.Equal(new[] { SaveTarget.NewVersion, SaveTarget.UpdateLast, SaveTarget.NewFile }, offer.Targets);
            Assert.Equal(1, offer.LastVersion.Number);
            var result = await workspace.Save(target, target == SaveTarget.NewFile ? NewPath : null, " after repair ");
            Assert.True(result.Succeeded, result.GetText("en"));
            Assert.Equal("", result.GetText("en"));

            var path = target == SaveTarget.NewFile ? NewPath : ArchivePath;
            Assert.Equal((path, path), (result.Path, workspace.File.Path));
            Assert.Null(workspace.Loaded);
            Assert.Equal(PendingLoss.None, workspace.PendingLoss);
            Assert.Same(rows, workspace.Rows);
            // The connection goes on.
            Assert.Equal(ConnectionState.Online, workspace.Connection);

            var saved = ParameterArchive.Open(path).Value;
            Assert.Equal(target == SaveTarget.NewVersion ? new[] { 1, 2 } : target == SaveTarget.UpdateLast ? new[] { 2 } : new[] { 1 }, saved.Versions.Select(v => v.Number));
            var version = saved.Versions.Last();
            AssertEqualsDevice(version);
            Assert.Equal((ValueOrigin.Device, "after repair", "1.2.3", "SN-0042"), (version.Origin, version.Comment, version.Program, version.Device.Serial));
            Assert.Equal(workspace.Version.Number, version.Number);
            Assert.Equal(DriveFixtures.Settings, version.Connection.Settings);
            var after = ArchiveFixtures.Unzip(path);
            Assert.Equal(before["device.yaml"], after["device.yaml"]);
            if (target != SaveTarget.UpdateLast)
                Assert.Equal(before["values/0001.json"], ArchiveFixtures.Unzip(ArchivePath)["values/0001.json"]);
        }

        [Fact]
        public async Task WithoutAFileItIsSavedInANewOne()
        {
            var workspace = await Start(false);
            await Load(workspace);
            var offer = workspace.GetSaveOffer();
            Assert.Equal(new[] { SaveTarget.NewFile }, offer.Targets);
            Assert.Null(offer.LastVersion);
            Assert.Empty(offer.GetLostSecrets(false));
            await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.Save(SaveTarget.NewVersion));
            await Assert.ThrowsAsync<ArgumentNullException>(() => workspace.Save(SaveTarget.NewFile));
            Assert.True((await workspace.Save(SaveTarget.NewFile, NewPath)).Succeeded);
            Assert.Equal(NewPath, workspace.File.Path);
            AssertEqualsDevice(ParameterArchive.Open(NewPath).Value.Versions.Single());
        }

        [Fact]
        public async Task AnExistingFileCanBeChosenBeforeReading()
        {
            WriteDriveFile(ArchivePath, _device);
            var workspace = await Start(false);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            Assert.Equal(ConnectionState.Online, workspace.Connection);
            await Load(workspace);
            Assert.Equal(SaveTarget.NewVersion, workspace.GetSaveOffer().Targets[0]);
        }

        [Fact]
        public async Task AFileOfAnotherDeviceIsRefusedBeforeReading()
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            var workspace = await Start(false);
            Assert.True((await workspace.Open(ArchivePath)).MustDisconnect);
            Assert.Null(workspace.File);
            Assert.Empty(_device.Requests);
        }

        [Fact]
        public async Task ShowsTheProgressAndContinuesWithTheVisibleRows()
        {
            var workspace = await Start(true);
            var last = 0;
            workspace.Changed += (sender, e) =>
            {
                if (!e.Change.HasFlag(WorkspaceChange.Progress))
                    return;
                Assert.Equal(WorkspaceOperation.Loading, workspace.Operation);
                Assert.True(workspace.Progress.Done > last && workspace.Progress.Done <= workspace.Progress.Total);
                last = workspace.Progress.Done;
            };
            var loading = workspace.Load("1");
            foreach (var command in new[] { WorkspaceCommand.Open, WorkspaceCommand.SelectVersion, WorkspaceCommand.Load, WorkspaceCommand.Save, WorkspaceCommand.ReadAgain })
                Assert.Equal(MissingStep.WaitForOperation, workspace.CanDo(command));
            Assert.Equal(MissingStep.None, workspace.CanDo(WorkspaceCommand.Cancel));
            workspace.SetVisible(FindAll(workspace, "U0.01", "F1.00"));
            Run(workspace);
            var outcome = await loading;
            Assert.True(last > 300);
            Assert.Null(workspace.Progress);
            Assert.Contains(ArchiveFixtures.Key("U0.01"), outcome.Version.Values.Keys);
            Assert.Equal(RowState.Normal, workspace.Values.Get(Find(workspace, "U0.01")).State);
            Assert.Equal(9.9m.ToString(), TextOf(workspace, "F1.00"));
        }

        [Fact]
        public async Task ACancelledLoadingCanBeSavedAsIncomplete()
        {
            var workspace = await Start(true);
            _device.OnRequest = number =>
            {
                if (number == 4)
                    workspace.Cancel();
            };
            var outcome = await Load(workspace);
            Assert.Equal(ReadEnd.Cancelled, outcome.End);
            Assert.True(_device.Requests.Count <= 5);
            Assert.Equal((ConnectionState.Online, WorkspaceOperation.None), (workspace.Connection, workspace.Operation));
            var missing = workspace.GetSaveOffer().Missing;
            Assert.Contains(missing, m => m.Value == UnreadReason.Cancelled);
            Assert.DoesNotContain(missing, m => m.Value == UnreadReason.WriteOnly);
            Assert.DoesNotContain(missing, m => m.Key.Flags.HasFlag(ItemFlags.Volatile));
            Assert.Equal("U0.00=Cancelled U0.01=Cancelled", string.Join(" ", workspace.GetSaveOffer().MissingMeasured.Select(m => m.Key.Key + "=" + m.Value)));
            Assert.Equal(DriveFixtures.Kept.Count(i => i.Access != Access.Write), missing.Count + outcome.Version.Values.Count);
            Assert.True((await workspace.Save(SaveTarget.NewVersion)).Succeeded);
            Assert.False(workspace.Version.IsComplete);

            // The next operation is not cancelled as well.
            _device.OnRequest = number => { };
            Assert.Equal(ReadEnd.Finished, (await Load(workspace)).End);
        }

        [Fact]
        public async Task ARefusedParameterIsNamed()
        {
            var workspace = await Start(true);
            _device.Registers.Remove(DriveFixtures.Address(DriveFixtures.Drive.Find("F1.00")).Register);
            await Load(workspace);
            var refused = workspace.GetSaveOffer().Missing.Single(m => m.Key.Key.Equals(Changed));
            Assert.Equal(UnreadReason.Rejected, refused.Value);
        }

        [Fact]
        public async Task AMissingMeasuredValueIsNamedApartFromTheOthers()
        {
            var workspace = await Start(true);
            _device.Registers.Remove(ChangeFixtures.Register("U0.01"));
            await Load(workspace);
            var offer = workspace.GetSaveOffer();
            Assert.Equal("U0.02 F0.24", string.Join(" ", offer.Missing.Select(m => m.Key.Key)));
            var missing = Assert.Single(offer.MissingMeasured);
            Assert.Equal(("U0.01", (UnreadReason?)UnreadReason.Rejected), (missing.Key.Key.ToString(), missing.Value));
        }

        /// <summary>Three silent rows in view would otherwise look like a lost device.</summary>
        [Fact]
        public async Task SilentMeasuredRowsDoNotEndTheConnection()
        {
            var yaml = DriveFixtures.AddMeasured(_device, 6, 16);
            _device.IgnoredRegisters.UnionWith(Enumerable.Range(0, 5).Select(i => DriveFixtures.MeasuredRegister + i * 16));
            var workspace = Create(_device);
            await Connect(workspace, Direct(Describe(yaml)));
            workspace.SetVisible(FindAll(workspace, "U9.00", "U9.01", "U9.02", "U9.03", "U9.04", "U9.05", "F1.00"));
            Run(workspace);
            Assert.Equal(ConnectionState.Online, workspace.Connection);
            Assert.Equal(new[] { RowState.Unread, RowState.Normal, RowState.Normal }, new[] { "U9.04", "U9.05", "F1.00" }.Select(n => workspace.Values.Get(Find(workspace, n)).State));
        }

        [Fact]
        public async Task CancelledBeforeTheFirstAnswerLeavesEverythingAsItWas()
        {
            var workspace = await Start(true);
            var loading = workspace.Load("1");
            workspace.Cancel();
            Run(workspace);
            Assert.Empty((await loading).Version.Values);
            Assert.Null(workspace.Loaded);
            Assert.Equal(MissingStep.NothingToSave, workspace.CanDo(WorkspaceCommand.Save));
        }

        [Fact]
        public async Task ALossDuringLoadingKeepsWhatWasRead()
        {
            var workspace = await Start(false);
            _device.RemovedAfter = 4;
            var outcome = await Load(workspace);
            Assert.NotEqual(ReadEnd.Finished, outcome.End);
            Assert.Equal(ConnectionState.Lost, workspace.Connection);
            Assert.NotNull(workspace.LossReason);
            Assert.NotNull(workspace.Loaded);
            Assert.Equal(0, _device.OpenPorts);
            Assert.True((await workspace.Save(SaveTarget.NewFile, NewPath)).Succeeded);
            Assert.Equal(ConnectionState.Lost, workspace.Connection);
        }

        [Fact]
        public async Task TheAdapterCanBeGoneBeforeLoadingBegins()
        {
            var workspace = await Start(false);
            workspace.CheckAdapter(new AdapterInfo[0]);
            var loading = workspace.Load("1");
            Run(workspace);
            Assert.Null(await loading);
            Assert.Equal((ConnectionState.Lost, WorkspaceOperation.None), (workspace.Connection, workspace.Operation));
        }

        [Fact]
        public async Task DisconnectingDuringLoadingKeepsWhatWasRead()
        {
            var workspace = await Start(false);
            Task disconnecting = null;
            _device.OnRequest = number =>
            {
                if (number == 4)
                    disconnecting = workspace.Disconnect();
            };
            var outcome = await Load(workspace);
            await disconnecting;
            Assert.Equal(ReadEnd.Cancelled, outcome.End);
            Assert.Equal(ConnectionState.Offline, workspace.Connection);
            Assert.NotNull(workspace.Loaded);
            Assert.Equal(0, _device.OpenPorts);
        }

        [Fact]
        public async Task UnsavedValuesStayVisibleAndMarkedOffline()
        {
            var workspace = await Start(true);
            await Load(workspace);
            await Offline(workspace);
            var value = workspace.Values.Get(Find(workspace, "F1.00"));
            Assert.Equal(9.9m.ToString(), value.Text);
            Assert.True(value.Marks.HasFlag(RowMarks.Edited));
            Assert.Throws<InvalidOperationException>(() => workspace.SelectVersion(1));
            workspace.SelectVersion(1, true);
            Assert.Null(workspace.Loaded);
            value = workspace.Values.Get(Find(workspace, "F1.00"));
            Assert.NotEqual(9.9m.ToString(), value.Text);
            Assert.False(value.Marks.HasFlag(RowMarks.Edited));
        }

        [Fact]
        public async Task UnsavedValuesWithoutAFileStayOffline()
        {
            var workspace = await Start(false);
            await Load(workspace);
            await Offline(workspace);
            Assert.NotNull(workspace.Rows);
            Assert.Equal("example.drive22", workspace.Description.Device.Id);
            Assert.Equal(9.9m.ToString(), TextOf(workspace, "F1.00"));
            Assert.True((await workspace.Save(SaveTarget.NewFile, NewPath)).Succeeded);
            Assert.False(workspace.Values.Get(Find(workspace, "F1.00")).Marks.HasFlag(RowMarks.Edited));
        }

        private static async Task Offline(Workspace workspace)
        {
            var disconnecting = workspace.Disconnect();
            Run(workspace);
            await disconnecting;
        }

        /// <summary>FR-006: the values can only be lost with consent, and not by something that fails.</summary>
        [Fact]
        public async Task NothingLosesTheValuesWithoutConsent()
        {
            var workspace = await Start(true);
            await Load(workspace);
            var loaded = workspace.Loaded;
            await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.Open(ArchivePath));
            await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.Load("1"));
            Assert.Throws<InvalidOperationException>(() => workspace.SelectVersion(1));
            Assert.False((await workspace.Open(Path.Combine(Folder, "missing.dpar"), discard: true)).Succeeded);
            WorkspaceFixtures.WritePanelFile(NewPath);
            Assert.True((await workspace.Open(NewPath, discard: true)).MustDisconnect);
            Assert.Same(loaded, workspace.Loaded);

            // Loading that brings nothing keeps the earlier values as well.
            var loading = workspace.Load("1", true);
            workspace.Cancel();
            Run(workspace);
            await loading;
            Assert.Same(loaded, workspace.Loaded);

            await Load(workspace, true);
            Assert.NotSame(loaded, workspace.Loaded);
            Assert.True((await workspace.Open(ArchivePath, discard: true)).Succeeded);
            Assert.Null(workspace.Loaded);
        }

        [Fact]
        public async Task AFailedSaveKeepsTheValues()
        {
            var workspace = await Start(true);
            await Load(workspace);
            var (loaded, file) = (workspace.Loaded, workspace.File);
            File.WriteAllText(ArchivePath + ".tmp", "earlier save");
            var result = await workspace.Save(SaveTarget.NewVersion);
            Assert.False(result.Succeeded);
            Assert.Contains(ArchivePath + ".tmp", result.GetText("uk"));

            // Another program saves meanwhile.
            File.Delete(ArchivePath + ".tmp");
            Assert.True(ParameterArchive.Open(ArchivePath).Value.AddVersion(loaded).Succeeded);
            result = await workspace.Save(SaveTarget.UpdateLast);
            Assert.Equal(SaveFailure.LastVersionChanged, ((ArchiveSaveException)result.Error).Failure);
            foreach (var path in new[] { ArchivePath, Path.Combine(Folder, "missing", "x.dpar"), "a|b" })
            {
                result = await workspace.Save(SaveTarget.NewFile, path);
                Assert.False(result.Succeeded);
                Assert.NotEmpty(result.GetText("en"));
            }

            Assert.Same(loaded, workspace.Loaded);
            Assert.Same(file, workspace.File);
            Assert.False(workspace.IsBusy);
            Assert.True((await workspace.Save(SaveTarget.NewFile, NewPath)).Succeeded);
        }

        [Fact]
        public async Task SecretsNeedConsentAndTheirLossIsTold()
        {
            var workspace = await Start(true);
            await Load(workspace);
            var offer = workspace.GetSaveOffer();
            Assert.True(offer.HasSecrets);
            // The last version was saved without them.
            Assert.Empty(offer.GetLostSecrets(false));
            await workspace.Save(SaveTarget.NewVersion, includeSecrets: true);
            AssertEqualsDevice(ParameterArchive.Open(ArchivePath).Value.Versions.Last(), true);

            await Load(workspace);
            offer = workspace.GetSaveOffer();
            Assert.Equal(new[] { Secret }, offer.GetLostSecrets(false).Select(i => i.Key));
            Assert.Empty(offer.GetLostSecrets(true));
            await workspace.Save(SaveTarget.UpdateLast);
            var last = ParameterArchive.Open(ArchivePath).Value.Versions.Last();
            Assert.Equal((3, UnreadReason.Secret), (last.Number, last.Unread[Secret]));
        }

        /// <summary>The secret could not be read this time, so consent does not save it.</summary>
        [Fact]
        public async Task ASecretThatWasNotReadIsLostInSpiteOfConsent()
        {
            var workspace = await Start(true);
            await Load(workspace);
            await workspace.Save(SaveTarget.NewVersion, includeSecrets: true);
            _device.Registers.Remove(DriveFixtures.Address(DriveFixtures.Drive.Find("F0.21")).Register);
            await Load(workspace);
            Assert.Equal(new[] { Secret }, workspace.GetSaveOffer().GetLostSecrets(true).Select(i => i.Key));
        }

        [Fact]
        public async Task AnUnexpectedErrorEndsLoading()
        {
            var workspace = await Start(false);
            _device.OnRequest = number => throw new InvalidCastException();
            var loading = workspace.Load("1");
            Run(workspace);
            await Assert.ThrowsAsync<InvalidCastException>(() => loading);
            Assert.Equal((ConnectionState.Lost, WorkspaceOperation.None), (workspace.Connection, workspace.Operation));
        }
    }
}
