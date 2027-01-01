using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Agents;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Tests.Agents;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Routing;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.App.Tests.AgentAccessTests;

namespace Configurator.App.Tests
{
    /// <summary>What the person sees of the changes that an agent proposes, and decides about them (contracts/screens.md of specs/008-mcp-server; FR-025, FR-047).</summary>
    [Collection(nameof(WindowTests))]
    public class ProposalDialogTests : TemporaryFolder
    {
        private readonly SimulatedDevice _device = DriveFixtures.Create();
        private readonly TestDialogs _dialogs = new TestDialogs
        {
            OnChoose = entries => OnlineFixtures.Describe(OnlineFixtures.DriveYaml),
            OnConnect = proposal => OnlineFixtures.Direct(proposal.Description)
        };

        /// <summary>The main window with a device and an agent; the agent runs outside the thread of the window.</summary>
        private async Task Run(Func<MainForm, SimulatedMcpAgent, Task> action, string name = "Test agent")
        {
            using (var form = AppFixtures.CreateMain(Folder, _dialogs, workspace: OnlineFixtures.Create(_device, true)))
            {
                form.Show();
                await form.Connect();
                Assert.Equal(ConnectionState.Online, form.Workspace.Connection);
                await Start(form);
                using (var agent = await CreateAgent(form, name))
                    await action(form, agent);
                form.Agents.Stop();
                if (!form.IsDisposed && form.Workspace.Connection != ConnectionState.Offline)
                    await form.Workspace.Disconnect(true);
            }
        }

        private static async Task<ToolAnswer> Propose(MainForm form, SimulatedMcpAgent agent, string reason, params (string Number, string Value)[] changes)
        {
            var answer = await Task.Run(() => agent.Call("propose_device_changes", ProposalFixtures.Propose(reason, changes)));
            Assert.True(answer.Error == null, answer.Text);
            await Wait(() => form.AgentBar.ProposalText.Length > 0);
            return answer;
        }

        private static Task<ToolAnswer> Get(SimulatedMcpAgent agent, int number = 1) => Task.Run(() => agent.Call("get_proposal", "{\"proposal\":" + number + "}"));

        private static ToolStripMenuItem Item(MainForm form) => form.MainMenuStrip.Items.Cast<ToolStripMenuItem>().SelectMany(m => m.DropDownItems.OfType<ToolStripMenuItem>())
            .Single(i => i.Name == "Menu_ShowProposal");

        /// <summary>As if it were pressed while the control has the focus.</summary>
        private static void Press(Control control, Keys key)
        {
            var message = Message.Create(control.Handle, 0x100, new IntPtr((int)key), IntPtr.Zero);
            control.PreProcessMessage(ref message);
        }

        private static void AcceptCopy(ProposalDialog dialog)
        {
            Assert.False(dialog.AcceptChoice.Enabled);
            dialog.Decisions[Decision.IncompleteCopyAccepted].Checked = true;
        }

        private static string[] Boxes(PlanGrid grid) => grid.Rows.Cast<DataGridViewRow>().Where(r => r.Cells[PlanGrid.IncludeColumn] is DataGridViewCheckBoxCell).Select(r => r.Tag.ToString()).ToArray();

