using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Archives;
using Configurator.Core.Interfaces;
using Configurator.Core.Communication;
using Configurator.Core.Resources;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;
using OpenResult = Configurator.Core.Workspaces.OpenResult;

namespace Configurator.App.Tests
{
    /// <summary>No text is cut off in any language, at normal and at double size, also in the smallest window (SC-010).</summary>
    [Collection(nameof(WindowTests))]
    public class LayoutTests : TemporaryFolder
    {
        /// <summary>Every window of the program, some with several contents; a new one is added here.</summary>
        internal static readonly Dictionary<string, Func<string, Form>> Windows = new Dictionary<string, Func<string, Form>>
        {
            ["Main"] = folder => new MainForm(ProgramSettings.Load(Path.Combine(folder, ProgramSettings.FileName)), new TestDialogs()),
            ["Problems"] = folder => new ProblemsDialog(OpenDamaged(folder), "a-long-name-of-a-file-that-is-still-open.dpar"),
            ["Error"] = folder => new ErrorDialog(ErrorDialog.Describe(new InvalidOperationException("Example"))),
            ["About"] = folder => new AboutDialog(),
            ["Connection"] = CreateConnection,
            ["Connection (router)"] = folder => CreateRouted(folder, false),
            ["Connection (wait)"] = folder => CreateRouted(folder, false, RouteDirection.Waits),
            ["Connection (waiting again)"] = CreateWaiting,
            ["Connection (router has called)"] = folder => CreateRouted(folder, true, RouteDirection.Waits),
            ["Connection (router, connected)"] = folder => CreateRouted(folder, true),
            ["ChooseDescription"] = folder => new ChooseDescriptionDialog(new[] { OnlineFixtures.Describe(OnlineFixtures.DriveYaml), DescriptionCatalog.Read(folder) }, owner => null),
            ["DeviceFound"] = folder => new DeviceFoundDialog(DriveFixtures.Drive, OnlineTests.CompareWithOther()),
            ["OtherDescription"] = folder => new OtherDescriptionDialog("a-long-name-of-a-file-with-another-description.dpar"),
            ["Save"] = folder => new SaveDialog(SaveDialogTests.CreateOffer(folder, isMeasuredMissing: true), null),
            ["UpdateLast"] = folder => new UpdateLastDialog(SaveDialogTests.CreateOffer(folder), false),
            ["IncompleteReading"] = folder => new IncompleteReadingDialog(SaveDialogTests.CreateOffer(folder), ReadEnd.DeviceLost),
            ["IncompleteReading (measured)"] = folder => new IncompleteReadingDialog(SaveDialogTests.CreateMeasuredOffer(), ReadEnd.DeviceLost),
            ["Compare"] = folder => new CompareDialog(CompareTests.CreateOffer(folder), owner => null),
            ["WritePlan"] = folder => new WritePlanDialog(WriteDialogTests.CreatePlan(folder)),
            ["WriteReport"] = folder => new WriteReportDialog(WriteDialogTests.CreateReport(folder)),
            ["Unsaved"] = folder => new UnsavedDialog(PendingLoss.LoadedValues | PendingLoss.OfflineEdits),
            ["ChangeValue"] = folder => new ChangeValueDialog(EditingTests.CreatePlan()),
            ["GoingOffline"] = folder => new GoingOfflineDialog(EditingTests.CreateChanged(), GoingOfflineReason.LeavingLost),
            ["FramesWindow"] = folder => new FramesWindow(() => null, () => null)
        };

        public static IEnumerable<object[]> Cases =>
            from window in Windows.Keys from language in TextTables.Languages from scale in new[] { 1, 2 } select new object[] { window, language, scale };

