using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.App.Tests
{
    /// <summary>The main window with the simulated drive on a thread of its own.</summary>
    [Collection(nameof(WindowTests))]
    public class OnlineTests : TemporaryFolder
    {
        private readonly SimulatedDevice _device = DriveFixtures.Create();
        private readonly TestDialogs _dialogs = new TestDialogs
        {
            OnChoose = entries => OnlineFixtures.Describe(OnlineFixtures.DriveYaml),
            OnConnect = proposal => OnlineFixtures.Direct(proposal.Description)
        };

        private MainForm Create(Func<IReadOnlyList<AdapterInfo>> adapters = null)
        {
            var form = AppFixtures.CreateMain(Folder, _dialogs, workspace: OnlineFixtures.Create(_device, true, adapters));
            form.Show();
            return form;
        }

        internal static IdentityResult CompareWithOther()
        {
            using (var session = DriveFixtures.Open(DriveFixtures.Create()))
                return session.Compare(new DeviceIdentity("Another model", "9.99", "A-1"));
        }

        private static async Task Wait(Func<bool> condition)
        {
            for (var i = 0; i < 1000 && !condition(); i++)
                await Task.Delay(10);
            Assert.True(condition());
        }

        private static bool IsRead(MainForm form) => form.Grid.DisplayedRows.Count > 0 &&
            form.Grid.DisplayedRows.Where(r => r.Item != null).Select(r => form.Workspace.Values.Get(r).State).All(s => s != RowState.Waiting && s != RowState.NotRead);

        private static string Show(MainForm form, string number, int column)
        {
            var index = Enumerable.Range(0, form.Grid.RowCount).Single(i => form.Grid.GetRow(i).ToString() == number);
            return (string)form.Grid[column, index].FormattedValue;
        }

        [WindowFact]
        public void ConnectsWithoutAFileAndReadsWhatIsVisible() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                form.Size = form.MinimumSize;
                Assert.Contains("Offline", form.SourceText);
                Assert.Equal("&Connect", form.ConnectionButton.Text);
                await form.Connect();
                Assert.False(form.IsHintShown);
                Assert.Equal("Disco&nnect", form.ConnectionButton.Text);
                await Wait(() => IsRead(form));
                Assert.True(form.Grid.DisplayedRows.Count < form.Grid.RowCount);
                var known = Enumerable.Range(0, form.Grid.RowCount).Select(form.Grid.GetRow).Where(r => r.Item != null).ToList();
                Assert.Contains(known, r => form.Workspace.Values.Get(r).State == RowState.NotRead);

                Assert.Contains("Online", form.SourceText);
                Assert.Contains("COM7, 38400 8N1, address 1", form.SourceText);
                Assert.StartsWith(form.Workspace.Description.Device.Manufacturer, form.Text);

                form.Grid.FirstDisplayedScrollingRowIndex = form.Grid.RowCount - 1;
                await Wait(() => IsRead(form));
                Assert.Equal(form.Grid.RowCount - 1, Enumerable.Range(0, form.Grid.RowCount).Last(i => form.Grid.DisplayedRows.Contains(form.Grid.GetRow(i))));
                Assert.Empty(_device.Writes);

                await form.Disconnect();
                Assert.True(form.IsHintShown);
                Assert.Equal(0, form.Grid.RowCount);
                Assert.Equal(0, _device.OpenPorts);
                form.Close();
            }

            var settings = ProgramSettings.Load(Path.Combine(Folder, ProgramSettings.FileName));
            Assert.Equal("COM7", settings.Port);
            Assert.Equal(DriveFixtures.Settings.ToString(), settings.Connection.ToString());
            Assert.Equal(("example.drive22", "22", "SN-0042"), (settings.Device.DescriptionId, settings.Device.Model, settings.Device.Serial));
        });

        private MainForm Create(SimulatedLines lines)
        {
            var form = AppFixtures.CreateMain(Folder, _dialogs, workspace: OnlineFixtures.Create(lines, true));
            form.Show();
            return form;
        }

        /// <summary>Research R-20: from "Connect" over the search to the values.</summary>
        [WindowFact]
        public void FindsAndConnectsADevice() => WindowThread.Run(async () =>
        {
            var lines = OnlineFixtures.CreateKinds();
            _dialogs.OnSearch = async dialog =>
            {
                dialog.Scan.PerformClick();
                await Wait(() => dialog.List.Items.Count > 1);
                dialog.List.Items[1].Selected = true;
                dialog.Connect.PerformClick();
            };
            using (var form = Create(lines))
            {
                await form.Connect();
                Assert.Equal("SN-0003", form.Workspace.Device.Serial);
                await Wait(() => IsRead(form));
                Assert.Contains("COM7, 38400 8N1, address 3", form.SourceText);
                Assert.Contains("identity: matches", form.SourceText);
                Assert.Empty(lines.Writes);
                await form.Disconnect();

                // Now it is the device of the previous session, also for another run of the program.
                form.Close();
            }

            _dialogs.OnSearch = async dialog =>
            {
                dialog.Scan.PerformClick();
                await Wait(() => dialog.List.Items.Count == 4);
                dialog.List.Items.Cast<ListViewItem>().Single(i => i.Group.Header == "Previous session").Selected = true;
                dialog.Connect.PerformClick();
            };
            using (var form = Create(lines))
            {
                await form.Connect();
                Assert.Equal("SN-0003", form.Workspace.Device.Serial);
            }
        });

        [WindowFact]
        public void AfterAFailureTheListAndTheSettingsAreStillThere() => WindowThread.Run(async () =>
        {
            var lines = new SimulatedLines();
            var line = lines.Add("COM7");
            lines.AddDrive(line, DriveFixtures.Settings);
            var shown = new List<string>();
            _dialogs.OnSearch = async dialog =>
            {
                shown.Add($"{dialog.List.Items.Count} {dialog.BaudRate.Text} {dialog.Address.Text} {dialog.AnswerTime.Value}");
                if (shown.Count == 3)
                {
                    dialog.Close.PerformClick();
                    return;
                }

                if (shown.Count == 1)
                {
                    dialog.BaudRate.Text = "38400";
                    dialog.AnswerTime.Value = 300;
                    dialog.Scan.PerformClick();
                    await Wait(() => dialog.Scan.Text == "&Scan");
                }

                line.SetInUse();
                dialog.List.Items[0].Selected = true;
                dialog.Connect.PerformClick();
            };
            using (var form = Create(lines))
            {
                await form.Connect();
                Assert.Equal(new[] { "0 Any Any 500", "1 38400 Any 300", "1 38400 Any 300" }, shown);
                Assert.Equal(2, _dialogs.Messages.Count);
                Assert.Equal(ConnectionState.Offline, form.Workspace.Connection);
            }
        });

        /// <summary>Found on a real drive: the list still had the interface of the description before the file was saved.</summary>
        [WindowFact]
        public void AfterSavingTheDeviceOfTheListCanBeConnectedAgain() => WindowThread.Run(async () =>
        {
            var lines = new SimulatedLines();
            lines.AddDrive(lines.Add("COM7"), DriveFixtures.Settings);
            var kinds = new List<string>();
            _dialogs.OnSearch = async dialog =>
            {
                if (dialog.List.Items.Count == 0)
                {
                    dialog.Scan.PerformClick();
                    await Wait(() => dialog.Scan.Text == "&Scan");
                }

                kinds.Add(dialog.List.Items[0].Group.Header);
                dialog.List.Items[0].Selected = true;
                dialog.Connect.PerformClick();
            };
            using (var form = Create(lines))
            {
                await form.Connect();
                await Wait(() => IsRead(form));
                await form.Disconnect();
                OnlineFixtures.WriteDriveFile(ArchivePath, DriveFixtures.Create());
                await form.OpenFile(ArchivePath);
                await form.Connect();
                Assert.Equal(ConnectionState.Online, form.Workspace.Connection);
                Assert.Equal(new[] { "Found", "Previous session" }, kinds);
                Assert.Empty(_dialogs.Messages);
            }
        });

        /// <summary>The warning of the dialog stays in the main window (FR-015c).</summary>
        [WindowFact]
        public void ADeviceThatIsNotIdentifiedIsNamedSoWhileItIsConnected() => WindowThread.Run(async () =>
        {
            _dialogs.OnChoose = entries => OnlineFixtures.Describe(OnlineFixtures.DriveYaml.Replace("\r\n", "\n")
                .Replace("  match: [ { parameter: \"F0.00\", equals: 22 } ]\n", "  probe: \"F0.00\"\n"));
            using (var form = Create())
            {
                await form.Connect();
                Assert.Contains("device not identified", form.SourceText);
                Assert.DoesNotContain("identity:", form.SourceText);
                await form.Disconnect();
                Assert.DoesNotContain("not identified", form.SourceText);
            }
        });

        [WindowFact]
        public void ADescriptionWithoutAUsableInterfaceNeedsNoDialog() => WindowThread.Run(async () =>
        {
            var yaml = "format: 1\ndevice: { id: example.net, revision: 1, name: Net, manufacturer: Example, author: A, source: \"-\", verified: false }\n" +
                       "interfaces:\n  - { id: lan, type: modbus-tcp, port: 502, unitId: 1 }\n" +
                       "identification: none\nparameters:\n  - { id: \"1\", name: Value, address: { modbus: { area: holding, register: 1 } }, type: uint16, access: read }\n";
            _dialogs.OnChoose = entries => OnlineFixtures.Describe(yaml);
            _dialogs.OnConnect = proposal => throw new InvalidOperationException();
            using (var form = Create())
            {
                await form.Connect();
                Assert.NotEmpty(Assert.Single(_dialogs.Messages));
            }
        });

        /// <summary>SC-009 also counts for the dialog.</summary>
        [WindowFact]
        public void TheDialogReactsWhileALineIsSilent() => WindowThread.Run(async () =>
        {
            var lines = new SimulatedLines();
            lines.Add("COM7");
            var pause = 0L;
            using (var gate = new ManualResetEventSlim(false))
            {
                lines.OnRequest = number => gate.Wait(30000);
                _dialogs.OnSearch = async dialog =>
                {
                    dialog.Scan.PerformClick();
                    await Wait(() => lines.Requests.Count == 1);
                    var watch = Stopwatch.StartNew();
                    var last = 0L;
                    for (var i = 0; i < 40; i++)
                    {
                        dialog.List.Focus();
                        dialog.Refresh();
                        await Task.Delay(1);
                        pause = Math.Max(pause, watch.ElapsedMilliseconds - last);
                        last = watch.ElapsedMilliseconds;
                    }

                    dialog.Close.PerformClick();
                    pause = Math.Max(pause, watch.ElapsedMilliseconds - last);
                    Assert.Single(lines.Requests);
                    gate.Set();
                };
                using (var form = Create(lines))
                {
                    await form.Connect();
                    Assert.Equal((ConnectionState.Offline, 0), (form.Workspace.Connection, lines.OpenPorts));
                }
            }

            Assert.True(pause < 200, pause + " ms");
        });

        [WindowFact]
        public void ReadsAfterOpeningRowsSearchingAndResizing() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                form.Size = form.MinimumSize;
                await form.Connect();
                await Wait(() => IsRead(form));
                form.Workspace.Rows.OpenAll();
                await Wait(() => IsRead(form));
                form.SearchBox.Text = "F0.2";
                await Wait(() => IsRead(form));
                Assert.Contains(form.Grid.DisplayedRows, r => r.ToString() == "F0.24");
                form.SearchBox.Text = "";
                form.Height *= 2;
                await Wait(() => IsRead(form));
            }
        });

        /// <summary>SC-009: the window does not wait for the device.</summary>
        [WindowFact]
        public void TheWindowReactsWhileTheDeviceIsSilent() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            using (var gate = new ManualResetEventSlim(true))
            {
                // Not for ever, so that a window that waits for the device fails the test.
                _device.OnRequest = number => gate.Wait(5000);
                await form.Connect();
                await Wait(() => IsRead(form));
                gate.Reset();
                var before = _device.Requests.Count;
                var watch = Stopwatch.StartNew();
                form.Workspace.ReadAgain();
                var pause = watch.ElapsedMilliseconds;
                await Wait(() => _device.Requests.Count > before);

                var last = watch.ElapsedMilliseconds;
                for (var i = 0; i < 40; i++)
                {
                    form.Grid.FirstDisplayedScrollingRowIndex = i % form.Grid.RowCount;
                    form.Grid.CurrentCell = form.Grid[0, i % form.Grid.RowCount];
                    form.Update();
                    await Task.Delay(1);
                    pause = Math.Max(pause, watch.ElapsedMilliseconds - last);
                    last = watch.ElapsedMilliseconds;
                }

                Assert.True(pause < 200, pause + " ms");
                Assert.Equal(before + 1, _device.Requests.Count);
                gate.Set();
                await Wait(() => IsRead(form));
            }
        });

        [WindowFact]
        public void ShowsTheFileAndTheDeviceSideBySide() => WindowThread.Run(async () =>
        {
            OnlineFixtures.WriteDriveFile(ArchivePath, _device);
            DriveFixtures.Set(_device, "F0.07", 6000);
            using (var form = Create())
            {
                await form.OpenFile(ArchivePath);
                Assert.Equal(new[] { "Values", "Compare…" }, form.DisplayList.Items.Cast<string>());
                await form.Connect();
                form.Workspace.Rows.OpenAll();
                await Wait(() => IsRead(form));
                Assert.True(form.DisplayList.Enabled);
                var device = Show(form, "F0.07", 2);
                Assert.False(form.Grid.Columns[ParameterGrid.SecondColumn].Visible);

                form.DisplayList.SelectedIndex = 1;
                Assert.True(form.Grid.Columns[ParameterGrid.SecondColumn].Visible);
                Assert.Equal(3, form.Grid.Columns[ParameterGrid.SecondColumn].DisplayIndex);
                Assert.Equal("File", form.Grid.Columns[2].HeaderText);
                Assert.Equal("Device", form.Grid.Columns[ParameterGrid.SecondColumn].HeaderText);
                Assert.NotEqual(device, Show(form, "F0.07", 2));
                Assert.Equal("≠ " + device, Show(form, "F0.07", ParameterGrid.SecondColumn));
                Assert.Equal(Show(form, "F0.08", 2), Show(form, "F0.08", ParameterGrid.SecondColumn));
                form.Grid.CurrentCell = form.Grid[0, Enumerable.Range(0, form.Grid.RowCount).Single(i => form.Grid.GetRow(i).ToString() == "F0.07")];
                Assert.Contains("The values differ.", form.DetailsText);

                await form.Disconnect();
                Assert.False(form.Grid.Columns[ParameterGrid.SecondColumn].Visible);
                Assert.Equal("Value", form.Grid.Columns[2].HeaderText);
                Assert.Equal(0, form.DisplayList.SelectedIndex);
            }
        });

        [WindowFact]
        public void AfterAFailureTheDialogComesAgain() => WindowThread.Run(async () =>
        {
            _device.IsAbsent = true;
            var asked = new List<string>();
            _dialogs.OnConnect = proposal =>
            {
                asked.Add(proposal.Description.Description.Device.Id);
                return asked.Count > 2 ? null : OnlineFixtures.Direct(proposal.Description);
            };
            using (var form = Create())
            {
                await form.Connect();
                Assert.Equal(3, asked.Count);
                Assert.Equal(2, _dialogs.Messages.Count);
                Assert.All(_dialogs.Messages, Assert.NotEmpty);
                Assert.True(form.IsHintShown);
                Assert.Equal(ConnectionState.Offline, form.Workspace.Connection);

                // Without a device there is nothing to ask about.
                _dialogs.OnChoose = entries => null;
                await form.Connect();
                Assert.Equal(3, asked.Count);
            }
        });

        [WindowFact]
        public void ConnectingCanBeCancelled() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            using (var gate = new ManualResetEventSlim(false))
            {
                _device.OnRequest = number => gate.Wait();
                var connecting = form.Connect();
                await Wait(() => _device.Requests.Count == 1);
                Assert.Equal("Connecting…", form.OperationText);
                Assert.True(form.CancelOperation.Visible);
                form.CancelOperation.PerformClick();
                Assert.False(form.CancelOperation.Enabled);
                gate.Set();
                await connecting;
                Assert.Equal("", form.OperationText);
                Assert.False(form.CancelOperation.Visible);
                Assert.Empty(_dialogs.Messages);
                Assert.Equal(0, _device.OpenPorts);
            }
        });

        [WindowFact]
        public void AnUnpluggedAdapterIsNoticedAndConnectingAgainNeedsNoDialog() => WindowThread.Run(async () =>
        {
            var adapters = new[] { DriveFixtures.Adapter };
            using (var form = Create(() => adapters))
            {
                await form.Connect();
                await Wait(() => IsRead(form));
                adapters = new AdapterInfo[0];
                NativeMethods.SendDeviceChange(form);
                await Wait(() => form.Workspace.Connection == ConnectionState.Lost);
                Assert.StartsWith("Connection lost: ", form.SourceText);
                Assert.Equal("&Connect again", form.ConnectionButton.Text);
                Assert.StartsWith("◄", Show(form, "F0.07", 2));

                // The adapter is not there yet, so the user is asked and gives up.
                var asked = 0;
                _dialogs.OnConnect = proposal =>
                {
                    asked++;
                    return null;
                };
                await form.Connect();
                Assert.Equal(1, asked);
                Assert.Equal(ConnectionState.Lost, form.Workspace.Connection);

                adapters = new[] { DriveFixtures.Adapter };
                await form.Connect();
                Assert.Equal(1, asked);
                Assert.Equal(ConnectionState.Online, form.Workspace.Connection);
                await Wait(() => IsRead(form));
                Assert.DoesNotContain("◄", Show(form, "F0.07", 2));
            }
        });

        [WindowFact]
        public void TellsWhenTheDeviceDiffersFromTheFile() => WindowThread.Run(async () =>
        {
            OnlineFixtures.WriteDriveFile(ArchivePath, _device);
            var register = DriveFixtures.Address(DriveFixtures.Drive.Find("F0.02")).Register;
            _device.Registers[register]++;
            using (var form = Create())
            {
                await form.OpenFile(ArchivePath);
                await form.Connect();
                Assert.Equal(IdentityState.Mismatch, Assert.Single(_dialogs.Devices).State);
                Assert.Contains("identity: differs", form.SourceText);
                using (var dialog = new DeviceFoundDialog(form.Workspace.Description, _dialogs.Devices[0]))
                {
                    Assert.StartsWith("The connected device is not the expected one.", dialog.Heading);
                    Assert.StartsWith("Serial number: differs" + Environment.NewLine, dialog.Content);
                    Assert.Contains("SN-0042", dialog.Content);
                }
            }
        });

        [WindowFact]
        public void AnotherDescriptionNeedsTheConsentOfTheUser() => WindowThread.Run(async () =>
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            using (var form = Create())
            {
                await form.Connect();
                await form.OpenFile(ArchivePath);
                Assert.Equal("device.dpar", Assert.Single(_dialogs.OtherDescriptions));
                Assert.Null(form.Workspace.File);
                Assert.Empty(_dialogs.Problems);
                Assert.Equal(ConnectionState.Online, form.Workspace.Connection);

                _dialogs.Disconnects = true;
                await form.OpenFile(ArchivePath);
                Assert.NotNull(form.Workspace.File);
                Assert.Equal(ConnectionState.Offline, form.Workspace.Connection);
            }
        });

        [WindowFact]
        public void ClosingTheWindowReleasesThePort() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            using (var gate = new ManualResetEventSlim(true))
            {
                _device.OnRequest = number => gate.Wait();
                await form.Connect();
                await Wait(() => IsRead(form));
                gate.Reset();
                var before = _device.Requests.Count;
                form.Workspace.ReadAgain();
                await Wait(() => _device.Requests.Count > before);
                form.Close();
                form.Close();
                Assert.True(form.Visible);
                Assert.Equal(1, _device.OpenPorts);
                gate.Set();
                await Wait(() => form.IsDisposed);
                Assert.Equal(0, _device.OpenPorts);
            }
        });

        [WindowFact]
        public void ShowsTheExchangedFramesAsText() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                await form.Connect();
                await Wait(() => IsRead(form));
                using (var frames = AppFixtures.Place(new FramesWindow(() => form.Workspace.Frames, () => form.Workspace.Attempt?.Adapter)))
                {
                    frames.Show();
                    var lines = frames.GetText().Split(new[] { Environment.NewLine }, StringSplitOptions.None);
                    Assert.Equal(form.Workspace.Frames.GetFrames().Count, lines.Length);
                    Assert.Equal(lines.Length, frames.List.VirtualListSize);
                    Assert.Matches(@"^\d\d:\d\d:\d\d\.\d{3}\tsent\t01 03( [0-9A-F]{2}){6}$", lines[0]);
                    Assert.Matches(@"^\d\d:\d\d:\d\d\.\d{3}\treceived\t01 03", lines[1]);
                    form.Workspace.ReadAgain();
                    await Wait(() => IsRead(form));
                    frames.ShowNew();
                    Assert.True(frames.List.VirtualListSize > lines.Length);
                }
            }
        });

        /// <summary>Research R-11: a private description in a subfolder must not get into the program.</summary>
        [Fact]
        public void TheProgramHasTheDescriptionsOfTheRepository()
        {
            var folder = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Configurator.slnx")))
                folder = folder.Parent;
            Assert.NotNull(folder);
            var start = new ProcessStartInfo("git", "ls-files -- devices") { WorkingDirectory = folder.FullName, RedirectStandardOutput = true, UseShellExecute = false };
            string[] files;
            using (var git = Process.Start(start))
            {
                files = git.StandardOutput.ReadToEnd().Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                git.WaitForExit();
                Assert.Equal(0, git.ExitCode);
            }

            Assert.Contains("devices/README.md", files);
            Assert.Equal(files.Where(f => f.EndsWith(DescriptionCatalog.FileExtension, StringComparison.Ordinal)).Select(f => f.Substring("devices/".Length)).OrderBy(f => f, StringComparer.Ordinal),
                typeof(MainForm).Assembly.GetManifestResourceNames().Where(n => n.StartsWith(DescriptionCatalog.ResourcePrefix, StringComparison.Ordinal))
                    .Select(n => n.Substring(DescriptionCatalog.ResourcePrefix.Length)).OrderBy(f => f, StringComparer.Ordinal));
            Assert.All(DescriptionCatalog.GetAll(Folder, typeof(MainForm).Assembly), e => Assert.NotNull(e.Description));
        }
    }
}
