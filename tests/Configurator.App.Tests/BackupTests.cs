using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Forms;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.App.Tests
{
    /// <summary>Story 3 in the main window: from the device to a file, and no loss without a question.</summary>
    [Collection(nameof(WindowTests))]
    public class BackupTests : TemporaryFolder
    {
        private readonly SimulatedDevice _device = DriveFixtures.Create();
        private readonly List<SaveOffer> _offers = new List<SaveOffer>();
        private readonly TestDialogs _dialogs;

        public BackupTests()
        {
            _dialogs = new TestDialogs
            {
                OnChoose = entries => OnlineFixtures.Describe(OnlineFixtures.DriveYaml),
                OnConnect = proposal => OnlineFixtures.Direct(proposal.Description),
                SaveFile = NewPath,
                OnSave = (offer, start) =>
                {
                    _offers.Add(offer);
                    return start ?? new SaveChoice(offer.Targets[0], comment: "backup");
                }
            };
        }

        private string NewPath => Path.Combine(Folder, "new.dpar");

        private async Task<MainForm> Start(bool withFile, string yaml = null)
        {
            var form = AppFixtures.CreateMain(Folder, _dialogs, workspace: OnlineFixtures.Create(_device, true));
            form.Show();
            if (withFile)
            {
                OnlineFixtures.WriteDriveFile(ArchivePath, _device, yaml);
                await form.OpenFile(ArchivePath);
            }

            await form.Connect();
            return form;
        }

        private static async Task Wait(Func<bool> condition)
        {
            for (var i = 0; i < 1000 && !condition(); i++)
                await Task.Delay(10);
            Assert.True(condition());
        }

        private static int[] GetNumbers(string path) => ParameterArchive.Open(path).Value.Versions.Select(v => v.Number).ToArray();

        /// <summary>The values are loaded, and the user gave up saving them.</summary>
        private async Task<MainForm> StartWithUnsaved()
        {
            var form = await Start(true);
            var save = _dialogs.OnSave;
            _dialogs.OnSave = (offer, start) => null;
            await form.Load();
            _dialogs.OnSave = save;
            Assert.NotNull(form.Workspace.Loaded);
            Assert.Contains("loaded values not saved", form.SourceText);
            Assert.True(form.SaveButton.Enabled);
            return form;
        }

        [WindowFact]
        public void WithoutAFileItIsChosenBeforeReading() => WindowThread.Run(async () =>
        {
            using (var form = await Start(false))
            {
                Assert.False(form.SaveButton.Enabled);
                await form.Load();
                Assert.Equal(("example.drive22-SN-0042.dpar", true), Assert.Single(_dialogs.SaveFiles));
                Assert.Equal(new[] { 1 }, GetNumbers(NewPath));
                Assert.Equal(NewPath, form.Workspace.File.Path);
                Assert.Equal(ConnectionState.Online, form.Workspace.Connection);
                Assert.DoesNotContain("not saved", form.SourceText);
                Assert.False(form.SaveButton.Enabled);
                Assert.Empty(_dialogs.Messages);
                Assert.Empty(_device.Writes);
            }
        });

        [WindowFact]
        public void WithoutAChosenFileNothingIsRead() => WindowThread.Run(async () =>
        {
            _dialogs.SaveFile = null;
            using (var form = await Start(false))
            {
                await form.Load();
                Assert.Null(form.Workspace.Loaded);
                Assert.Empty(_offers);
            }
        });

        [WindowFact]
        public void AnExistingFileGetsAFurtherVersion() => WindowThread.Run(async () =>
        {
            OnlineFixtures.WriteDriveFile(NewPath, _device);
            using (var form = await Start(false))
            {
                await form.Load();
                Assert.Equal(new[] { 1, 2 }, GetNumbers(NewPath));
                Assert.Equal("backup", form.Workspace.Version.Comment);
                Assert.Equal(0, form.VersionList.SelectedIndex);
            }
        });

        [WindowFact]
        public void AFileOfAnotherDeviceIsRefusedBeforeReading() => WindowThread.Run(async () =>
        {
            WorkspaceFixtures.WritePanelFile(NewPath);
            using (var form = await Start(false))
            {
                await form.Load();
                Assert.Contains("new.dpar", Assert.Single(_dialogs.Messages));
                Assert.Null(form.Workspace.Loaded);
                Assert.Null(form.Workspace.File);
                Assert.Equal(new[] { 1, 2, 3 }, GetNumbers(NewPath));
            }
        });

        [WindowFact]
        public void UpdatingTheLastVersionNeedsAConfirmation() => WindowThread.Run(async () =>
        {
            using (var form = await Start(true))
            {
                _dialogs.OnSave = (offer, start) =>
                {
                    _offers.Add(offer);
                    return _offers.Count > 1 ? null : new SaveChoice(SaveTarget.UpdateLast);
                };
                await form.Load();
                Assert.Equal(2, _offers.Count);
                Assert.Equal(new[] { 1 }, GetNumbers(ArchivePath));

                _offers.Clear();
                _dialogs.Updates = true;
                Assert.True(await form.Save());
                Assert.Equal(new[] { 2 }, GetNumbers(ArchivePath));
            }
        });

        [WindowFact]
        public void AfterAFailureTheUserIsAskedAgain() => WindowThread.Run(async () =>
        {
            File.WriteAllText(NewPath, "another file");
            var other = Path.Combine(Folder, "other.dpar");
            using (var form = await Start(true))
            {
                _dialogs.OnSave = (offer, start) =>
                {
                    if (start != null)
                    {
                        Assert.Null(start.Path);
                        Assert.Equal("kept", start.Comment);
                        _dialogs.SaveFile = other;
                    }

                    return start ?? new SaveChoice(SaveTarget.NewFile, comment: "kept");
                };
                await form.Load();
                Assert.Equal("The file already exists.", Assert.Single(_dialogs.Messages));
                Assert.Equal("another file", File.ReadAllText(NewPath));
                Assert.Equal(new[] { 1 }, GetNumbers(other));
                Assert.All(_dialogs.SaveFiles, f => Assert.False(f.CanExist));
            }
        });

        [WindowTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void ACancelledLoadingCanBeSaved(bool saves) => WindowThread.Run(async () =>
        {
            _dialogs.SavesIncomplete = saves;
            using (var form = await Start(true))
            using (var gate = new ManualResetEventSlim(true))
            {
                var count = 0;
                _device.OnRequest = number =>
                {
                    if (form.Workspace.Operation == WorkspaceOperation.Loading && ++count == 5)
                        gate.Reset();
                    gate.Wait();
                };
                var loading = form.Load();
                await Wait(() => !gate.IsSet && form.OperationText.Contains(" of "));
                Assert.StartsWith("Loading from the device…", form.OperationText);
                Assert.True(form.CancelOperation.Visible);
                form.CancelOperation.PerformClick();
                gate.Set();
                await loading;
                Assert.Equal(ReadEnd.Cancelled, Assert.Single(_dialogs.Incomplete));
                Assert.Equal("", form.OperationText);
                Assert.Equal(saves ? new[] { 1, 2 } : new[] { 1 }, GetNumbers(ArchivePath));
                Assert.Equal(saves, form.Workspace.Loaded == null);
                Assert.Equal(ConnectionState.Online, form.Workspace.Connection);
            }
        });

        [WindowFact]
        public void AMissingMeasuredValueAloneLeadsToNoQuestion() => WindowThread.Run(async () =>
        {
            using (var form = await Start(true, DriveFixtures.AddMeasured(_device, 2)))
            {
                _device.Registers.Remove(DriveFixtures.MeasuredRegister);
                await form.Load();
                Assert.Empty(_dialogs.Incomplete);
                Assert.Equal("U9.00", Assert.Single(Assert.Single(_offers).MissingMeasured).Key.Key.ToString());
                Assert.Equal((2, true), (form.Workspace.Version.Number, form.Workspace.Version.IsComplete));
            }
        });

        /// <summary>The version is complete, but the reading did not finish, and the user should know.</summary>
        [WindowTheory]
        [InlineData(true, ReadEnd.Cancelled)]
        [InlineData(false, ReadEnd.DeviceLost)]
        public void AnInterruptionAmongTheMeasuredValuesIsAskedAbout(bool isCancelled, ReadEnd end) => WindowThread.Run(async () =>
        {
            using (var form = await Start(true, DriveFixtures.AddMeasured(_device, 8, 16)))
            using (var gate = new ManualResetEventSlim(true))
            {
                var isReached = false;
                _device.GetFault = (number, request) =>
                {
                    if (form.Workspace.Operation != WorkspaceOperation.Loading || !isReached && request.Register != DriveFixtures.MeasuredRegister)
                        return null;
                    if (isCancelled && !isReached)
                        gate.Reset();
                    isReached = true;
                    gate.Wait();
                    return Fault.Silent;
                };
                var loading = form.Load();
                if (isCancelled)
                {
                    await Wait(() => !gate.IsSet);
                    form.CancelOperation.PerformClick();
                    gate.Set();
                }

                await loading;
                Assert.Equal(end, Assert.Single(_dialogs.Incomplete));
                var offer = Assert.Single(_offers);
                Assert.Empty(offer.Missing);
                Assert.Equal(8, offer.MissingMeasured.Count(m => m.Key.Key.ToString().StartsWith("U9.")));
                Assert.True(form.Workspace.Version.IsComplete);
            }
        });

        [WindowFact]
        public void ALostDeviceIsToldAndWhatWasReadCanBeSaved() => WindowThread.Run(async () =>
        {
            using (var form = await Start(true))
            {
                var count = 0;
                _device.OnRequest = number =>
                {
                    if (form.Workspace.Operation == WorkspaceOperation.Loading && ++count == 5)
                        _device.IsAbsent = true;
                };
                await form.Load();
                Assert.NotEqual(ReadEnd.Finished, Assert.Single(_dialogs.Incomplete));
                Assert.Equal(new[] { 1, 2 }, GetNumbers(ArchivePath));
                Assert.False(form.Workspace.Version.IsComplete);
            }
        });

        [WindowTheory]
        [InlineData(DialogResult.Cancel)]
        [InlineData(DialogResult.No)]
        [InlineData(DialogResult.Yes)]
        public void OpeningAFileAsksFirst(DialogResult answer) => WindowThread.Run(async () =>
        {
            OnlineFixtures.WriteDriveFile(NewPath, _device);
            using (var form = await StartWithUnsaved())
            {
                _dialogs.Unsaved = answer;
                await form.OpenFile(NewPath);
                Assert.Equal(1, _dialogs.UnsavedCount);
                Assert.Equal(answer == DialogResult.Cancel ? ArchivePath : NewPath, form.Workspace.File.Path);
                Assert.Equal(answer == DialogResult.Cancel, form.Workspace.Loaded != null);
                Assert.Equal(answer == DialogResult.Yes ? new[] { 1, 2 } : new[] { 1 }, GetNumbers(ArchivePath));
            }
        });

        [WindowFact]
        public void AnotherVersionAsksFirst() => WindowThread.Run(async () =>
        {
            using (var form = await StartWithUnsaved())
            {
                await form.Disconnect();
                Assert.Equal(-1, form.VersionList.SelectedIndex);
                Assert.NotNull(form.Workspace.Loaded);
                form.VersionList.SelectedIndex = 0;
                await Wait(() => form.VersionList.SelectedIndex == -1);
                Assert.Equal(1, _dialogs.UnsavedCount);
                Assert.NotNull(form.Workspace.Loaded);

                _dialogs.Unsaved = DialogResult.No;
                form.VersionList.SelectedIndex = 0;
                await Wait(() => form.Workspace.Loaded == null);
                Assert.Equal(0, form.VersionList.SelectedIndex);
                Assert.DoesNotContain("not saved", form.SourceText);
            }
        });

        [WindowFact]
        public void ClosingAsksFirst() => WindowThread.Run(async () =>
        {
            using (var form = await StartWithUnsaved())
            {
                form.Close();
                form.Close();
                await Wait(() => _dialogs.UnsavedCount == 1);
                await Task.Delay(50);
                Assert.True(form.Visible);
                Assert.Equal(1, _dialogs.UnsavedCount);
                Assert.Equal(ConnectionState.Online, form.Workspace.Connection);

                _dialogs.Unsaved = DialogResult.Yes;
                form.Close();
                await Wait(() => form.IsDisposed);
                Assert.Equal(new[] { 1, 2 }, GetNumbers(ArchivePath));
                Assert.Equal(0, _device.OpenPorts);
            }
        });

        [WindowFact]
        public void ClosingWithoutSavingAsksOnlyOnce() => WindowThread.Run(async () =>
        {
            _dialogs.Unsaved = DialogResult.No;
            using (var form = await StartWithUnsaved())
            {
                form.Close();
                await Wait(() => form.IsDisposed);
                Assert.Equal(1, _dialogs.UnsavedCount);
                Assert.Equal(new[] { 1 }, GetNumbers(ArchivePath));
            }
        });

        [WindowFact]
        public void ClosingWhileSavingWaitsForTheFile() => WindowThread.Run(async () =>
        {
            using (var form = await StartWithUnsaved())
            {
                var saving = form.Save();
                Assert.Equal(WorkspaceOperation.Saving, form.Workspace.Operation);
                form.Close();
                Assert.True(form.Visible);
                Assert.True(await saving);
                await Wait(() => form.IsDisposed);
                Assert.Equal(new[] { 1, 2 }, GetNumbers(ArchivePath));
                Assert.Equal(0, _dialogs.UnsavedCount);
            }
        });
    }
}
