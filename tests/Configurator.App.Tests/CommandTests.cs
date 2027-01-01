using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.App.Tests
{
    /// <summary>The table "Commands" of contracts/screens.md: keys, availability and what is missing (FR-010, FR-031, FR-041).</summary>
    [Collection(nameof(WindowTests))]
    public class CommandTests : TemporaryFolder
    {
        /// <summary>Always available, so that it is always possible to leave the program.</summary>
        private static readonly string[] Always = { "Exit", "Language", "About", "AgentAccess" };

        private static readonly Dictionary<string, string> KeyTexts = new Dictionary<string, string>
        {
            ["Open"] = "Ctrl+O", ["Save"] = "Ctrl+S", ["SaveAs"] = "Ctrl+Shift+S", ["Undo"] = "Ctrl+Z", ["UndoAll"] = null,
            ["Connect"] = "F9", ["Disconnect"] = "F9", ["ReadAgain"] = "F5", ["Load"] = "Ctrl+D", ["LoadInto"] = "Ctrl+U",
            ["FileAndDevice"] = "Ctrl+B", ["Compare"] = "Ctrl+K", ["OnlyDifferences"] = null, ["CompareEverything"] = null, ["NextDifference"] = "F8", ["PreviousDifference"] = "Shift+F8",
            ["Search"] = "Ctrl+F", ["OpenAll"] = "Ctrl++", ["CloseAll"] = "Ctrl+-", ["ShowHidden"] = null, ["EditValue"] = "F2", ["Frames"] = "F12",
            ["Exit"] = null, ["Language"] = null, ["About"] = null, ["AgentAccess"] = null, ["ShowProposal"] = null, ["StopAgents"] = null, ["AgentLog"] = null
        };

        private readonly SimulatedDevice _device = DriveFixtures.Create();
        private readonly TestDialogs _dialogs = new TestDialogs { OnConnect = proposal => OnlineFixtures.Direct(proposal.Description) };
        private IReadOnlyList<AdapterInfo> _adapters = new[] { DriveFixtures.Adapter };

        private MainForm Create()
        {
            OnlineFixtures.WriteDriveFile(ArchivePath, _device);
            var form = AppFixtures.CreateMain(Folder, _dialogs, workspace: OnlineFixtures.Create(_device, true, () => _adapters));
            form.Show();
            return form;
        }

        private static async Task Wait(Func<bool> condition)
        {
            for (var i = 0; i < 1000 && !condition(); i++)
                await Task.Delay(10);
            Assert.True(condition());
        }

        /// <summary>They depend on the access of agents and are tested with it.</summary>
        private static bool IsForAgents(ToolStripMenuItem item) => item.Name == "Menu_ShowProposal" || item.Name == "Menu_StopAgents" || item.Name == "Menu_AgentLog";

        private static IEnumerable<ToolStripMenuItem> Items(MainForm form) =>
            form.MainMenuStrip.Items.Cast<ToolStripMenuItem>().SelectMany(m => m.DropDownItems.OfType<ToolStripMenuItem>());

        /// <summary>Exactly these commands are disabled, and each names this step.</summary>
        private static void AssertMissing(MainForm form, params (object Step, string Names)[] missing)
        {
            var expected = missing.SelectMany(m => m.Names.Split(' ').Select(n => n + ": " + AppText.Get((Enum)m.Step)));
            Assert.Equal(expected.OrderBy(t => t, StringComparer.Ordinal),
                Items(form).Where(i => !i.Enabled && !IsForAgents(i)).Select(i => i.Name.Substring("Menu_".Length) + ": " + i.ToolTipText).OrderBy(t => t, StringComparer.Ordinal));
            Assert.All(Items(form).Where(i => i.Enabled), i => Assert.True(string.IsNullOrEmpty(i.ToolTipText), i.Name));

            // The buttons do the same as the menu.
            foreach (var (button, name) in new[] { ("Bar_Open", "Open"), ("Bar_Save", "Save"), ("Bar_Load", "Load"), ("Bar_LoadInto", "LoadInto") })
            {
                var item = Items(form).Single(i => i.Name == "Menu_" + name);
                var control = LayoutCheck.Descendants(form).OfType<Button>().Single(b => b.Text == AppText.Get(button));
                Assert.True(item.Enabled == control.Enabled, name);
                Assert.Equal(item.ToolTipText ?? "", form.GetBarToolTip(new Point(control.Left + control.Width / 2, control.Top + control.Height / 2)));
            }
        }

        private static void Choose(MainForm form, string name) => form.Grid.Choose(OnlineFixtures.Find(form.Workspace, name));

        /// <summary>As the message loop does it, but independent of the real keyboard.</summary>
        private static void Press(MainForm form, Keys keys)
        {
            var from = form.Grid.EditingControl ?? form.Grid;
            var message = Message.Create(from.Handle, 0x100, (IntPtr)(int)(keys & Keys.KeyCode), IntPtr.Zero);
            typeof(Control).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(from, new object[] { message, keys });
            Application.DoEvents();
        }

        [WindowFact]
        public void EveryCommandIsInTheMenuWithItsKey() => WindowThread.Run(() =>
        {
            using (var form = Create())
            {
                Assert.Equal(KeyTexts.Select(k => k.Key + " " + k.Value).OrderBy(t => t, StringComparer.Ordinal),
                    Items(form).Select(i => i.Name.Substring("Menu_".Length) + " " + i.ShortcutKeyDisplayString).OrderBy(t => t, StringComparer.Ordinal));
                try
                {
                    foreach (var language in AppText.Languages)
                    {
                        AppText.SetLanguage(language.Key);
                        Assert.All(Items(form).Concat(form.MainMenuStrip.Items.Cast<ToolStripMenuItem>()), i => Assert.Contains("&", i.Text));
                        Assert.All(Items(form).Where(i => !i.Enabled), i => Assert.NotEmpty(i.ToolTipText));
                    }
                }
                finally
                {
                    AppText.SetLanguage("en");
                }
            }
        });

        [WindowFact]
        public void ADisabledCommandNamesTheMissingStep() => WindowThread.Run(async () =>
        {
            const string differences = "OnlyDifferences CompareEverything NextDifference PreviousDifference";
            const string undo = "Undo UndoAll";
            using (var form = Create())
            {
                Assert.Equal(Always.OrderBy(n => n), Items(form).Where(i => i.Tag == null && i.Name != "Menu_EditValue" && !IsForAgents(i)).Select(i => i.Name.Substring("Menu_".Length)).OrderBy(n => n));
                AssertMissing(form, (MissingStep.NothingToSave, "Save"), (MissingStep.NothingToUndo, undo), (MissingStep.Connect, "Disconnect ReadAgain Load Frames"),
                    (MissingStep.OpenFile, "SaveAs LoadInto OpenAll CloseAll ShowHidden Search FileAndDevice Compare"), (EditObstacle.OpenFile, "EditValue"), (MissingStep.Compare, differences));

                await form.OpenFile(ArchivePath);
                Choose(form, "F1.01");
                AssertMissing(form, (MissingStep.NothingToSave, "Save"), (MissingStep.NothingToUndo, undo),
                    (MissingStep.Connect, "Disconnect ReadAgain Load LoadInto Frames FileAndDevice"), (MissingStep.Compare, differences));

                Assert.True(form.Grid.StartEdit("7"));
                Assert.True(form.Grid.FinishEntry());
                AssertMissing(form, (MissingStep.Connect, "Disconnect ReadAgain Load LoadInto Frames FileAndDevice"), (MissingStep.Compare, differences));

                var connecting = form.Connect();
                Assert.True(form.Workspace.IsBusy);
                AssertMissing(form, (MissingStep.WaitForOperation, "Open Save SaveAs Connect ReadAgain Load LoadInto Compare " + undo),
                    (EditObstacle.WaitForOperation, "EditValue"), (MissingStep.Connect, "Frames FileAndDevice"), (MissingStep.Compare, differences));
                await connecting;

                // Changes in the file have to be saved before the version is loaded into the device.
                Choose(form, "F1.01");
                AssertMissing(form, (MissingStep.Disconnect, "Connect"), (MissingStep.SaveEdits, "LoadInto"), (MissingStep.Compare, differences));
                form.Workspace.UndoAll();
                AssertMissing(form, (MissingStep.Disconnect, "Connect"), (MissingStep.NothingToSave, "Save"), (MissingStep.NothingToUndo, undo), (MissingStep.Compare, differences));

                form.Workspace.Show(WorkspaceDisplay.FileAndDevice);
                Choose(form, "F1.01");
                AssertMissing(form, (MissingStep.Disconnect, "Connect"), (MissingStep.NothingToSave, "Save"), (MissingStep.NothingToUndo, undo), (MissingStep.Compare, "OnlyDifferences CompareEverything"));

                var offer = form.Workspace.GetComparisonOffer();
                form.Workspace.Compare(offer.First, offer.Second);
                await Wait(() => form.Workspace.ComparisonProgress == null);
                Choose(form, "F1.01");
                AssertMissing(form, (MissingStep.Disconnect, "Connect"), (MissingStep.NothingToSave, "Save"), (MissingStep.NothingToUndo, undo), (EditObstacle.Comparison, "EditValue"));

                form.Workspace.Show(WorkspaceDisplay.Values);
                form.Workspace.CheckAdapter(_adapters = new AdapterInfo[0]);
                await Wait(() => form.Workspace.Connection == ConnectionState.Lost);
                Choose(form, "F1.01");
                AssertMissing(form, (MissingStep.NothingToSave, "Save"), (MissingStep.NothingToUndo, undo), (MissingStep.Connect, "ReadAgain Load LoadInto"),
                    (EditObstacle.Lost, "EditValue"), (MissingStep.Compare, differences));
            }
        });

        [WindowFact]
        public void EveryKeyStartsItsCommand() => WindowThread.Run(async () =>
        {
            var asked = new List<string>();
            _dialogs.FileToOpen = ArchivePath;
            _dialogs.OnSave = (offer, start) => Ask<SaveChoice>("save");
            _dialogs.OnWrite = plan => Ask<Core.Communication.Confirmation>("write");
            _dialogs.OnCompare = (offer, open) =>
            {
                asked.Add("compare");
                return (offer.First, offer.Second);
            };
            using (var form = Create())
            {
                var workspace = form.Workspace;
                Press(form, Keys.Control | Keys.O);
                await Wait(() => workspace.File != null && !workspace.IsBusy);

                foreach (var (open, close) in new[] { (Keys.Add, Keys.Subtract), (Keys.Oemplus, Keys.OemMinus) })
                {
                    Press(form, Keys.Control | open);
                    var count = form.Grid.RowCount;
                    Press(form, Keys.Control | close);
                    Assert.True(form.Grid.RowCount < count);
                }

                Press(form, Keys.Control | Keys.Add);
                Press(form, Keys.Control | Keys.F);
                Assert.True(form.SearchBox.ContainsFocus || form.ActiveControl == form.SearchBox);

                Choose(form, "F1.01");
                Press(form, Keys.F2);
                form.Grid.EditingControl.Text = "7";
                // Any command finishes the entry.
                Press(form, Keys.Control | Keys.Add);
                Assert.Equal((false, 1), (form.Grid.IsCurrentCellInEditMode, workspace.EditCount));
                Press(form, Keys.Control | Keys.S);
                Press(form, Keys.Control | Keys.Shift | Keys.S);
                Assert.Equal(new[] { "save", "save" }, asked);
                Press(form, Keys.Control | Keys.Z);
                Assert.Equal(0, workspace.EditCount);
                asked.Clear();

                Press(form, Keys.F9);
                await Wait(() => workspace.Connection == ConnectionState.Online && !form.IsAsking && !IsReading(form));
                var requests = _device.Requests.Count;
                Press(form, Keys.F5);
                await Wait(() => _device.Requests.Count > requests && !IsReading(form));

                Press(form, Keys.Control | Keys.B);
                Assert.Equal(WorkspaceDisplay.FileAndDevice, workspace.Display);
                Press(form, Keys.Control | Keys.K);
                Assert.Equal((WorkspaceDisplay.Comparison, "compare"), (workspace.Display, Assert.Single(asked)));
                await Wait(() => workspace.ComparisonProgress == null);
                _dialogs.Messages.Clear();
                Press(form, Keys.F8);
                Press(form, Keys.Shift | Keys.F8);
                Assert.Equal(new[] { AppText.Get("Compare_NoDifference"), AppText.Get("Compare_NoDifference") }, _dialogs.Messages);
                asked.Clear();

                Press(form, Keys.Control | Keys.U);
                await Wait(() => asked.Count > 0 && !form.IsAsking);
                Press(form, Keys.Control | Keys.D);
                await Wait(() => asked.Count > 1 && !form.IsAsking);
                Assert.Equal(new[] { "write", "save" }, asked);

                Press(form, Keys.F12);
                Assert.Single(Application.OpenForms.OfType<FramesWindow>());

                _dialogs.Unsaved = DialogResult.No;
                Press(form, Keys.F9);
                await Wait(() => workspace.Connection == ConnectionState.Offline && !workspace.IsBusy);
            }

            T Ask<T>(string name) where T : class
            {
                asked.Add(name);
                return null;
            }
        });

        [WindowFact]
        public void EscapeEndsTheOperation() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                await form.OpenFile(ArchivePath);
                var connecting = form.Connect();
                Assert.True(form.CancelOperation.Visible && form.CancelOperation.Enabled);
                Press(form, Keys.Escape);
                await connecting;
                Assert.Equal((ConnectionState.Offline, 0), (form.Workspace.Connection, _dialogs.Messages.Count));
            }
        });

        public static IEnumerable<object[]> WindowNames => LayoutTests.Windows.Keys.Select(k => new object[] { k });

        /// <summary>Everything that can be clicked can be reached with the tabulator key; the menu with its access keys.</summary>
        [WindowTheory]
        [MemberData(nameof(WindowNames))]
        public void EveryControlIsReachedByTheKeyboard(string window) => WindowThread.Run(() =>
        {
            AppText.SetLanguage("en");
            using (var form = AppFixtures.Place(LayoutTests.Windows[window](Folder)))
            {
                form.Show();
                var controls = LayoutCheck.Descendants(form).Where(c => c.Visible && c.Enabled && c.CanSelect &&
                    (c is ButtonBase || c is TextBoxBase || c is ListControl || c is ListView || c is DataGridView)).ToList();
                var reached = Walk(form);

                // Within a group of round buttons the arrow keys are used.
                Assert.All(controls, c => Assert.True(reached.Contains(c) || c is RadioButton && c.Parent.Controls.OfType<RadioButton>().Any(reached.Contains), c.GetType().Name + " " + c.Text));
            }
        });

        /// <summary>The table and the details, which are only there with a file.</summary>
        [WindowFact]
        public void TheTableIsReachedByTheKeyboard() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                await form.OpenFile(ArchivePath);
                var reached = Walk(form);
                Assert.Contains(form.Grid, reached);
                Assert.Contains(form.VersionList, reached);
                Assert.Contains(form.SearchBox, reached);
                Assert.Contains(reached, c => c is TextBox box && box.ReadOnly && box.Text == form.DetailsText);
            }
        });

        /// <summary>Presses the tabulator key again and again.</summary>
        private static HashSet<Control> Walk(Form form)
        {
            var reached = new HashSet<Control>();
            for (var i = 0; i < 60; i++)
            {
                Control active = form;
                while (active is ContainerControl container && container.ActiveControl != null)
                    active = container.ActiveControl;
                reached.Add(active);
                typeof(Control).GetMethod("ProcessDialogKey", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(active, new object[] { Keys.Tab });
            }

            return reached;
        }

        private static bool IsReading(MainForm form) => form.Grid.DisplayedRows.Where(r => r.Item != null)
            .Select(r => form.Workspace.Values.Get(r).State).Any(s => s == RowState.Waiting || s == RowState.NotRead);
    }
}
