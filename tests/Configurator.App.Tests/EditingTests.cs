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
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.App.Tests
{
    /// <summary>Changing values in the table: offline in memory, online in the device (story 6).</summary>
    [Collection(nameof(WindowTests))]
    public class EditingTests : TemporaryFolder
    {
        private const int ValueColumn = 2;

        private readonly SimulatedDevice _device = DriveFixtures.Create();
        private readonly TestDialogs _dialogs = new TestDialogs
        {
            OnConnect = proposal => OnlineFixtures.Direct(proposal.Description),
            OnChange = plan => ChangeFixtures.Confirm(plan)
        };

        private IReadOnlyList<AdapterInfo> _adapters = new[] { DriveFixtures.Adapter };

        internal static ChangePlan CreatePlan(string key = "F0.05", long value = 0, bool isKnown = false)
        {
            var device = DriveFixtures.Create();
            if (!isKnown)
            {
                device.Registers.Remove(ChangeFixtures.Register("F0.00"));
                device.Registers.Remove(ChangeFixtures.Register("U0.00"));
            }

            using (var session = DriveFixtures.Open(device))
                return ChangeFixtures.Plan(session, (key, value));
        }

        internal static IReadOnlyList<ChangedValue> CreateChanged()
        {
            var workspace = OnlineFixtures.Create(DriveFixtures.Create());
            OnlineFixtures.Connect(workspace).GetAwaiter().GetResult();
            foreach (var (name, text) in new[] { ("F1.01", "11"), ("F0.21", "4711") })
            {
                var row = OnlineFixtures.Find(workspace, name);
                var planning = workspace.PlanChange(row, workspace.SetValue(row, text).ToWrite);
                OnlineFixtures.Run(workspace);
                var writing = workspace.Execute(ChangeFixtures.Confirm(planning.GetAwaiter().GetResult()));
                OnlineFixtures.Run(workspace);
                writing.GetAwaiter().GetResult();
            }

            return workspace.GetChangedInDevice();
        }

        private async Task<MainForm> OpenPanel(int version = 1)
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            var form = AppFixtures.CreateMain(Folder, _dialogs);
            form.Show();
            await form.OpenFile(ArchivePath);
            form.Workspace.SelectVersion(version);
            form.Workspace.Rows.OpenAll();
            return form;
        }

        private async Task<MainForm> OpenDrive(bool isConnected = true, bool hasFile = true)
        {
            var form = AppFixtures.CreateMain(Folder, _dialogs, workspace: OnlineFixtures.Create(_device, true, () => _adapters));
            form.Show();
            if (hasFile)
            {
                OnlineFixtures.WriteDriveFile(ArchivePath, _device);
                await form.OpenFile(ArchivePath);
            }
            else
                _dialogs.OnChoose = entries => OnlineFixtures.Describe(OnlineFixtures.DriveYaml);

            if (isConnected)
            {
                await form.Connect();
                Assert.Equal(ConnectionState.Online, form.Workspace.Connection);
            }

            return form;
        }

        private static async Task Wait(Func<bool> condition)
        {
            for (var i = 0; i < 1000 && !condition(); i++)
                await Task.Delay(10);
            Assert.True(condition());
        }

        private static Row Choose(MainForm form, string name)
        {
            var row = OnlineFixtures.Find(form.Workspace, name);
            form.Grid.Choose(row);
            Assert.Same(row, form.Grid.CurrentTreeRow);
            return row;
        }

        private static T Edit<T>(MainForm form, string name, string typed = null) where T : Control
        {
            Choose(form, name);
            Assert.True(form.Grid.StartEdit(typed), form.SourceText);
            Assert.True(form.Grid.IsCurrentCellInEditMode);
            return Assert.IsType<T>(form.Grid.EditingControl);
        }

        private static void Enter(MainForm form, string name, string text)
        {
            Edit<TextEditor>(form, name).Text = text;
            Assert.True(form.Grid.FinishEntry(), form.SourceText);
            Assert.False(form.Grid.IsCurrentCellInEditMode);
        }

        /// <summary>Until the value is written and read back, or the user has declined.</summary>
        private static async Task Change(MainForm form, string name, string text)
        {
            Enter(form, name, text);
            await Wait(() => !form.IsAsking);
        }

        private static string Show(MainForm form, string name, int column = ValueColumn) =>
            (string)form.Grid[column, Enumerable.Range(0, form.Grid.RowCount).Single(i => form.Grid.GetRow(i).ToString() == name)].FormattedValue;

        private static ToolStripMenuItem Menu(MainForm form, string name) =>
            form.MainMenuStrip.Items.Cast<ToolStripMenuItem>().SelectMany(m => m.DropDownItems.OfType<ToolStripMenuItem>()).Single(i => i.Name == name);

        [WindowFact]
        public void ARowWithOptionsHasAListAndAnotherOneATextBox() => WindowThread.Run(async () =>
        {
            using (var form = await OpenPanel())
            {
                // The first editor of all is the list, then the other kind, then the list again (research R-2).
                var list = Edit<OptionEditor>(form, "B1");
                Assert.Equal((ComboBoxStyle.DropDownList, "Expert"), (list.DropDownStyle, list.Text));
                Assert.Equal(new[] { "Simple", "Expert" }, list.Items.Cast<string>());
                Assert.True(form.Grid.FinishEntry());
                Assert.Equal(0, form.Workspace.EditCount);

                var box = Edit<TextEditor>(form, "LIM");
                Assert.Equal(("5", false), (box.Text, box.UseSystemPasswordChar));
                box.Text = "9";
                Assert.True(form.Grid.FinishEntry());
                Assert.Equal((1, "* 9"), (form.Workspace.EditCount, Show(form, "LIM")));

                // Special values and numbers.
                list = Edit<OptionEditor>(form, "B2");
                Assert.Equal((ComboBoxStyle.DropDown, 246.9m.ToString("F2")), (list.DropDownStyle, list.Text));
                list.Text = "20,5";
                Assert.True(form.Grid.FinishEntry());
                Assert.Equal("* " + 20.5m.ToString("F2"), Show(form, "B2"));
                list = Edit<OptionEditor>(form, "B2");
                list.SelectedIndex = 0;
                Assert.True(form.Grid.FinishEntry());
                Assert.Equal("* Off", Show(form, "B2"));

                // The rows that depend on it disappear only after the editor is closed.
                list = Edit<OptionEditor>(form, "B1");
                list.SelectedIndex = 0;
                Assert.True(form.Grid.FinishEntry());
                Assert.DoesNotContain(form.Workspace.Rows.Rows, r => r.ToString() == "B2");
                Assert.Equal((3, form.Workspace.Rows.Rows.Count), (form.Workspace.EditCount, form.Grid.RowCount));
                Assert.Contains("changes not saved: 3", form.SourceText);
                form.Workspace.UndoAll();
            }
        });

        [WindowFact]
        public void AnInvalidEntryKeepsTheEditorOpen() => WindowThread.Run(async () =>
        {
            using (var form = await OpenPanel())
            {
                var list = Edit<OptionEditor>(form, "B2");
                foreach (var (text, reason) in new[] { ("20.3", "20.00 rpm, 20.50 rpm"), ("1.234,5", "Enter a number") })
                {
                    list.Text = text;
                    Assert.False(form.Grid.FinishEntry());
                    Assert.True(form.Grid.IsCurrentCellInEditMode);
                    Assert.Same(list, form.Grid.EditingControl);
                    Assert.Equal(text, list.Text);
                    Assert.StartsWith("B2: ", form.SourceText);
                    Assert.Contains(reason.Replace(".", text == "20.3" ? 0.5m.ToString("F1").Substring(1, 1) : "."), form.SourceText);
                }

                // Neither a command nor another row takes the entry away.
                var row = form.Grid.CurrentTreeRow;
                await form.OpenFile(ArchivePath);
                Assert.True(form.Grid.IsCurrentCellInEditMode);
                Assert.False(form.Validate());
                Assert.Same(row, form.Grid.CurrentTreeRow);
                Assert.Equal((0, 0), (form.Workspace.EditCount, _dialogs.UnsavedCount));

                form.Grid.CancelEntry();
                Assert.False(form.Grid.IsCurrentCellInEditMode);
                Assert.Equal((0, 246.9m.ToString("F2")), (form.Workspace.EditCount, Show(form, "B2")));
            }
        });

        [WindowFact]
        public void KeysBeginAndEndAnEntry() => WindowThread.Run(async () =>
        {
            using (var form = await OpenPanel())
            {
                Choose(form, "LIM");
                Assert.True(form.Grid.HandleKey(Keys.Enter));
                var box = Assert.IsType<TextEditor>(form.Grid.EditingControl);
                box.Text = "9";
                Press(form, Keys.Escape);
                Assert.False(form.Grid.IsCurrentCellInEditMode);
                Assert.Equal((0, "5"), (form.Workspace.EditCount, Show(form, "LIM")));
                Application.DoEvents();
                Assert.Equal(0, form.Workspace.EditCount);

                // Typing replaces the value, and Enter stays in the row.
                var row = form.Grid.CurrentTreeRow;
                box = Edit<TextEditor>(form, "LIM", "1");
                Assert.Equal(("1", 1), (box.Text, box.SelectionStart));
                Press(form, Keys.Enter);
                Assert.Equal((1, "* 1"), (form.Workspace.EditCount, Show(form, "LIM")));
                Assert.Same(row, form.Grid.CurrentTreeRow);
                // The arrow keys open and close rows as before.
                Assert.Equal(0, form.Grid.CurrentCell.ColumnIndex);

                // Leaving the row finishes the entry, too.
                Edit<TextEditor>(form, "LIM").Text = "2";
                Assert.True(form.Validate());
                await Wait(() => Show(form, "LIM") == "* 2");

                // The first letter chooses in a list.
                Assert.Equal("Simple", Edit<OptionEditor>(form, "B1", "s").Text);
                form.Grid.CancelEntry();

                Menu(form, "Menu_Undo").PerformClick();
                Assert.Equal((0, "LIM: the change is undone."), (form.Workspace.EditCount, form.SourceText));
                Assert.False(Menu(form, "Menu_Undo").Enabled);
                Assert.Equal(AppText.Get(MissingStep.NothingToUndo), Menu(form, "Menu_Undo").ToolTipText);
                Choose(form, "B1");
                Assert.DoesNotContain("undone", form.SourceText);
            }

            void Press(MainForm form, Keys key)
            {
                var message = Message.Create(form.Grid.EditingControl.Handle, 0x100, (IntPtr)(int)key, IntPtr.Zero);
                // As the message loop does it.
                if (!form.Grid.EditingControl.PreProcessMessage(ref message))
                    NativeMethods.SendMessage(message.HWnd, message.Msg, message.WParam, message.LParam);
            }
        });

        [WindowFact]
        public void TellsWhyARowCannotBeEdited() => WindowThread.Run(async () =>
        {
            using (var form = await OpenPanel(2))
            {
                foreach (var (name, obstacle) in new[] { ("Basic", EditObstacle.NoValue), ("IO", EditObstacle.ReadOnly), ("RST", EditObstacle.NotInFile), ("OLD.9", EditObstacle.UnknownItem) })
                {
                    Choose(form, name);
                    Assert.False(form.StartEdit());
                    Assert.False(form.Grid.IsCurrentCellInEditMode);
                    Assert.Equal(AppText.Get(obstacle), form.SourceText);
                    Assert.Equal((false, AppText.Get(obstacle)), (Menu(form, "Menu_EditValue").Enabled, Menu(form, "Menu_EditValue").ToolTipText));
                }

                Choose(form, "LIM");
                Assert.True(Menu(form, "Menu_EditValue").Enabled);
                Assert.True(form.StartEdit());
                // The entry belongs to the version that is shown.
                form.Workspace.SelectVersion(1);
                Assert.False(form.Grid.IsCurrentCellInEditMode);
            }
        });

        [WindowFact]
        public void ASecretIsMaskedWhileItIsEntered() => WindowThread.Run(async () =>
        {
            using (var form = await OpenPanel())
            {
                var box = Edit<TextEditor>(form, "CODE");
                Assert.Equal(("", true), (box.Text, box.UseSystemPasswordChar));
                box.Text = "50001";
                Assert.True(form.Grid.FinishEntry());
                Assert.Equal(1, form.Workspace.EditCount);
                Assert.Equal("* " + RowValues.Mask, Show(form, "CODE"));
                // Nothing of it stays, and the next row is not masked.
                Assert.Equal("", box.Text);
                Assert.Same(box, Edit<TextEditor>(form, "LIM"));
                Assert.Equal(("5", false), (box.Text, box.UseSystemPasswordChar));
                box.Undo();
                Assert.DoesNotContain("50001", box.Text);
                form.Grid.CancelEntry();
                Assert.DoesNotContain("50001", form.SourceText + form.DetailsText);
                form.Workspace.UndoAll();
            }
        });

        [WindowFact]
        public void ChangesAreSavedByEveryCommand() => WindowThread.Run(async () =>
        {
            using (var form = await OpenDrive(false))
            {
                // Without finishing the entry before.
                Assert.False(form.SaveButton.Enabled);
                Edit<TextEditor>(form, "F1.01").Text = "11";
                Assert.True(form.SaveButton.Enabled);
                SaveOffer offered = null;
                _dialogs.OnSave = (offer, start) =>
                {
                    offered = offer;
                    return new SaveChoice(SaveTarget.NewVersion, null, "tuned");
                };
                Assert.True(await form.Save());
                Assert.Equal((3, 2, "11"), (offered.Targets.Count, form.Workspace.Version.Number, Show(form, "F1.01")));
                Assert.Equal(Application.ProductVersion, form.Workspace.Version.Program);

                _dialogs.SaveFile = Path.Combine(Folder, "copy.dpar");
                _dialogs.OnSave = (offer, start) =>
                {
                    Assert.Equal(new[] { SaveTarget.NewFile }, offer.Targets);
                    Assert.Equal("tuned", start.Comment);
                    return start;
                };
                Assert.True(await form.SaveAs());
                Assert.Equal(("example.drive22-SN-0042.dpar", _dialogs.SaveFile), (_dialogs.SaveFiles.Single().Name, form.Workspace.File.Path));
                Assert.Equal("tuned", form.Workspace.Version.Comment);
            }
        });

        [WindowFact]
        public void ChangesAreNotLostWithoutAQuestion() => WindowThread.Run(async () =>
        {
            using (var form = await OpenDrive(false))
            {
                Enter(form, "F1.01", "11");
                await form.OpenFile(ArchivePath);
                Assert.Equal((1, PendingLoss.OfflineEdits, 1), (_dialogs.UnsavedCount, _dialogs.LastLoss, form.Workspace.EditCount));

                // Also what is still in the editor when the window is closed.
                form.Workspace.UndoAll();
                Edit<TextEditor>(form, "F1.02").Text = "12";
                form.Close();
                await Wait(() => _dialogs.UnsavedCount == 2);
                Assert.True(form.Visible);
                Assert.Equal(1, form.Workspace.EditCount);

                _dialogs.Unsaved = DialogResult.No;
                form.Close();
                await Wait(() => !form.Visible);
            }

            Assert.Single(ParameterArchive.Open(ArchivePath).Value.Versions);
        });

        [WindowFact]
        public void AnOnlineEntryIsWrittenAfterTheConfirmation() => WindowThread.Run(async () =>
        {
            using (var form = await OpenDrive())
            {
                var file = File.ReadAllBytes(ArchivePath);
                // Declined.
                _dialogs.OnChange = plan => null;
                await Change(form, "F1.01", "11");
                Assert.Single(_dialogs.Changes);
                Assert.Empty(_device.Writes);
                Assert.DoesNotContain("11", Show(form, "F1.01"));

                _dialogs.OnChange = plan => ChangeFixtures.Confirm(plan);
                await Change(form, "F1.01", "11");
                Assert.Single(_device.Writes);
                Assert.Equal(11, _device.Registers[ChangeFixtures.Register("F1.01")]);
                await Wait(() => Show(form, "F1.01") == "√ 11");
                Assert.StartsWith("F1.01: ", form.SourceText);
                Assert.Contains(DeviceText.Get(WriteState.Written, "en"), form.DetailsText);
                Assert.Empty(_dialogs.Reports);
                Assert.Empty(_dialogs.Messages);

                // The same value again needs no question.
                await Change(form, "F1.01", "11,0");
                Assert.Equal((2, 1, "F1.01: the device already has this value."), (_dialogs.Changes.Count, _device.Writes.Count(), form.SourceText));

                // A limit that was only read for the plan.
                await Change(form, "F0.08", "51");
                Assert.Contains("50", Assert.Single(_dialogs.Messages));
                Assert.Single(_device.Writes);

                // A refusal is told by a report.
                _device.OnWrite = (register, value) => null;
                await Change(form, "F1.01", "12");
                Assert.Equal("F1.01=Refused", ChangeFixtures.Text(Assert.Single(_dialogs.Reports)));
                await Wait(() => Show(form, "F1.01") == "× 11");
                Assert.Equal(file, File.ReadAllBytes(ArchivePath));

                _dialogs.OnGoingOffline = reason => DialogResult.No;
                await form.Disconnect();
            }
        });

        [WindowFact]
        public void BesideTheFileTheColumnOfTheDeviceIsEdited() => WindowThread.Run(async () =>
        {
            using (var form = await OpenDrive())
            {
                form.Workspace.Show(WorkspaceDisplay.FileAndDevice);
                Edit<TextEditor>(form, "F1.01").Text = "11";
                Assert.Equal(ParameterGrid.SecondColumn, form.Grid.CurrentCell.ColumnIndex);
                Assert.True(form.Grid.FinishEntry());
                await Wait(() => !form.IsAsking);
                Assert.Equal("≠ √ 11", Show(form, "F1.01", ParameterGrid.SecondColumn));
                Assert.Equal(0, form.Workspace.EditCount);
                _dialogs.OnGoingOffline = reason => DialogResult.No;
                await form.Disconnect();
                Edit<TextEditor>(form, "F1.01");
                Assert.Equal(ValueColumn, form.Grid.CurrentCell.ColumnIndex);
                form.Grid.CancelEntry();
            }
        });

        [WindowFact]
        public void AsksBeforeLeavingAChangedDevice() => WindowThread.Run(async () =>
        {
            using (var form = await OpenDrive())
            {
                await Change(form, "F1.01", "11");
                await form.Disconnect();
                await form.OpenFile(ArchivePath);
                form.Close();
                await Wait(() => _dialogs.GoingOffline.Count == 3);
                Assert.All(_dialogs.GoingOffline, t => Assert.Equal("Leaving: F1.01=11 %", t));
                Assert.Equal((ConnectionState.Online, true), (form.Workspace.Connection, form.Visible));

                // Loading without saving keeps the user online.
                _dialogs.OnGoingOffline = reason => DialogResult.OK;
                await form.Disconnect();
                Assert.Equal((ConnectionState.Online, PendingLoss.LoadedValues), (form.Workspace.Connection, form.Workspace.PendingLoss));

                _dialogs.OnSave = (offer, start) => new SaveChoice(SaveTarget.NewVersion);
                await form.Save();
                await Change(form, "F1.01", "12");
                await form.Disconnect();
                Assert.Equal((ConnectionState.Offline, 3, 5), (form.Workspace.Connection, form.Workspace.Version.Number, _dialogs.GoingOffline.Count));
                Assert.Equal(12, form.Workspace.Version.Find(ArchiveFixtures.Key("F1.01")).Integer);
                Assert.Equal(0, _dialogs.UnsavedCount);
            }
        });

        [WindowFact]
        public void OpeningTheFirstFileDoesNotAsk() => WindowThread.Run(async () =>
        {
            OnlineFixtures.WriteDriveFile(ArchivePath, _device);
            using (var form = await OpenDrive(true, false))
            {
                await Change(form, "F1.01", "11");
                await form.OpenFile(ArchivePath);
                Assert.NotNull(form.Workspace.File);
                Assert.Empty(_dialogs.GoingOffline);
                Assert.Equal(PendingLoss.ChangedInDevice, form.Workspace.PendingLoss);
                _dialogs.OnGoingOffline = reason => DialogResult.No;
                await form.Disconnect();
            }
        });

        [WindowFact]
        public void ALossTellsWhatOnlyTheDeviceHas() => WindowThread.Run(async () =>
        {
            using (var form = await OpenDrive())
            {
                await Change(form, "F1.01", "11");
                await Lose(form);
                await Wait(() => _dialogs.GoingOffline.Count == 1);
                Assert.Equal("Lost: F1.01=11 %", _dialogs.GoingOffline[0]);
                Assert.Equal(PendingLoss.ChangedInDevice, form.Workspace.PendingLoss);

                // Again when the user leaves; then the known values are saved as an incomplete version.
                _dialogs.OnGoingOffline = reason => DialogResult.OK;
                _dialogs.OnSave = (offer, start) => new SaveChoice(SaveTarget.NewVersion);
                await form.Disconnect();
                Assert.Equal("LeavingLost: F1.01=11 %", _dialogs.GoingOffline[1]);
                Assert.Equal(ReadEnd.DeviceLost, Assert.Single(_dialogs.Incomplete));
                Assert.Equal((ConnectionState.Offline, 2, false), (form.Workspace.Connection, form.Workspace.Version.Number, form.Workspace.Version.IsComplete));
                Assert.Equal(11, form.Workspace.Version.Find(ArchiveFixtures.Key("F1.01")).Integer);
            }
        });

        [WindowFact]
        public void AfterALossTheUserCanConnectAgain() => WindowThread.Run(async () =>
        {
            using (var form = await OpenDrive())
            {
                await Change(form, "F1.01", "11");
                _dialogs.OnGoingOffline = reason =>
                {
                    _adapters = new[] { DriveFixtures.Adapter };
                    return DialogResult.OK;
                };
                // The loss may be over before this method sees it.
                _adapters = new AdapterInfo[0];
                form.Workspace.CheckAdapter(_adapters);
                await Wait(() => _dialogs.GoingOffline.Count == 1);
                await Wait(() => form.Workspace.Connection == ConnectionState.Online);
                Assert.Equal(PendingLoss.ChangedInDevice, form.Workspace.PendingLoss);
                await Wait(() => !form.IsAsking);
                _dialogs.OnGoingOffline = reason => DialogResult.No;
                await form.Disconnect();
                Assert.Equal(new[] { "Lost: F1.01=11 %", "Leaving: F1.01=11 %" }, _dialogs.GoingOffline);
            }
        });

        [WindowFact]
        public void ClosingWhileOneValueIsWrittenAsksAfterwards() => WindowThread.Run(async () =>
        {
            using (var form = await OpenDrive())
            {
                Task disconnecting = null;
                _device.OnWrite = (register, value) =>
                {
                    form.Invoke(new Action(() => disconnecting = form.Disconnect()));
                    return value;
                };
                await Change(form, "F1.01", "11");
                await disconnecting;
                // It is written, although the user has left, so the question names it.
                Assert.StartsWith("Leaving: F1.01=", Assert.Single(_dialogs.GoingOffline));
                Assert.Equal((ConnectionState.Online, 11), (form.Workspace.Connection, _device.Registers[ChangeFixtures.Register("F1.01")]));
                _dialogs.OnGoingOffline = reason => DialogResult.No;
                form.Close();
                await Wait(() => !form.Visible);
            }

            Assert.Equal(0, _device.OpenPorts);
        });

        [WindowFact]
        public void TheQuestionShowsWhatIsWritten() => WindowThread.Run(() =>
        {
            AppText.SetLanguage("en");
            using (var dialog = AppFixtures.Place(new ChangeValueDialog(CreatePlan("F1.01", 11, true))))
            {
                dialog.Show();
                Assert.Contains("SN-0042", dialog.QuestionText);
                Assert.Contains("COM7, 38400 8N1, address 1", dialog.QuestionText);
                Assert.Contains("F1.01 Motor setting 1", dialog.QuestionText);
                Assert.EndsWith(" → 11 %", dialog.QuestionText);
                Assert.Empty(dialog.Decisions);
                Assert.True(dialog.Accept.Enabled);
                Assert.Null(dialog.Confirmation);
                Assert.Equal(DialogResult.Cancel, ((Button)dialog.AcceptButton).DialogResult);
                Assert.Same(dialog.AcceptButton, dialog.ActiveControl);
                dialog.Accept.PerformClick();
                Assert.NotNull(dialog.Confirmation);
            }

            using (var dialog = AppFixtures.Place(new ChangeValueDialog(CreatePlan("F0.21", 4711, true))))
                Assert.EndsWith(RowValues.Mask + " → " + RowValues.Mask, dialog.QuestionText);
            using (var dialog = AppFixtures.Place(new ChangeValueDialog(CreatePlan("F0.20", 2, true))))
                Assert.EndsWith(AppText.Get("Mark_Dangerous"), dialog.QuestionText);
        });

        [WindowFact]
        public void EveryNeededDecisionIsTicked() => WindowThread.Run(() =>
        {
            AppText.SetLanguage("en");
            using (var dialog = AppFixtures.Place(new ChangeValueDialog(CreatePlan())))
            {
                dialog.Show();
                Assert.Equal(new[] { Decision.ModelConfirmed, Decision.UnknownConditionsAccepted }, dialog.Decisions.Keys);
                Assert.Contains("Only while the drive is stopped", dialog.Decisions[Decision.UnknownConditionsAccepted].Text);
                foreach (var box in dialog.Decisions.Values)
                {
                    Assert.False(box.Checked);
                    Assert.False(dialog.Accept.Enabled);
                    box.Checked = true;
                }

                Assert.True(dialog.Accept.Enabled);
                dialog.Decisions[Decision.ModelConfirmed].Checked = false;
                Assert.False(dialog.Accept.Enabled);
            }
        });

        [WindowTheory]
        [InlineData(0, "Stay online", "Go on without", "Load now")]
        [InlineData(1, "Not now", "Save as incomplete", "&Connect again")]
        [InlineData(2, "Cancel", "Go on without", "Save as incomplete")]
        public void GoingOfflineHasThreeAnswers(int reason, string cancel, string other, string accept) => WindowThread.Run(() =>
        {
            AppText.SetLanguage("en");
            using (var dialog = AppFixtures.Place(new GoingOfflineDialog(CreateChanged(), (GoingOfflineReason)reason)))
            {
                dialog.Show();
                Assert.Equal((cancel, accept), (((Button)dialog.AcceptButton).Text, dialog.Accept.Text));
                Assert.Contains(other, dialog.Controls.Cast<Control>().SelectMany(c => c.Controls.Cast<Control>()).SelectMany(c => c.Controls.OfType<Button>()).Select(b => b.Text));
                Assert.Same(dialog.AcceptButton, dialog.CancelButton);
                Assert.Contains("F1.01 Motor setting 1: 11 %", dialog.DetailsText);
                Assert.Contains("F0.21 Remote access code: " + RowValues.Mask, dialog.DetailsText);
            }
        });

        private async Task Lose(MainForm form)
        {
            _adapters = new AdapterInfo[0];
            form.Workspace.CheckAdapter(_adapters);
            await Wait(() => form.Workspace.Connection == ConnectionState.Lost);
        }
    }
}
