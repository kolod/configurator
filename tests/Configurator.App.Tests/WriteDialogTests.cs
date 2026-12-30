using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.App.Tests
{
    /// <summary>The list before writing, the report after it, and the way between them (FR-032 to FR-035).</summary>
    [Collection(nameof(WindowTests))]
    public class WriteDialogTests : TemporaryFolder
    {
        private readonly SimulatedDevice _device = ChangeFixtures.CreateLockable();
        private readonly TestDialogs _dialogs = new TestDialogs { OnConnect = proposal => OnlineFixtures.Direct(proposal.Description) };

        /// <summary>A plan that needs every decision there is; the port is closed already.</summary>
        internal static ChangePlan CreatePlan(string folder, bool isConverter = false) =>
            Use(folder, true, (session, archive) => ChangeFixtures.PlanRestore(session, archive.Versions[0]), isConverter);

        internal static ChangeReport CreateReport(string folder, bool isConverter = false) => Use(folder, false, (session, archive) =>
        {
            var decisions = ChangeFixtures.Decide();
            decisions.ConverterAccepted = isConverter;
            return ChangeExecutor.Execute(ChangeFixtures.Confirm(ChangeFixtures.PlanRestore(session, archive.Versions[0], "F0.20"), decisions), archive);
        }, isConverter);

        private static T Use<T>(string folder, bool isUnknown, Func<DeviceSession, ParameterArchive, T> action, bool isConverter = false)
        {
            var device = ChangeFixtures.CreateLockable();
            ParameterArchive archive;
            using (var session = DriveFixtures.Open(device))
                archive = ParameterArchive.Create(Path.Combine(folder, Guid.NewGuid() + ".dpar"), Encoding.UTF8.GetBytes(DescriptionFixtures.DeviceText("drive.yaml")),
                    DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1.0").Version, true).Value;
            foreach (var key in new[] { "F0.20", "F0.23", "F1.01", "F1.04", "F0.21", "F0.13" })
                DriveFixtures.Set(device, key, 2);
            if (isUnknown)
            {
                device.Registers.Remove(ChangeFixtures.Register("F0.00"));
                device.Registers.Remove(ChangeFixtures.Register("U0.00"));
                DriveFixtures.Set(device, "F0.02", 0x4242);
            }

            using (var session = isConverter ? OnlineFixtures.OpenByConverter(device) : DriveFixtures.Open(device))
                return action(session, archive);
        }

        private WritePlanDialog Show(ChangePlan plan = null)
        {
            AppText.SetLanguage("en");
            var dialog = AppFixtures.Place(new WritePlanDialog(plan ?? CreatePlan(Folder)));
            dialog.Show();
            return dialog;
        }

        private static string Text(PlanGrid grid) => string.Join("\n", grid.Rows.Cast<DataGridViewRow>()
            .Select(r => string.Join("|", r.Cells.Cast<DataGridViewCell>().Select(c => c is DataGridViewCheckBoxCell ? (bool)c.Value ? "[x]" : "[ ]" : (string)c.Value ?? ""))));

        private static void DecideAll(WritePlanDialog dialog)
        {
            foreach (var decision in dialog.Decisions.Where(d => d.Key != Decision.CopyDeclined))
                decision.Value.Checked = true;
            foreach (var condition in dialog.Conditions)
                condition.Checked = true;
            dialog.Passwords.Single().Text = ChangeFixtures.Password.ToString();
        }

        [WindowFact]
        public void ShowsEverythingOfThePlan() => WindowThread.Run(() =>
        {
            using (var dialog = Show())
            {
                Assert.Contains("Example Drives Example Drive 22, 2.2 kW", dialog.HeadingText);
                Assert.Contains("COM7, 38400 8N1, address 1", dialog.HeadingText);
                Assert.Contains("Version: 1 · ", dialog.HeadingText);
                Assert.Contains("already has these values: " + dialog.Plan.EqualCount, dialog.HeadingText);
                var text = Text(dialog.Grid);
                Assert.Contains("||Will be written: 2|||", text);
                Assert.Contains("|F1.01|Motor setting 1|2 %|879 %|", text);
                Assert.Contains("|F1.04|Motor setting 4|2|900|It is not known whether the condition is met: Only while the drive is stopped", text);
                Assert.Contains("||Will not be written: " + (dialog.Plan.Exclusions.Count - 1) + "|||", text);
                Assert.Contains("[ ]|F0.20|Factory settings|2|0|The parameter is marked as dangerous and was not chosen explicitly.", text);
                Assert.Contains("[ ]|F0.23|Line speed|2|5|The parameter is a communication setting and was not chosen explicitly.", text);
                Assert.All(dialog.Plan.Exclusions, e => Assert.Contains($"|{e.Key}|", text));

                Assert.Contains("saved first, as a further version", dialog.StepsText);
                Assert.Contains("to unlock the device: F0.99 Password = •••", dialog.StepsText);
                Assert.Contains("keeps the values: holding 8192 = 1", dialog.StepsText);
                Assert.Contains("has to be restarted", dialog.StepsText);
                Assert.Equal("", dialog.HintText);
            }
        });

        /// <summary>Dozens of them may differ, and the exclusions that matter would be overlooked among them (research R-26).</summary>
        [WindowTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void MeasuredValuesStandLastUnderTheirOwnHeading(bool differs) => WindowThread.Run(() =>
        {
            ChangePlan plan;
            using (var session = DriveFixtures.Open(_device))
            {
                var version = ChangeFixtures.Backup(session);
                foreach (var key in differs ? new[] { "U0.00", "U0.01", "F0.20", "F1.01" } : new[] { "F0.20", "F1.01" })
                    DriveFixtures.Set(_device, key, 2);
                plan = ChangeFixtures.PlanRestore(session, version);
            }

            using (var dialog = Show(plan))
            {
                var lines = Text(dialog.Grid).Split('\n');
                var excluded = Array.IndexOf(lines, "||Will not be written: 4|||");
                Assert.Equal(new[] { "U0.02", "F0.20", "F0.24", "F0.99" }, lines.Skip(excluded + 1).Take(4).Select(l => l.Split('|')[1]));
                Assert.StartsWith("[ ]|F0.20|", lines[excluded + 2]);
                Assert.Equal(differs ? new[] { "||Measured values, never written: 2|||", "|U0.00|State|2|0|The parameter shows a momentary state and is not restored.", "|U0.01|" } : new string[0],
                    lines.Skip(excluded + 5).Select((l, i) => i == 2 ? l.Substring(0, 7) : l));
            }
        });

        /// <summary>The copy is complete without them, so they are no reason for the question.</summary>
        [WindowFact]
        public void MeasuredValuesAreNotCountedAsMissingInTheCopy() => WindowThread.Run(() =>
        {
            using (var dialog = Show())
            {
                var unread = dialog.Plan.Copy.Unread.Keys.Select(k => k.ToString()).ToList();
                Assert.Contains("U0.00", unread);
                Assert.Equal(new[] { "F0.00", "F0.24", "U0.02" }, unread.Except(new[] { "U0.00", "F0.99" }).OrderBy(k => k, StringComparer.Ordinal));
                Assert.Contains("(missing: 3)", dialog.Decisions[Decision.IncompleteCopyAccepted].Text);
            }
        });

        [WindowFact]
        public void NothingIsDecidedInAdvance() => WindowThread.Run(() =>
        {
            using (var dialog = Show())
            {
                Assert.Equal(new[] { Decision.ModelConfirmed, Decision.OtherDeviceAccepted, Decision.IncompleteCopyAccepted, Decision.CopyDeclined }, dialog.Decisions.Keys.OrderBy(d => d));
                Assert.All(dialog.Decisions.Values.Concat(dialog.Kinds.Values).Concat(dialog.Conditions), b => Assert.False(b.Checked));
                Assert.Single(dialog.Conditions);
                // What only the user may want is not among what is needed.
                Assert.All(dialog.Kinds.Values.Concat(new[] { dialog.Decisions[Decision.CopyDeclined] }), b => Assert.NotSame(dialog.Decisions[Decision.ModelConfirmed].Parent, b.Parent));
                Assert.Equal("", dialog.Passwords.Single().Text);
                Assert.Same(dialog.CancelChoice, dialog.ActiveControl);
                Assert.Same(dialog.CancelChoice, dialog.CancelButton);
                Assert.Null(dialog.AcceptButton);
                Assert.False(dialog.AcceptChoice.Enabled);
            }
        });

        [WindowFact]
        public void WriteIsEnabledOnlyWithEveryDecision() => WindowThread.Run(() =>
        {
            using (var dialog = Show())
            {
                DecideAll(dialog);
                Assert.True(dialog.AcceptChoice.Enabled);
                Assert.Equal("", dialog.HintText);
                foreach (var box in dialog.Decisions.Where(d => d.Key != Decision.CopyDeclined).Select(d => d.Value).Concat(dialog.Conditions))
                {
                    box.Checked = false;
                    Assert.False(dialog.AcceptChoice.Enabled, box.Text);
                    box.Checked = true;
                    Assert.True(dialog.AcceptChoice.Enabled, box.Text);
                }

                foreach (var wrong in new[] { "", "70000", "x" })
                {
                    dialog.Passwords.Single().Text = wrong;
                    Assert.False(dialog.AcceptChoice.Enabled, wrong);
                }

                // Without a copy it does not matter that it would be incomplete.
                dialog.Passwords.Single().Text = "1";
                dialog.Decisions[Decision.IncompleteCopyAccepted].Checked = false;
                dialog.Decisions[Decision.CopyDeclined].Checked = true;
                Assert.True(dialog.AcceptChoice.Enabled);
                Assert.False(dialog.Decisions[Decision.IncompleteCopyAccepted].Enabled);
                Assert.DoesNotContain("saved first", dialog.StepsText);
            }
        });

        [WindowFact]
        public void OnlyTheButtonGivesAConfirmation() => WindowThread.Run(() =>
        {
            using (var dialog = Show())
            {
                dialog.AcceptChoice.PerformClick();
                Assert.Null(dialog.Confirmation);
                DecideAll(dialog);
                Assert.Null(dialog.Confirmation);
                dialog.AcceptChoice.PerformClick();
                Assert.Same(dialog.Plan, dialog.Confirmation.Plan);
                Assert.Equal(DialogResult.OK, dialog.DialogResult);
                // The password is only in the confirmation now, which gives it away once.
                Assert.Equal("", dialog.Passwords.Single().Text);
            }
        });

        [WindowTheory]
        [InlineData(Keys.Enter, true)]
        [InlineData(Keys.Escape, true)]
        [InlineData(Keys.Enter, false)]
        [InlineData(Keys.Escape, false)]
        public void EnterAndEscWriteNothing(Keys key, bool isInPassword) => WindowThread.Run(() =>
        {
            using (var dialog = Show())
            {
                DecideAll(dialog);
                var focused = isInPassword ? dialog.Passwords.Single() : (Control)dialog.CancelChoice;
                focused.Select();
                Assert.Same(focused, isInPassword ? dialog.Passwords.Single() : dialog.ActiveControl);
                var message = new Message { HWnd = focused.Handle, Msg = 0x100, WParam = (IntPtr)(int)key };
                focused.PreProcessMessage(ref message);
                Application.DoEvents();
                Assert.Null(dialog.Confirmation);
                Assert.NotEqual(DialogResult.OK, dialog.DialogResult);
                if (key == Keys.Enter && isInPassword)
                    Assert.True(dialog.Visible); // what was decided is not lost by mistake
            }
        });

        [WindowFact]
        public void MarkedParametersAreIncludedOneByOneOrByKind() => WindowThread.Run(() =>
        {
            using (var dialog = Show())
            {
                var before = Text(dialog.Grid);
                Assert.Contains("Include all dangerous parameters (1)", dialog.Kinds[ExclusionReason.Dangerous].Text);
                dialog.Include(ArchiveFixtures.Key("F0.20"), true);
                Assert.Contains("Will be written: 3", Text(dialog.Grid));
                Assert.Contains("[x]|F0.20|Factory settings|2|0|A change can be dangerous.", Text(dialog.Grid));
                Assert.True(dialog.Kinds[ExclusionReason.Dangerous].Checked);
                Assert.Contains(dialog.Plan.Writes, w => w.Item.Key.ToString() == "F0.20");
                dialog.Kinds[ExclusionReason.Dangerous].Checked = false;
                Assert.Equal(before, Text(dialog.Grid));

                dialog.Kinds[ExclusionReason.Communication].Checked = true;
                Assert.Contains("[x]|F0.23|", Text(dialog.Grid));
                Assert.Contains("[ ]|F0.20|", Text(dialog.Grid));
                dialog.Include(ArchiveFixtures.Key("F0.23"), false);
                Assert.False(dialog.Kinds[ExclusionReason.Communication].Checked);

                // What is not marked cannot be chosen.
                dialog.Include(ArchiveFixtures.Key("F0.21"), true);
                Assert.Equal(before, Text(dialog.Grid));
            }
        });

        [WindowFact]
        public void AConsentIsForTheParametersThatWereShown() => WindowThread.Run(() =>
        {
            using (var dialog = Show())
            {
                DecideAll(dialog);
                // It has no condition of its own.
                dialog.Include(ArchiveFixtures.Key("F0.23"), true);
                Assert.True(dialog.AcceptChoice.Enabled);
                // This one can be written only while the drive is stopped.
                dialog.Include(ArchiveFixtures.Key("F0.20"), true);
                Assert.False(dialog.Conditions.Single().Checked);
                Assert.Contains("parameters: 2", dialog.Conditions.Single().Text);
                Assert.False(dialog.AcceptChoice.Enabled);
            }
        });

        [WindowFact]
        public void TheSpaceBarChangesTheBoxOfARow() => WindowThread.Run(() =>
        {
            using (var dialog = Show())
            {
                var row = dialog.Grid.Rows.Cast<DataGridViewRow>().Single(r => (string)r.Cells[1].Value == "F0.20");
                dialog.Grid.CurrentCell = row.Cells[0];
                var message = new Message { HWnd = dialog.Grid.Handle, Msg = 0x100, WParam = (IntPtr)(int)Keys.Space };
                NativeMethods.SendMessage(dialog.Grid.Handle, message.Msg, message.WParam, IntPtr.Zero);
                Application.DoEvents();
                Assert.Contains("[x]|F0.20|", Text(dialog.Grid));
                Assert.Equal("F0.20", dialog.Grid.CurrentRow.Cells[1].Value);
            }
        });

        [WindowFact]
        public void SecretValuesAndPasswordsAreMasked() => WindowThread.Run(() =>
        {
            using (var dialog = Show())
            {
                Assert.Contains("|F0.21|Remote access code|•••|•••|Secret parameters are never restored.", Text(dialog.Grid));
                Assert.DoesNotContain("43981", Text(dialog.Grid));
                Assert.All(dialog.Passwords, p => Assert.True(p.UseSystemPasswordChar));
            }
        });

        [WindowFact]
        public void ABlockedPlanCannotBeConfirmed() => WindowThread.Run(() =>
        {
            var plan = Use(Folder, false, (session, archive) => ChangeFixtures.PlanRestore(session, ChangeFixtures.Backup(session)));
            using (var dialog = Show(plan))
            {
                Assert.Equal(new[] { BlockReason.NothingToWrite }, plan.Blocks);
                DecideAll(dialog);
                Assert.False(dialog.AcceptChoice.Enabled);
                Assert.Equal("There is nothing to write.", dialog.HintText);
            }
        });

        [WindowFact]
        public void TheReportHasEveryResult() => WindowThread.Run(() =>
        {
            AppText.SetLanguage("en");
            using (var dialog = new WriteReportDialog(CreateReport(Folder)))
            {
                Assert.Equal("All changes were carried out. Restart the device so that all changes take effect.", dialog.Heading);
                Assert.Contains("saved as version 2.", dialog.Content);
                Assert.Contains("Unlocking: Carried out.", dialog.Content);
                Assert.Contains("keep the values: Carried out.", dialog.Content);
                Assert.Contains("Parameters (3):", dialog.Content);
                Assert.Contains("F0.20 Factory settings: 2 → 0. Written and verified.", dialog.Content);
                Assert.Contains("F1.01 Motor setting 1: 2 % → 879 %. Written and verified.", dialog.Content);
                Assert.Contains("no differences from the version", dialog.Content);
            }
        });

        [WindowFact]
        public void TheReportTellsWhatWentWrong() => WindowThread.Run(() =>
        {
            AppText.SetLanguage("en");
            var failed = Use(Folder, false, (session, archive) =>
            {
                File.WriteAllText(archive.Path + ".tmp", "another program is saving");
                return ChangeExecutor.Execute(ChangeFixtures.Confirm(ChangeFixtures.PlanRestore(session, archive.Versions[0]), ChangeFixtures.Decide()), archive);
            });
            using (var dialog = new WriteReportDialog(failed))
            {
                Assert.StartsWith("The present values could not be saved, so nothing was written.", dialog.Heading);
                Assert.Contains(".dpar.tmp", dialog.Heading);
                Assert.Contains("were not saved", dialog.Content);
                Assert.Contains("F1.01 Motor setting 1: 2 % → 879 %. Not attempted.", dialog.Content);
                Assert.Contains("were not all read again", dialog.Content);
            }
        });

        private async Task<MainForm> Open()
        {
            OnlineFixtures.WriteDriveFile(ArchivePath, _device);
            var form = AppFixtures.CreateMain(Folder, _dialogs, workspace: OnlineFixtures.Create(_device, true));
            form.Show();
            await form.OpenFile(ArchivePath);
            await form.Connect();
            foreach (var key in new[] { "F1.01", "F1.02" })
                DriveFixtures.Set(_device, key, 2);
            return form;
        }

        private static async Task Wait(Func<bool> condition)
        {
            for (var i = 0; i < 1000 && !condition(); i++)
                await Task.Delay(10);
            Assert.True(condition());
        }

        [WindowFact]
        public void WritesAndShowsTheReport() => WindowThread.Run(async () =>
        {
            using (var form = await Open())
            {
                await form.LoadInto();
                Assert.Empty(_dialogs.Reports);
                Assert.Empty(_device.Writes);

                var operations = new HashSet<string>();
                form.Workspace.Changed += (sender, e) => operations.Add(form.OperationText.Split('\r')[0]);
                _dialogs.OnWrite = plan => ChangeFixtures.Confirm(plan, ChangeFixtures.Decide());
                await form.LoadInto();
                Assert.Equal(ChangeEnd.Finished, _dialogs.Reports.Single().End);
                Assert.Contains("Preparing the changes…", operations);
                Assert.Contains("Writing into the device…", operations);
                Assert.Equal((2, 1), (form.VersionList.Items.Count, form.VersionList.SelectedIndex)); // the newest one is the first
                Assert.Equal(1, form.Workspace.Version.Number);
                Assert.Empty(_dialogs.Messages);
                await form.Disconnect();
            }
        });

        [WindowFact]
        public void WithoutAFileOrADeviceTheMissingStepIsNamed() => WindowThread.Run(async () =>
        {
            using (var form = AppFixtures.CreateMain(Folder, _dialogs, workspace: OnlineFixtures.Create(_device, true)))
            {
                form.Show();
                await form.LoadInto();
                OnlineFixtures.WriteDriveFile(ArchivePath, _device);
                await form.OpenFile(ArchivePath);
                await form.LoadInto();
                Assert.Equal(new[] { "Open a file first.", "Connect to the device first." }, _dialogs.Messages);
            }
        });

        /// <summary>FR-034: the present request is finished, the report shown, and only then the port released.</summary>
        [WindowTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void ClosingWhileWritingShowsTheReportFirst(bool closes) => WindowThread.Run(async () =>
        {
            var form = await Open();
            var isClosed = false;
            var portsAtReport = -1;
            form.FormClosed += (sender, e) => isClosed = true;
            _dialogs.OnWrite = plan => ChangeFixtures.Confirm(plan, ChangeFixtures.Decide());
            _dialogs.OnReport = () =>
            {
                Assert.False(isClosed);
                portsAtReport = _device.OpenPorts;
            };
            using (var gate = new System.Threading.ManualResetEventSlim())
            {
                var isWriting = false;
                _device.OnWrite = (register, value) =>
                {
                    isWriting = true;
                    gate.Wait();
                    return value;
                };
                var writing = form.LoadInto();
                await Wait(() => isWriting);
                if (closes)
                    form.Close();
                else
                    form.CancelOperation.PerformClick();
                await Task.Delay(100);
                Assert.False(isClosed);
                Assert.Empty(_dialogs.Reports);
                gate.Set();
                await writing;
            }

            Assert.Equal(ChangeEnd.Cancelled, _dialogs.Reports.Single().End);
            Assert.Equal(1, portsAtReport);
            if (!closes)
            {
                Assert.Equal(ConnectionState.Online, form.Workspace.Connection);
                form.Close();
            }

            await Wait(() => isClosed);
            Assert.Equal(0, _device.OpenPorts);
            Assert.Single(_dialogs.Reports);
        });

        [WindowFact]
        public void DisconnectingWhileWritingShowsTheReport() => WindowThread.Run(async () =>
        {
            using (var form = await Open())
            {
                _dialogs.OnWrite = plan => ChangeFixtures.Confirm(plan, ChangeFixtures.Decide());
                Task disconnecting = null;
                using (var gate = new System.Threading.ManualResetEventSlim())
                {
                    var isWriting = false;
                    _device.OnWrite = (register, value) =>
                    {
                        isWriting = true;
                        gate.Wait();
                        return value;
                    };
                    var writing = form.LoadInto();
                    await Wait(() => isWriting);
                    disconnecting = form.Disconnect();
                    gate.Set();
                    await writing;
                }

                await disconnecting;
                Assert.Equal(ChangeEnd.Cancelled, _dialogs.Reports.Single().End);
                Assert.Equal(ConnectionState.Offline, form.Workspace.Connection);
            }
        });

        [WindowFact]
        public void ALossWhileTheListIsShownWritesNothing() => WindowThread.Run(async () =>
        {
            using (var form = await Open())
            {
                _dialogs.OnWrite = plan =>
                {
                    form.Workspace.CheckAdapter(new AdapterInfo[0]);
                    for (var i = 0; i < 500 && form.Workspace.Connection != ConnectionState.Lost; i++)
                    {
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(10);
                    }

                    return ChangeFixtures.Confirm(plan, ChangeFixtures.Decide());
                };
                await form.LoadInto();
                Assert.Equal(new[] { "Connect to the device first." }, _dialogs.Messages);
                Assert.Empty(_dialogs.Reports);
                Assert.Empty(_device.Writes);
            }
        });
    }
}