        /// <summary>From the arrival to the report. Nothing takes the keyboard from the person.</summary>
        [WindowFact]
        public void AProposalIsShownConfirmedAndReported() => WindowThread.Run(() => Run(async (form, agent) =>
        {
            Assert.Equal("", form.AgentBar.ProposalText);
            Assert.False(Item(form).Enabled);
            form.ActiveControl = form.SearchBox;
            form.SearchBox.Text = "mot";
            _dialogs.OnProposal = dialog => throw new InvalidOperationException("Nothing may open by itself.");
            await Propose(form, agent, "Less current", ("F1.01", "100"));
            Assert.Equal("An agent proposes changes: 1, 10 min left", form.AgentBar.ProposalText);
            Assert.Same(form.SearchBox, form.ActiveControl);
            Press(form.SearchBox, Keys.Enter);
            Press(form.SearchBox, Keys.Space);
            Assert.Equal(("open", "mot"), ((string)(await Get(agent))["state"], form.SearchBox.Text));

            _dialogs.OnProposal = dialog =>
            {
                Assert.Equal("Proposal of an agent", dialog.Text);
                Assert.Contains("says about itself “Test agent”", dialog.AgentText);
                Assert.Equal("Less current", dialog.ReasonField.Text);
                Assert.Same(dialog.CancelChoice, dialog.ActiveControl);
                Assert.Equal(("Refuse", null, null), (dialog.CancelChoice.Text, dialog.AcceptButton, dialog.CancelButton));
                Assert.Contains("COM7, 38400 8N1, address 1", dialog.HeadingText);
                Assert.Contains("Will be written: 1", string.Concat(dialog.Grid.Rows.Cast<DataGridViewRow>().Select(r => r.Cells[PlanGrid.NameColumn].Value)));
                Assert.Equal("New value", dialog.Grid.Columns[PlanGrid.NewColumn].HeaderText);
                Assert.Equal("Time left to decide: 10 min", dialog.TimeText);
                // The copy cannot be declined, and what it lacks is named.
                Assert.Contains("saved first, in this new file", dialog.CopyText);
                Assert.Equal(form.Settings.Agents.Folder, Path.GetDirectoryName(dialog.TargetText));
                Assert.DoesNotContain(Decision.CopyDeclined, dialog.Decisions.Keys);
                Assert.NotEmpty(dialog.MissingText);
                Assert.Contains("not checked on a real device", dialog.NotesText);
                Assert.Equal("", dialog.ToChooseText);
                AcceptCopy(dialog);
                dialog.AcceptChoice.PerformClick();
                return Task.CompletedTask;
            };
            form.AgentBar.ShowButton.AccessibilityObject.DoDefaultAction();
            await Wait(() => _dialogs.Reports.Count == 1 && !form.IsAsking);
            var report = _dialogs.Reports.Single();
            Assert.Equal(ChangeEnd.Finished, report.End);
            Assert.Equal("", form.AgentBar.ProposalText);
            Assert.Equal("done", (await Get(agent))["state"]);
            using (var dialog = new WriteReportDialog(report))
            {
                Assert.Contains("saved as version 1 of " + report.Archive.Path, dialog.Content);
                Assert.DoesNotContain("the version", dialog.Content);
            }

            AppText.SetLanguage("en");
            Assert.Contains("for the agent Test agent", SourceNames.Describe(ParameterArchive.Open(report.Archive.Path).Value.Versions.Single()));
            Assert.Empty(_dialogs.Messages);
        }));

        /// <summary>FR-025: an agent can write anything, but not make it look like words of the program.</summary>
        [WindowFact]
        public void TheWordsOfTheAgentArePlainText() => WindowThread.Run(() => Run(async (form, agent) =>
        {
            var reason = "<b>Safe</b> & {0} https://example.org\nSecond\u202E line\u0007\r\n" + string.Join("\n", Enumerable.Range(3, 10));
            await Propose(form, agent, reason, ("F1.01", "100"));
            _dialogs.OnProposal = dialog =>
            {
                Assert.Contains("“<b>A&B</b>”", dialog.AgentText);
                Assert.StartsWith("<b>Safe</b> & {0} https://example.org\r\nSecond line \r\n3\r\n4", dialog.ReasonField.Text);
                Assert.True(dialog.ReasonField.ReadOnly);
                Assert.IsType<TextBox>(dialog.ReasonField);
                // At most six lines are visible.
                Assert.Equal(ScrollBars.Vertical, dialog.ReasonField.ScrollBars);
                Assert.InRange(dialog.ReasonField.ClientSize.Height / dialog.ReasonField.Font.Height, 5, 6);
                return Task.CompletedTask;
            };
            await form.ShowProposal();
            Assert.Equal(1, _dialogs.ProposalCount);
        }, "<b>A&B</b>"));

        /// <summary>One box for each marked parameter, none for all of them.</summary>
        [WindowFact]
        public void EachMarkedParameterIsChosenByItself() => WindowThread.Run(() => Run(async (form, agent) =>
        {
            var answer = await Propose(form, agent, "x", ("F1.01", "100"), ("F0.20", "1"), ("F0.22", "2"));
            Assert.Equal(new[] { "F0.20", "F0.22" }, answer.Texts("needsChoice"));
            _dialogs.OnProposal = dialog =>
            {
                Assert.Equal(new[] { "F0.20", "F0.22" }, Boxes(dialog.Grid));
                Assert.Contains("not chosen: 2", dialog.ToChooseText);
                Assert.Single(LayoutCheck.Descendants(dialog).OfType<CheckBox>(), b => b.Visible);
                AcceptCopy(dialog);
                Assert.True(dialog.AcceptChoice.Enabled);
                dialog.Include(ArchiveFixtures.Key("F0.22"), true);
                Assert.Contains("not chosen: 1", dialog.ToChooseText);
                Assert.Equal("F1.01 F0.22", ChangeFixtures.Keys(dialog.Plan.Writes));
                // What the agent wants is shown also for the other one.
                var row = dialog.Grid.Rows.Cast<DataGridViewRow>().Single(r => r.Tag?.ToString() == "F0.20");
                Assert.Equal((false, "1"), (row.Cells[PlanGrid.IncludeColumn].Value, row.Cells[PlanGrid.NewColumn].Value));
                dialog.AcceptChoice.PerformClick();
                return Task.CompletedTask;
            };
            await form.ShowProposal();
            Assert.Equal("F101 F01C", ChangeFixtures.WrittenRegisters(_device));
            Assert.Equal(new[] { "not-written", "written", "written" }, (await Get(agent)).List("results").Select(r => r["result"]));
        }));