        /// <summary>With devices of all kinds in the list.</summary>
        internal static ConnectionDialog CreateConnection(string folder)
        {
            var workspace = OnlineFixtures.Create(OnlineFixtures.CreateKinds());
            var proposal = workspace.GetProposal(OnlineFixtures.Remember(ProgramSettings.Load(Path.Combine(folder, "x.ini"))), OnlineFixtures.Describe(OnlineFixtures.DriveYaml));
            workspace.Search(new SearchRequest(proposal, proposal.Interface, workspace.GetAdapters()));
            OnlineFixtures.Run(workspace);
            Assert.Equal(4, workspace.FoundDevices.Select(d => d.Kind).Distinct().Count());
            return new ConnectionDialog(workspace, proposal);
        }

        /// <summary>With a router that has a long name.</summary>
        private static ConnectionDialog CreateRouted(string folder, bool isConnected, RouteDirection direction = RouteDirection.Calls)
        {
            var lines = new SimulatedLines();
            lines.Add("COM12");
            var routed = new RoutedWorkspace(lines, new SimulatedLines(), direction);
            var settings = OnlineFixtures.Remember(ProgramSettings.Load(Path.Combine(folder, "x.ini")));
            settings.Route = routed.Route;
            settings.Key = routed.Key;
            if (isConnected)
            {
                var opening = routed.Workspace.OpenRoute(routed.Route, routed.Key);
                for (var i = 0; i < 2000 && !opening.IsCompleted; i++)
                {
                    Application.DoEvents();
                    Thread.Sleep(5);
                }

                Assert.True(opening.Result.Succeeded);
            }

            var dialog = new ConnectionDialog(routed.Workspace, routed.Workspace.GetProposal(settings, OnlineFixtures.Describe(OnlineFixtures.DriveYaml)));
            dialog.Disposed += (sender, e) => routed.Dispose();
            return dialog;
        }

        /// <summary>After a loss: it waits as soon as it is shown.</summary>
        private static ConnectionDialog CreateWaiting(string folder)
        {
            var lines = new SimulatedLines();
            lines.Add("COM12");
            var routed = new RoutedWorkspace(lines, new SimulatedLines(), RouteDirection.Waits);
            routed.StopRouter();
            var settings = OnlineFixtures.Remember(ProgramSettings.Load(Path.Combine(folder, "x.ini")));
            settings.Key = routed.Key;
            var description = OnlineFixtures.Describe(OnlineFixtures.DriveYaml);
            var lost = OnlineFixtures.Direct(description, adapter: new AdapterInfo("COM12", null, null, null, "USB Serial Port", routed.Route));
            var dialog = new ConnectionDialog(routed.Workspace, routed.Workspace.GetProposal(settings, description), null, lost);
            dialog.Disposed += (sender, e) => routed.Dispose();
            return dialog;
        }

        private static OpenResult OpenDamaged(string folder)
        {
            var path = Path.Combine(folder, "damaged file with a long name.dpar");
            File.WriteAllText(path, "nothing");
            return Task.Run(() => new Workspace().Open(path)).GetAwaiter().GetResult();
        }

        private static void With(string language, int scale, Action action)
        {
            try
            {
                UiFont.Scale = scale;
                AppText.SetLanguage(language);
                action();
            }
            finally
            {
                UiFont.Scale = 1;
                AppText.SetLanguage("en");
            }
        }

        [Fact]
        public void EveryWindowIsTested() => Assert.Equal(
            typeof(MainForm).Assembly.GetTypes().Where(t => typeof(Form).IsAssignableFrom(t) && !t.IsAbstract).Select(t => t.Name).OrderBy(n => n),
            Windows.Keys.Select(k => k.Split(' ')[0]).Distinct().Select(k => k == "Main" ? "MainForm" : k == "FramesWindow" ? k : k + "Dialog").OrderBy(n => n));

        [WindowTheory]
        [MemberData(nameof(Cases))]
        public void NoTextIsCutOff(string window, string language, int scale) => WindowThread.Run(() => With(language, scale, () =>
        {
            using (var form = AppFixtures.Place(Windows[window](Folder)))
            {
                form.Show();
                Assert.NotEmpty(form.Text);
                Check(form);
                form.Size = form.MinimumSize;
                Check(form);
            }
        }));

