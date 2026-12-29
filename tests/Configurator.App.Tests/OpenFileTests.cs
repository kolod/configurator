using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.App.Tests
{
    [Collection(nameof(WindowTests))]
    public class OpenFileTests : TemporaryFolder
    {
        private string SettingsPath => Path.Combine(Folder, ProgramSettings.FileName);

        private static async Task Wait(Func<bool> condition)
        {
            for (var i = 0; i < 1000 && !condition(); i++)
                await Task.Delay(10);
            Assert.True(condition());
        }

        private static string Find(MainForm form, string number, int column)
        {
            var index = form.Workspace.Rows.Rows.ToList().FindIndex(r => r.ToString() == number);
            return (string)form.Grid[column, index].FormattedValue;
        }

        [WindowFact]
        public void OpensTheFileOfTheArgument() => WindowThread.Run(async () =>
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            using (var form = AppFixtures.CreateMain(Folder, startFile: ArchivePath))
            {
                Assert.True(form.Workspace.File == null);
                form.Show();
                Assert.True(form.IsHintShown);
                Assert.False(form.VersionList.Enabled);
                await Wait(() => form.Workspace.File != null && !form.Workspace.IsBusy);
                Assert.False(form.IsHintShown);
                Assert.True(form.VersionList.Enabled);
                Assert.Same(form.Grid, form.Controls.OfType<SplitContainer>().Single().ActiveControl);
                Assert.StartsWith("device.dpar", form.Text);
                Assert.Equal("Simple", Find(form, "B1", 2));
            }
        });

        [Theory]
        [InlineData(true)]
        [InlineData(true, "file.dpar")]
        [InlineData(false, "a.dpar", "b.dpar")]
        [InlineData(false, "/help")]
        [InlineData(false, "--version")]
        [InlineData(false, "")]
        public void AcceptsOneFileAsArgument(bool expected, params string[] arguments) =>
            Assert.Equal(expected, Program.TryGetFile(arguments, out _));

        [WindowFact]
        public void OpensOneDroppedFile() => WindowThread.Run(async () =>
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            var dialogs = new TestDialogs();
            using (var form = AppFixtures.CreateMain(Folder, dialogs))
            {
                form.Show();
                await form.OpenDropped(new[] { ArchivePath, ArchivePath });
                Assert.Null(form.Workspace.File);
                Assert.Equal("Only one file can be opened at a time.", Assert.Single(dialogs.Messages));
                await form.OpenDropped(new[] { ArchivePath });
                Assert.NotNull(form.Workspace.File);
            }
        });

        [WindowFact]
        public void OpensTheFileOfTheDialogAndRemembersItsFolder() => WindowThread.Run(async () =>
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            var dialogs = new TestDialogs();
            using (var form = AppFixtures.CreateMain(Folder, dialogs))
            {
                form.Show();
                await form.ChooseAndOpen();
                Assert.Null(form.Workspace.File);
                dialogs.FileToOpen = ArchivePath;
                await form.ChooseAndOpen();
                Assert.NotNull(form.Workspace.File);
                // The warning about an item that the description does not have is shown as well.
                Assert.True(Assert.Single(dialogs.Problems).Result.Succeeded);
                form.Close();
            }

            using (var form = AppFixtures.CreateMain(Folder, dialogs))
            {
                await form.ChooseAndOpen();
                Assert.Equal(Folder, dialogs.AskedFolder);
            }
        });

        [WindowFact]
        public void ListsTheVersionsAndShowsTheChosenOne() => WindowThread.Run(async () =>
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            using (var form = AppFixtures.CreateMain(Folder))
            {
                form.Show();
                await form.OpenFile(ArchivePath);
                var time = ArchiveFixtures.Time.LocalDateTime.ToString("g", CultureInfo.CurrentCulture);
                Assert.Equal(new[]
                {
                    $"3 · {time} · edited by hand · complete · Panel 5 1.02 A-17 · “simple”",
                    $"2 · {time} · copy made before writing · incomplete · Panel 5 1.02 A-17",
                    $"1 · {time} · read from the device · complete · Panel 5 1.02 A-17 · “after repair”"
                }, form.VersionList.Items.Cast<string>());
                Assert.Equal(0, form.VersionList.SelectedIndex);
                Assert.Contains("version 3", form.SourceText);

                form.VersionList.SelectedIndex = 1;
                Assert.Equal(2, form.Workspace.Version.Number);
                Assert.Equal("? 7", Find(form, "B1", 2));
                Assert.Equal("–", Find(form, "B4", 2));
                Assert.Equal("? 77", Find(form, "OLD.9", 2));
                Assert.Contains("incomplete", form.SourceText);

                form.VersionList.SelectedIndex = 2;
                Assert.Equal("Expert", Find(form, "B1", 2));
                Assert.Contains("device.dpar", form.SourceText);
                Assert.Contains("version 1", form.SourceText);
                Assert.Contains("Example Panel", form.SourceText);
                Assert.Contains("not verified", form.SourceText);
            }
        });

        [WindowFact]
        public void ADamagedFileLeavesTheOpenOne() => WindowThread.Run(async () =>
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            var damaged = Path.Combine(Folder, "damaged.dpar");
            File.WriteAllText(damaged, "nothing");
            var dialogs = new TestDialogs();
            using (var form = AppFixtures.CreateMain(Folder, dialogs))
            {
                form.Show();
                await form.OpenFile(damaged);
                Assert.Null(dialogs.Problems.Single().KeptFile);
                await form.OpenFile(ArchivePath);
                dialogs.Problems.Clear();
                foreach (var path in new[] { damaged, Path.Combine(Folder, "missing.dpar"), "a|b" })
                    await form.OpenFile(path);
                Assert.Equal(3, dialogs.Problems.Count);
                Assert.All(dialogs.Problems, p => Assert.Equal("device.dpar", p.KeptFile));
                Assert.StartsWith("device.dpar", form.Text);
                foreach (var (result, kept) in dialogs.Problems)
                {
                    using (var dialog = new ProblemsDialog(result, kept))
                    {
                        Assert.Contains("cannot be opened", dialog.Heading);
                        Assert.Contains("“device.dpar” stays open", dialog.Heading);
                        Assert.NotEmpty(dialog.Content);
                    }
                }
            }
        });

        [WindowFact]
        public void TheDetailsTellADiagnosticValue() => WindowThread.Run(async () =>
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            using (var form = AppFixtures.CreateMain(Folder))
            {
                form.Show();
                await form.OpenFile(ArchivePath);
                // Measured, only readable, and a setting.
                foreach (var (name, isDiagnostic) in new[] { ("T", true), ("IO", true), ("LIM", false) })
                {
                    form.Grid.CurrentCell = form.Grid[0, form.Workspace.Rows.Rows.ToList().FindIndex(r => r.ToString() == name)];
                    Assert.Equal(isDiagnostic, form.DetailsText.Contains("Diagnostic value, as it was when the device was read."));
                }

                Assert.Equal(21.5m.ToString(), Find(form, "T", 2));
            }
        });

        [WindowFact]
        public void ShowsDetailsAndFindsRows() => WindowThread.Run(async () =>
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            using (var form = AppFixtures.CreateMain(Folder))
            {
                form.Show();
                await form.OpenFile(ArchivePath);
                form.VersionList.SelectedIndex = 2;
                form.SearchBox.Text = "maximum";
                Assert.Equal(2, form.Grid.RowCount);
                form.Grid.CurrentCell = form.Grid[0, 1];
                Assert.Contains("Highest speed of the shaft", form.DetailsText);
                Assert.Contains("Raw value: 24690", form.DetailsText);
                form.SelectLanguage("uk");
                // The name is searched in the language of the window.
                Assert.Equal(0, form.Grid.RowCount);
                Assert.Equal("", form.DetailsText);
                form.SearchBox.Text = "швидкість";
                form.Grid.CurrentCell = form.Grid[0, 1];
                Assert.Contains("Найвища швидкість вала", form.DetailsText);
                form.SearchBox.Text = "CODE";
                form.Grid.CurrentCell = form.Grid[0, 1];
                Assert.Contains("•••", form.DetailsText);
                Assert.DoesNotContain(WorkspaceFixtures.SecretValue.ToString(), form.DetailsText);
                form.Close();
            }

            Assert.Equal("uk", ProgramSettings.Load(SettingsPath).Language);
        });

        [WindowFact]
        public void RemembersTheLayoutOfTheWindow() => WindowThread.Run(() =>
        {
            var area = Screen.PrimaryScreen.WorkingArea;
            using (var form = AppFixtures.CreateMain(Folder))
            {
                form.Show();
                form.Bounds = new System.Drawing.Rectangle(area.Left + 5, area.Top + 6, form.MinimumSize.Width + 7, form.MinimumSize.Height + 8);
                form.Grid.ColumnWidths = new[] { 211, 222, 233, 144 };
                form.Close();
            }

            AppText.SetLanguage("en");
            using (var form = new MainForm(ProgramSettings.Load(SettingsPath), new TestDialogs()))
            {
                Assert.Equal(new System.Drawing.Point(area.Left + 5, area.Top + 6), form.Location);
                Assert.Equal(new System.Drawing.Size(form.MinimumSize.Width + 7, form.MinimumSize.Height + 8), form.Size);
                Assert.Equal(new[] { 211, 222, 233, 144 }, form.Grid.ColumnWidths);
            }

            // The monitor is gone.
            var settings = ProgramSettings.Load(SettingsPath);
            settings.Window = new WindowPlacement(-31000, -31000, 800, 600, false);
            using (var form = new MainForm(settings, new TestDialogs()))
                Assert.Equal(FormStartPosition.WindowsDefaultLocation, form.StartPosition);
        });

        /// <summary>SC-001 and SC-009: the longest pause between two messages of the window while a large file is opened.</summary>
        [WindowFact]
        public void TheWindowReactsWhileALargeFileIsOpened()
        {
            WorkspaceFixtures.WriteLargeFile(ArchivePath);
            // The best of three, because other programs can only make it slower.
            var results = Enumerable.Range(0, 3).Select(_ =>
            {
                long pause = 0, total = 0;
                WindowThread.Run(async () =>
                {
                    using (var form = AppFixtures.CreateMain(Folder))
                    {
                        form.Show();
                        Application.DoEvents();
                        var watch = Stopwatch.StartNew();
                        var opening = form.OpenFile(ArchivePath);
                        // Otherwise a file opened without any message in between would give no pause at all.
                        var last = pause = watch.ElapsedMilliseconds;
                        while (!opening.IsCompleted || form.Workspace.IsBusy)
                        {
                            await Task.Delay(1);
                            pause = Math.Max(pause, watch.ElapsedMilliseconds - last);
                            last = watch.ElapsedMilliseconds;
                        }

                        pause = Math.Max(pause, watch.ElapsedMilliseconds - last);
                        form.Update();
                        total = watch.ElapsedMilliseconds;
                        Assert.Equal(2020, form.Grid.RowCount);
                    }
                });
                return (Pause: pause, Total: total);
            }).ToList();
            Assert.True(results.Min(r => r.Pause) < 200, "pause " + string.Join(" ", results));
            Assert.True(results.Min(r => r.Total) < 3000, "total " + string.Join(" ", results));
        }
    }
}