        [WindowFact]
        public void EscLeavesItOpenAndRefusingEndsIt() => WindowThread.Run(() => Run(async (form, agent) =>
        {
            await Propose(form, agent, "x", ("F1.01", "100"));
            _dialogs.OnProposal = dialog =>
            {
                Press(dialog.ActiveControl, Keys.Escape);
                Assert.Equal(DialogResult.Cancel, dialog.DialogResult);
                return Task.CompletedTask;
            };
            Item(form).Enabled = true;
            Item(form).PerformClick();
            await Wait(() => _dialogs.ProposalCount == 1 && !form.IsAsking);
            Assert.Equal("open", (await Get(agent))["state"]);
            Assert.NotEmpty(form.AgentBar.ProposalText);

            // Enter does what the selected button says.
            _dialogs.OnProposal = dialog =>
            {
                Press(dialog.ActiveControl, Keys.Enter);
                return Task.CompletedTask;
            };
            await form.ShowProposal();
            Assert.Equal("refused", (await Get(agent))["state"]);
            Assert.Equal("", form.AgentBar.ProposalText);

            await Propose(form, agent, "x", ("F1.01", "100"));
            form.AgentBar.RefuseButton.AccessibilityObject.DoDefaultAction();
            await Wait(() => form.AgentBar.ProposalText.Length == 0);
            Assert.Equal("refused", (await Get(agent, 2))["state"]);
            Assert.Equal(2, _dialogs.ProposalCount);
            Assert.Empty(_device.Writes);
            Assert.Empty(_dialogs.Messages);
        }));

        /// <summary>FR-028: other values than those that the person saw need another decision.</summary>
        [WindowFact]
        public void AfterAChangeTheListIsShownAgain() => WindowThread.Run(() => Run(async (form, agent) =>
        {
            await Propose(form, agent, "x", ("F1.01", "100"));
            _dialogs.OnProposal = dialog =>
            {
                var isAgain = _dialogs.ProposalCount == 2;
                Assert.Equal(isAgain, dialog.NotesText.StartsWith("The device has other present values now", StringComparison.Ordinal));
                Assert.Equal(isAgain ? 700 : 879, dialog.Plan.Writes.Single().Present.Integer);
                Assert.Empty(_device.Writes);
                // Nothing is ticked in advance the second time either.
                AcceptCopy(dialog);
                DriveFixtures.Set(_device, "F1.01", 700);
                dialog.AcceptChoice.PerformClick();
                return Task.CompletedTask;
            };
            await form.ShowProposal();
            Assert.Equal(2, _dialogs.ProposalCount);
            Assert.Equal(ChangeEnd.Finished, _dialogs.Reports.Single().End);
            Assert.Single(_device.Writes);
        }));