        /// <summary>The longest texts of the dialog for connecting, which need a choice or an end; its size stays.</summary>
        [WindowTheory]
        [InlineData("en", 1)]
        [InlineData("uk", 2)]
        [InlineData("de", 2)]
        [InlineData("fr", 1)]
        [InlineData("es", 2)]
        [InlineData("ja", 1)]
        public void NoTextIsCutOffWithAChosenDevice(string language, int scale) => WindowThread.Run(() => With(language, scale, () =>
        {
            using (var form = AppFixtures.Place(CreateConnection(Folder)))
            {
                form.Show();
                Check(form);
                var size = form.Size;
                foreach (ListViewItem item in form.List.Items)
                {
                    item.Selected = true;
                    Check(form);
                    Assert.Equal(size, form.Size);
                }

                form.Scan.PerformClick();
                Check(form);
                Assert.Equal(size, form.Size);
                form.BaudRate.Text = "x";
                Check(form);
            }
        }));

        [WindowTheory]
        [InlineData("de", 1)]
        [InlineData("fr", 2)]
        [InlineData("ja", 2)]
        public void NoTextIsCutOffWithAFile(string language, int scale) => WindowThread.Run(async () =>
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            using (var form = AppFixtures.CreateMain(Folder))
            {
                form.Show();
                try
                {
                    // The language is changed in the open window.
                    UiFont.Scale = scale;
                    AppText.SetLanguage(language);
                    form.Size = form.MinimumSize;
                    var opening = form.OpenFile(ArchivePath);
                    Assert.True(form.Workspace.IsBusy);
                    Check(form);
                    await opening;
                    Check(form);

                    // The list has the modes only during a comparison, and its text must not be cut off either.
                    var offer = form.Workspace.GetComparisonOffer();
                    form.Workspace.Compare(offer.First, offer.Second);
                    foreach (var mode in new[] { ComparisonMode.Settings, ComparisonMode.Everything })
                    {
                        form.Workspace.SetComparisonMode(mode);
                        Check(form);
                        Assert.All(form.DisplayList.Items.Cast<string>(), t => Assert.True(
                            TextRenderer.MeasureText(t, form.DisplayList.Font).Width + SystemInformation.VerticalScrollBarWidth <= form.DisplayList.Width, t));
                    }
                }
                finally
                {
                    UiFont.Scale = 1;
                    AppText.SetLanguage("en");
                }
            }
        });

        [WindowTheory]
        [InlineData("uk", 1)]
        [InlineData("es", 2)]
        [InlineData("ja", 1)]
        public void NoTextIsCutOffWithADevice(string language, int scale) => WindowThread.Run(async () =>
        {
            var device = DriveFixtures.Create();
            OnlineFixtures.WriteDriveFile(ArchivePath, device);
            var dialogs = new TestDialogs { OnConnect = proposal => OnlineFixtures.Direct(proposal.Description) };
            var adapters = new[] { DriveFixtures.Adapter };
            using (var form = AppFixtures.CreateMain(Folder, dialogs, workspace: OnlineFixtures.Create(device, true, () => adapters)))
            {
                form.Show();
                try
                {
                    UiFont.Scale = scale;
                    AppText.SetLanguage(language);
                    form.Size = form.MinimumSize;
                    await form.OpenFile(ArchivePath);
                    var connecting = form.Connect();
                    Assert.True(form.Workspace.IsBusy);
                    Check(form);
                    await connecting;
                    form.Workspace.Show(WorkspaceDisplay.FileAndDevice);
                    Check(form);
                    var offer = form.Workspace.GetComparisonOffer();
                    form.Workspace.Compare(offer.First, offer.Second);
                    Check(form);
                    form.Workspace.CheckAdapter(new AdapterInfo[0]);
                    for (var i = 0; i < 500 && form.Workspace.Connection != ConnectionState.Lost; i++)
                        await Task.Delay(10);
                    Assert.Equal(ConnectionState.Lost, form.Workspace.Connection);
                    Check(form);
                }
                finally
                {
                    UiFont.Scale = 1;
                    AppText.SetLanguage("en");
                }
            }
        });

