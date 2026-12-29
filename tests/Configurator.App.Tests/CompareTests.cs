using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Archives;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.App.Tests
{
    /// <summary>Story 4 in the windows.</summary>
    [Collection(nameof(WindowTests))]
    public class CompareTests : TemporaryFolder
    {
        private readonly TestDialogs _dialogs = new TestDialogs { OnConnect = proposal => OnlineFixtures.Direct(proposal.Description) };

        /// <summary>The panel, with a second file of another revision.</summary>
        internal static ComparisonOffer CreateOffer(string folder) => Task.Run(async () =>
        {
            var path = Path.Combine(folder, "panel.dpar");
            File.Delete(path);
            WorkspaceFixtures.WritePanelFile(path);
            using (var workspace = new Workspace())
            {
                await workspace.Open(path);
                Assert.NotNull((await workspace.OpenOther(WriteRevised(folder))).File);
                return workspace.GetComparisonOffer();
            }
        }).GetAwaiter().GetResult();

        private static string WriteRevised(string folder)
        {
            var path = Path.Combine(folder, "a second file with a long name.dpar");
            File.Delete(path);
            var yaml = WorkspaceFixtures.Yaml.Replace("revision: 1", "revision: 2");
            var version = new ValueVersion(OnlineFixtures.Describe(yaml).Description, ArchiveFixtures.Time, ValueOrigin.Device, "1",
                WorkspaceFixtures.PanelValues(("LIM", WorkspaceFixtures.Number(6))));
            Assert.True(ParameterArchive.Create(path, System.Text.Encoding.UTF8.GetBytes(yaml), version, true).Succeeded);
            return path;
        }

        private MainForm Create(Workspace workspace = null)
        {
            var form = AppFixtures.CreateMain(Folder, _dialogs, workspace: workspace);
            form.Show();
            return form;
        }

        private static ComparisonSource Find(ComparisonOffer offer, int number) => offer.GetSources(null).Single(s => s.Version?.Number == number);

        private static string Show(MainForm form, string number, int column)
        {
            var index = Enumerable.Range(0, form.Grid.RowCount).Single(i => form.Grid.GetRow(i).ToString() == number);
            return (string)form.Grid[column, index].FormattedValue;
        }

        [WindowFact]
        public void TwoVersionsStandSideBySide() => WindowThread.Run(async () =>
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            _dialogs.OnCompare = (offer, open) => (Find(offer, 1), Find(offer, 2));
            using (var form = Create())
            {
                await form.OpenFile(ArchivePath);
                form.DisplayList.SelectedIndex = 1;
                Assert.Equal(WorkspaceDisplay.Comparison, form.Workspace.Display);
                Assert.Equal(1, form.DisplayList.SelectedIndex);
                Assert.Equal("Version 1", form.Grid.Columns[2].HeaderText);
                Assert.Equal("Version 2", form.Grid.Columns[ParameterGrid.SecondColumn].HeaderText);
                Assert.True(form.Grid.Columns[ParameterGrid.SecondColumn].Visible);
                Assert.Contains("comparison: device.dpar · version 1 – device.dpar · version 2", form.SourceText);
                Assert.Contains("different: 3, not comparable: 2", form.SourceText);
                Assert.Equal("≠ ? 7", Show(form, "B1", ParameterGrid.SecondColumn));

                form.Workspace.Rows.CloseAll();
                Assert.Equal("different: 2", Show(form, "Basic", ParameterGrid.SecondColumn));
                form.GoToDifference(true);
                Assert.Equal("B1", form.Grid.CurrentTreeRow.ToString());
                Assert.Contains("Version 2: ? 7", form.DetailsText);
                Assert.Equal("", Show(form, "Basic", ParameterGrid.SecondColumn));
                form.GoToDifference(false);
                Assert.Equal("OLD.9", form.Grid.CurrentTreeRow.ToString());

                form.ShowOnlyDifferences();
                Assert.Equal(new[] { "B1", "B4", "OLD.9" }, Enumerable.Range(0, form.Grid.RowCount).Select(form.Grid.GetRow).Where(r => r.Key != null).Select(r => r.ToString()));

                form.DisplayList.SelectedIndex = 0;
                Assert.Equal("Value", form.Grid.Columns[2].HeaderText);
                Assert.False(form.Grid.Columns[ParameterGrid.SecondColumn].Visible);
                Assert.Empty(_dialogs.Messages);
            }
        });

        /// <summary>The list, the menu and the line of the sources show the same mode (research R-27).</summary>
        [WindowFact]
        public void TheModeIsChosenInTheListAndInTheMenu() => WindowThread.Run(async () =>
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            Assert.True(ParameterArchive.Open(ArchivePath).Value.AddVersion(WorkspaceFixtures.Version(values: WorkspaceFixtures.PanelValues(
                ("LIM", WorkspaceFixtures.Number(6)), ("IO", WorkspaceFixtures.Number(9)))), true).Succeeded);
            _dialogs.OnCompare = (offer, open) => (Find(offer, 1), Find(offer, 4));
            using (var form = Create())
            {
                await form.OpenFile(ArchivePath);
                var item = form.MainMenuStrip.Items.Cast<ToolStripMenuItem>().SelectMany(m => m.DropDownItems.OfType<ToolStripMenuItem>()).Single(i => i.Name == "Menu_CompareEverything");
                Assert.Equal(new[] { "Values", "Compare…" }, form.DisplayList.Items.Cast<string>());
                Assert.Equal((false, false), (item.Enabled, item.Checked));

                form.DisplayList.SelectedIndex = 1;
                Assert.Equal(new[] { "Values", "Comparison: settings", "Comparison: everything" }, form.DisplayList.Items.Cast<string>());
                AssertMode(1, false, "compared: settings, different: 1, not comparable: 1");
                form.Workspace.Rows.OpenAll();
                form.Grid.Choose(OnlineFixtures.Find(form.Workspace, "IO"));
                Assert.Contains("Not compared, because only the settings are compared.", form.DetailsText);
                Assert.DoesNotContain("≠", Show(form, "IO", ParameterGrid.SecondColumn));

                // The dialog is not asked again.
                _dialogs.OnCompare = null;
                form.DisplayList.SelectedIndex = 2;
                AssertMode(2, true, "compared: everything, different: 2, not comparable: 1");
                Assert.Equal("IO", form.Grid.CurrentTreeRow.ToString());
                Assert.DoesNotContain("Not compared", form.DetailsText);
                Assert.StartsWith("≠ ", Show(form, "IO", ParameterGrid.SecondColumn));

                item.PerformClick();
                AssertMode(1, false, "compared: settings, ");
                item.PerformClick();
                AssertMode(2, true, "compared: everything, ");

                // The keys of the list do the same.
                form.DisplayList.Focus();
                SendMessage(form.DisplayList.Handle, 0x100, (IntPtr)(int)Keys.Up, IntPtr.Zero);
                AssertMode(1, false, "compared: settings, ");
                SendMessage(form.DisplayList.Handle, 0x100, (IntPtr)(int)Keys.Down, IntPtr.Zero);
                AssertMode(2, true, "compared: everything, ");

                form.DisplayList.SelectedIndex = 0;
                Assert.Equal(new[] { "Values", "Compare…" }, form.DisplayList.Items.Cast<string>());
                Assert.Equal((false, false), (item.Enabled, item.Checked));
                Assert.DoesNotContain("compared: ", form.SourceText);
                Assert.Empty(_dialogs.Messages);

                void AssertMode(int index, bool isEverything, string text)
                {
                    Assert.Equal((index, true, isEverything), (form.DisplayList.SelectedIndex, item.Enabled, item.Checked));
                    Assert.Equal(isEverything ? ComparisonMode.Everything : ComparisonMode.Settings, form.Workspace.ComparisonMode);
                    Assert.Contains(text, form.SourceText);
                }
            }
        });

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        [WindowFact]
        public void GivingUpChangesNothing() => WindowThread.Run(async () =>
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            using (var form = Create())
            {
                Assert.False(form.Compare());
                Assert.Equal("Open a file first.", Assert.Single(_dialogs.Messages));
                await form.OpenFile(ArchivePath);
                form.DisplayList.SelectedIndex = 1;
                Assert.Equal(0, form.DisplayList.SelectedIndex);
                Assert.Equal(WorkspaceDisplay.Values, form.Workspace.Display);
            }
        });

        [WindowFact]
        public void ASecondFileIsNamedInItsColumn() => WindowThread.Run(async () =>
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            Func<Task<ParameterArchive>> open = null;
            ComparisonOffer offer = null;
            _dialogs.OnCompare = (o, f) =>
            {
                (offer, open) = (o, f);
                return null;
            };
            using (var form = Create())
            {
                await form.OpenFile(ArchivePath);
                form.Compare();

                var drive = Path.Combine(Folder, "drive.dpar");
                OnlineFixtures.WriteDriveFile(drive, DriveFixtures.Create());
                _dialogs.FileToOpen = drive;
                Assert.Null(await open());
                Assert.Contains("“drive.dpar” belongs to another type of device", Assert.Single(_dialogs.Messages));
                File.WriteAllText(drive, "nothing");
                _dialogs.Problems.Clear();
                Assert.Null(await open());
                Assert.Equal("device.dpar", Assert.Single(_dialogs.Problems).KeptFile);

                _dialogs.FileToOpen = WriteRevised(Folder);
                var other = await open();
                _dialogs.OnCompare = (o, f) => (Find(o, 1), o.GetSources(other).Last());
                Assert.True(form.Compare());
                Assert.Equal("a second file … · Version 1", form.Grid.Columns[ParameterGrid.SecondColumn].HeaderText);
                Assert.Equal(1, form.Workspace.Rows.Differences);
                Assert.Equal(ArchivePath, form.Workspace.File.Path);
            }
        });

        [WindowFact]
        public void ComparingWithTheDeviceShowsTheProgress() => WindowThread.Run(async () =>
        {
            var device = DriveFixtures.Create();
            OnlineFixtures.WriteDriveFile(ArchivePath, device);
            DriveFixtures.Set(device, "F1.00", 99);
            _dialogs.OnCompare = (offer, open) => (offer.First, offer.Second);
            using (var form = Create(OnlineFixtures.Create(device, true)))
            {
                await form.OpenFile(ArchivePath);
                await form.Connect();
                Assert.Equal(new[] { "Values", "File and device", "Compare…" }, form.DisplayList.Items.Cast<string>());
                Assert.True(form.Compare());
                Assert.StartsWith("Reading for the comparison…" + Environment.NewLine, form.OperationText);
                Assert.False(form.CancelOperation.Visible);
                for (var i = 0; i < 1000 && form.Workspace.ComparisonProgress != null; i++)
                    await Task.Delay(10);
                Assert.Equal("", form.OperationText);
                Assert.Equal("Device", form.Grid.Columns[ParameterGrid.SecondColumn].HeaderText);
                Assert.Contains("different: 1, ", form.SourceText);
                form.GoToDifference(true);
                Assert.Equal("F1.00", form.Grid.CurrentTreeRow.ToString());
                Assert.Empty(device.Writes);
            }
        });

        [WindowFact]
        public void TheDialogNeedsTwoDifferentSources() => WindowThread.Run(async () =>
        {
            AppText.SetLanguage("en");
            var offer = CreateOffer(Folder);
            using (var dialog = AppFixtures.Place(new CompareDialog(offer, owner => Task.FromResult(offer.Other))))
            {
                dialog.Show();
                Assert.Equal((3, 2), (dialog.First.Version.Number, dialog.Second.Version.Number));
                Assert.Equal(4, dialog.FirstList.Items.Count);
                Assert.Equal(("", true), (dialog.HintText, dialog.Accept.Enabled));
                dialog.SecondList.SelectedIndex = dialog.FirstList.SelectedIndex;
                Assert.Equal(("Choose two different sources.", false), (dialog.HintText, dialog.Accept.Enabled));

                await dialog.AddFile();
                Assert.Same(offer.Other, dialog.Second.File);
                Assert.Equal(3, dialog.First.Version.Number);
                Assert.True(dialog.Accept.Enabled);
                Assert.StartsWith("The second file has another description", dialog.HintText);
                Assert.StartsWith("a second file with a long name.dpar · 1 · ", dialog.SecondList.Text);
            }
        });
    }
}