        [WindowTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void NothingCanBeConfirmedAfterTheEnd(bool isWithdrawn) => WindowThread.Run(() => Run(async (form, agent) =>
        {
            await Propose(form, agent, "x", ("F1.01", "100"));
            _dialogs.OnProposal = async dialog =>
            {
                AcceptCopy(dialog);
                Assert.True(dialog.AcceptChoice.Enabled);
                if (isWithdrawn)
                    Assert.Equal("withdrawn", (await Task.Run(() => agent.Call("withdraw_proposal", "{\"proposal\":1}")))["state"]);
                else
                    form.Agents.SetFunctions(AgentFunctions.Read);
                await Wait(() => !dialog.AcceptChoice.Enabled);
                Assert.Equal(isWithdrawn ? "The agent has taken the proposal back. Nothing was written." : "Agents are not permitted to propose this any more. Nothing was written.", dialog.TimeText);
                Assert.Equal("Close", dialog.CancelChoice.Text);
                dialog.CancelChoice.PerformClick();
            };
            await form.ShowProposal();
            Assert.Empty(_device.Writes);
            Assert.Equal("", form.AgentBar.ProposalText);
        }));

        /// <summary>FR-027.</summary>
        [WindowFact]
        public void WhenTheTimeIsOverItCannotBeConfirmed() => WindowThread.Run(async () =>
        {
            AppText.SetLanguage("en");
            var clock = new VirtualClock();
            var settings = ProgramSettings.Load(Path.Combine(Folder, ProgramSettings.FileName)).Agents;
            settings.Port = TestRouter.GetFreePort();
            settings.Functions = AgentFunctions.All;
            using (var workspace = OnlineFixtures.Create(_device, true))
            using (var server = ProposalFixtures.CreateServer(workspace, settings, clock))
            {
                Assert.True((await workspace.Connect(OnlineFixtures.Direct(OnlineFixtures.Describe(OnlineFixtures.DriveYaml)))).Succeeded);
                server.Start();
                await Wait(() => server.Status.State == AccessState.Waiting);
                using (var agent = await CreateAgent(settings))
                {
                    await Task.Run(() => agent.Call("propose_device_changes", ProposalFixtures.Propose("x", ("F1.01", "100"))));
                    var proposal = server.Proposal;
                    using (var dialog = AppFixtures.Place(new ProposalDialog(server, proposal, await server.Show(proposal))))
                    {
                        dialog.Show();
                        AcceptCopy(dialog);
                        clock.Wait(TimeSpan.FromSeconds(8.5 * 60));
                        await Wait(() => dialog.TimeText == "Time left to decide: 2 min");
                        Assert.True(dialog.AcceptChoice.Enabled);
                        clock.Wait(TimeSpan.FromSeconds(1.5 * 60));
                        await Wait(() => !dialog.AcceptChoice.Enabled);
                        Assert.Equal("The time for the decision is over. Nothing was written.", dialog.TimeText);
                        Assert.Null(dialog.Confirmation);
                    }
                }

                server.Stop();
                await workspace.Disconnect(true);
            }
        });

        [WindowFact]
        public void ALostDeviceEndsIt() => WindowThread.Run(() => Run(async (form, agent) =>
        {
            await Propose(form, agent, "x", ("F1.01", "100"));
            _device.RemovedAfter = _device.Requests.Count;
            await form.ShowProposal();
            Assert.Equal(0, _dialogs.ProposalCount);
            Assert.Single(_dialogs.Messages);
            Assert.Equal("cancelled", (await Get(agent))["state"]);
            Assert.Equal("", form.AgentBar.ProposalText);
        }));

        /// <summary>The existing question of a running write: the present request is finished, and the report comes first.</summary>
        [WindowFact]
        public void ClosingWhileAProposalIsWrittenShowsTheReportFirst() => WindowThread.Run(() => Run(async (form, agent) =>
        {
            var isClosed = false;
            form.FormClosed += (sender, e) => isClosed = true;
            await Propose(form, agent, "x", ("F1.01", "100"), ("F1.02", "5"));
            _dialogs.OnGoingOffline = reason => DialogResult.No;
            _dialogs.OnReport = () => Assert.False(isClosed);
            _dialogs.OnProposal = dialog =>
            {
                AcceptCopy(dialog);
                dialog.AcceptChoice.PerformClick();
                return Task.CompletedTask;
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
                var showing = form.ShowProposal();
                await Wait(() => isWriting);
                form.Close();
                Assert.False(isClosed);
                await Wait(() => form.Workspace.CanDo(WorkspaceCommand.Cancel) != MissingStep.None);
                gate.Set();
                await showing;
            }

            Assert.Equal(ChangeEnd.Cancelled, _dialogs.Reports.Single().End);
            await Wait(() => isClosed);
            Assert.Single(_device.Writes);
        }));

        /// <summary>A command of the person is running.</summary>
        [WindowFact]
        public void DuringAnotherCommandTheReasonIsNamed() => WindowThread.Run(() => Run(async (form, agent) =>
        {
            await Propose(form, agent, "x", ("F1.01", "100"));
            _dialogs.SaveFile = null;
            _dialogs.OnWrite = plan => null;
            using (var gate = new System.Threading.ManualResetEventSlim())
            {
                _device.OnRequest = number => gate.Wait();
                _dialogs.SaveFile = ArchivePath;
                var loading = form.Load();
                await Wait(() => form.Workspace.IsBusy);
                await form.ShowProposal();
                Assert.Single(_dialogs.Messages);
                Assert.Equal(0, _dialogs.ProposalCount);
                form.CancelOperation.PerformClick();
                gate.Set();
                await loading;
            }

            Assert.Equal("open", (await Get(agent))["state"]);
        }));
    }
}