        [WindowTheory]
        [InlineData("en")]
        [InlineData("uk")]
        [InlineData("de")]
        [InlineData("fr")]
        [InlineData("es")]
        [InlineData("ja")]
        public void EveryAccessKeyIsUsedOnce(string language) => WindowThread.Run(() => With(language, 1, () =>
        {
            using (var form = Windows["Main"](Folder))
            {
                var menu = Descendants(form).OfType<MenuStrip>().Single();
                AssertUnique(menu.Items.Cast<ToolStripItem>().Select(i => i.Text)
                    .Concat(Descendants(form).Where(c => c is Button || c is Label && ((Label)c).UseMnemonic).Select(c => c.Text)));
                foreach (ToolStripMenuItem item in menu.Items)
                    AssertUnique(item.DropDownItems.Cast<ToolStripItem>().Select(i => i.Text));
            }
        }));

        private static void AssertUnique(IEnumerable<string> texts)
        {
            var keys = texts.Select(t => Regex.Match(t, "&(.)").Groups[1].Value.ToUpperInvariant()).Where(k => k.Length > 0).ToList();
            Assert.True(keys.Distinct().Count() == keys.Count, string.Join(" ", keys));
        }

        internal static IEnumerable<Control> Descendants(Control control) =>
            control.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(Descendants(c)));

        private static void Check(Form form)
        {
            form.PerformLayout();
            Application.DoEvents();
            foreach (var control in Descendants(form).Where(c => c.Visible && (c.Text.Length > 0 || c is ToolStrip || c is ParameterGrid)))
            {
                var what = $"{control.GetType().Name} “{control.Text}” {control.Bounds} in {control.Parent.ClientRectangle}";
                switch (control)
                {
                    case Label label:
                        // The size with line breaks at the width that the label has.
                        var needed = label.GetPreferredSize(new Size(label.Width, 0));
                        Assert.True(needed.Width <= label.Width && needed.Height <= label.Height, what + " needs " + needed);
                        break;
                    case Button button:
                        Assert.True(button.PreferredSize.Width <= button.Width && button.PreferredSize.Height <= button.Height, what);
                        break;
                    case ButtonBase box:
                        // Boxes with a text, which may have several lines.
                        var size = box.GetPreferredSize(new Size(box.Width, 0));
                        Assert.True(size.Width <= box.Width && size.Height <= box.Height, what + " needs " + size);
                        // What Windows Forms says about them is not enough: it cuts a text that is too long.
                        var width = box.Width - SystemInformation.MenuCheckSize.Width;
                        var text = TextRenderer.MeasureText(box.Text, box.Font, new Size(width, int.MaxValue),
                            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | (box.UseMnemonic ? 0 : TextFormatFlags.NoPrefix));
                        Assert.True(text.Width <= width && text.Height <= box.Height, what + " needs " + text);
                        break;
                    case ToolStrip strip:
                        Assert.All(strip.Items.Cast<ToolStripItem>(), i => Assert.True(strip.ClientRectangle.Contains(i.Bounds) && !i.IsOnOverflow, i.Text));
                        break;
                    case ParameterGrid grid:
                        Assert.All(grid.Columns.Cast<DataGridViewColumn>(), c =>
                            Assert.True(TextRenderer.MeasureText(c.HeaderText, grid.Font).Width < c.Width, c.HeaderText));
                        Assert.True(TextRenderer.MeasureText("Äg", grid.Font).Height <= grid.RowTemplate.Height);
                        break;
                }

                Assert.DoesNotContain(control.Parent.Controls.Cast<Control>(), c => c != control && c.Visible && c.Dock == DockStyle.None &&
                    control.Dock == DockStyle.None && c.Bounds.IntersectsWith(control.Bounds));

                for (var c = control; c != form; c = c.Parent)
                    Assert.True(c.Parent.ClientRectangle.Contains(c.Bounds), what + " is outside of " + c.Parent.GetType().Name);
            }
        }
    }
}
