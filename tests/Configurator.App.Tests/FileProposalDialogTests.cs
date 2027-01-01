using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Agents;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Agents;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.App.Tests.AgentAccessTests;

namespace Configurator.App.Tests
{
    /// <summary>
    /// What the person sees of a change of the open file that an agent proposes, and of a description from an agent (contracts/screens.md of
    /// specs/008-mcp-server; FR-035 to FR-036d).
    /// </summary>
    [Collection(nameof(WindowTests))]
    public class FileProposalDialogTests : TemporaryFolder
    {
        private const string Note = "The description of this device comes from an agent";

        private readonly TestDialogs _dialogs = new TestDialogs();

        /// <summary>The main window with the file of the panel and an agent; no device is connected.</summary>
        private async Task Run(Func<MainForm, SimulatedMcpAgent, Task> action)
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            using (var form = AppFixtures.CreateMain(Folder, _dialogs))
            {
                form.Show();
                await form.OpenFile(ArchivePath);
                _dialogs.Problems.Clear();
                await Start(form);
                using (var agent = await CreateAgent(form))
                    await action(form, agent);
                form.Agents.Stop();
            }
        }

        private static async Task Propose(MainForm form, SimulatedMcpAgent agent, string tool, string arguments)
        {
            var answer = await Task.Run(() => agent.Call(tool, arguments));
            Assert.True(answer.Error == null, answer.Text);
            await Wait(() => form.AgentBar.ProposalText.Length > 0);
        }

        private static Task ProposeValues(MainForm form, SimulatedMcpAgent agent, int version = 1) =>
            Propose(form, agent, "propose_file_values", ProposalFixtures.ProposeValues("More precise", version, ("B4", "2")));

        private static Task ProposeDescription(MainForm form, SimulatedMcpAgent agent) =>
            Propose(form, agent, "propose_file_description", ProposalFixtures.Describe("Clearer", ProposalFixtures.ChangedPanel));

        private static async Task<object> GetState(SimulatedMcpAgent agent, int number = 1) => (await Task.Run(() => agent.Call("get_proposal", "{\"proposal\":" + number + "}")))["state"];

        private string[] Backups(MainForm form) => Directory.Exists(form.Agents.BackupFolder) ? Directory.GetFiles(form.Agents.BackupFolder) : new string[0];

        [WindowFact]
        public void ValuesAreShownConfirmedAndReported() => WindowThread.Run(() => Run(async (form, agent) =>
        {
            var before = File.ReadAllBytes(ArchivePath);
            await ProposeValues(form, agent);
            Assert.Equal("An agent proposes changes of the open file: 1, 10 min left", form.AgentBar.ProposalText);
            _dialogs.OnFileProposal = dialog =>
            {
                Assert.Contains("says about itself “Test agent”", dialog.AgentText);
                Assert.Equal(("More precise", ArchivePath), (dialog.ReasonField.Text, dialog.FileText));
                Assert.Contains("made from version 1", dialog.TargetText);
                Assert.Equal(form.Agents.BackupFolder, dialog.FolderText);
                Assert.Equal(new[] { "B4", "Decimals", "1", "2" }, dialog.Differences.Texts.Single());
                Assert.Equal("", dialog.NotesText);
                // The hidden note moves nothing: the list takes the rest of the window.
                var height = dialog.Differences.Height;
                dialog.Height += 100;
                Assert.Equal(height + 100, dialog.Differences.Height);
                Assert.Same(dialog.CancelChoice, dialog.ActiveControl);
                Assert.Equal(("Refuse", null, null), (dialog.CancelChoice.Text, dialog.AcceptButton, dialog.CancelButton));
                // The secret value is not in the new version, which is never accepted in advance.
                Assert.Contains("CODE Access code", dialog.MissingText);
                Assert.Null(dialog.Losses.Parent);
                Assert.False(dialog.MissingBox.Checked || dialog.AcceptChoice.Enabled);
                dialog.MissingBox.Checked = true;
                Assert.Equal(before, File.ReadAllBytes(ArchivePath));
                dialog.AcceptChoice.PerformClick();
                return Task.CompletedTask;
            };
            // No device is needed.
            form.AgentBar.ShowButton.AccessibilityObject.DoDefaultAction();
            await Wait(() => _dialogs.Messages.Count == 1 && !form.IsAsking);
            var backup = Backups(form).Single();
            Assert.Equal(before, File.ReadAllBytes(backup));
            Assert.Contains("has the new version 4", _dialogs.Messages.Single());
            Assert.EndsWith(backup, _dialogs.Messages.Single());
            Assert.Equal("done", await GetState(agent));
            Assert.Equal(4, form.Workspace.Version.Number);
            Assert.Equal("", form.AgentBar.ProposalText);
        }));

        /// <summary>FR-036d: one box for each protection, none for all of them.</summary>
        [WindowFact]
        public void EachLostProtectionIsAcceptedByItself() => WindowThread.Run(() => Run(async (form, agent) =>
        {
            await ProposeDescription(form, agent);
            _dialogs.OnFileProposal = dialog =>
            {
                Assert.StartsWith(Note, dialog.NotesText);
                var losses = dialog.Losses.Texts;
                Assert.Contains(losses, l => l[0] == "M1[1]" && l[2] == "Mark “dangerous”" && l[3] == "dangerous");
                Assert.Contains(losses, l => l[0] == "B2" && l[2] == "Limits" && l[3].Contains("600") && l[4].Contains("655"));
                Assert.Contains(losses, l => l[0] == "CODE" && l[2].StartsWith("Mark “secret”\r\nAgents will get its values", StringComparison.Ordinal));
                Assert.Empty(dialog.Losses.Ticked);
                Assert.Null(dialog.MissingBox.Parent);

                var lines = dialog.Differences.Texts;
                Assert.Contains(lines, l => l[1] == "−" && l[2].Contains("max: 600,"));
                Assert.Contains(lines, l => l[1] == "+" && l[2].Contains("max: 655,"));
                // An invisible difference is made visible.
                Assert.Contains(lines, l => l[1] == "+" && l[2].Contains(@"Minimum\u200B speed"));
                Assert.All(lines, l => Assert.True(l[2].Length <= 300));

                for (var i = 0; i < losses.Count; i++)
                {
                    Assert.False(dialog.AcceptChoice.Enabled);
                    Assert.Contains("Not accepted yet: " + (losses.Count - i) + ".", dialog.ToAcceptText);
                    dialog.Losses.Toggle(i);
                }

                Assert.True(dialog.AcceptChoice.Enabled);
                dialog.Losses.Toggle(0);
                Assert.False(dialog.AcceptChoice.Enabled);
                // A change of the language keeps the choice.
                AppText.SetLanguage("uk");
                Assert.Equal(losses.Count - 1, dialog.Losses.Ticked.Count);
                AppText.SetLanguage("en");
                dialog.Losses.Toggle(0);
                dialog.AcceptChoice.PerformClick();
                return Task.CompletedTask;
            };
            await form.ShowProposal();
            Assert.Contains("The description in the file " + Path.GetFileName(ArchivePath) + " was replaced.", _dialogs.Messages.Single());
            Assert.Single(Backups(form));
            Assert.Equal(ProposalFixtures.ChangedPanel, Encoding.UTF8.GetString(ParameterArchive.Open(ArchivePath).Value.DescriptionBytes));
            Assert.Contains("description from an agent, not verified", form.SourceText);
        }));

        [WindowFact]
        public void EscLeavesItOpenAndRefusingChangesNothing() => WindowThread.Run(() => Run(async (form, agent) =>
        {
            var before = File.ReadAllBytes(ArchivePath);
            await ProposeValues(form, agent);
            _dialogs.OnFileProposal = dialog =>
            {
                var message = Message.Create(dialog.ActiveControl.Handle, 0x100, new IntPtr((int)Keys.Escape), IntPtr.Zero);
                dialog.ActiveControl.PreProcessMessage(ref message);
                Assert.Equal(DialogResult.Cancel, dialog.DialogResult);
                return Task.CompletedTask;
            };
            await form.ShowProposal();
            Assert.Equal("open", await GetState(agent));
            _dialogs.OnFileProposal = dialog =>
            {
                dialog.CancelChoice.PerformClick();
                return Task.CompletedTask;
            };
            await form.ShowProposal();
            Assert.Equal("refused", await GetState(agent));
            Assert.Equal((2, 0, 0), (_dialogs.FileProposalCount, _dialogs.Messages.Count, Backups(form).Length));
            Assert.Equal(before, File.ReadAllBytes(ArchivePath));
        }));

        [WindowTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void AFileChangedByAnotherProgramIsLeftAlone(bool isAfterwards) => WindowThread.Run(() => Run(async (form, agent) =>
        {
            await ProposeValues(form, agent);
            byte[] other = null;
            if (!isAfterwards)
                Change();
            _dialogs.OnFileProposal = dialog =>
            {
                Change();
                dialog.MissingBox.Checked = true;
                dialog.AcceptChoice.PerformClick();
                return Task.CompletedTask;
            };
            await form.ShowProposal();
            Assert.Equal(isAfterwards ? 1 : 0, _dialogs.FileProposalCount);
            Assert.StartsWith(isAfterwards ? "The file was not changed.\r\n" : "The open file, its changes or the connection", _dialogs.Messages.Single());
            Assert.Equal(isAfterwards ? "failed" : "cancelled", await GetState(agent));
            Assert.Equal(other, File.ReadAllBytes(ArchivePath));

            void Change()
            {
                Assert.True(ParameterArchive.Open(ArchivePath).Value.AddVersion(WorkspaceFixtures.Version(comment: "other"), true).Succeeded);
                other = File.ReadAllBytes(ArchivePath);
            }
        }));

        [WindowFact]
        public void NothingCanBeConfirmedAfterTheEnd() => WindowThread.Run(() => Run(async (form, agent) =>
        {
            await ProposeValues(form, agent);
            _dialogs.OnFileProposal = async dialog =>
            {
                dialog.MissingBox.Checked = true;
                Assert.True(dialog.AcceptChoice.Enabled);
                await Task.Run(() => agent.Call("withdraw_proposal", "{\"proposal\":1}"));
                await Wait(() => !dialog.AcceptChoice.Enabled);
                Assert.Equal(("The agent has taken the proposal back. Nothing was written.", "Close"), (dialog.TimeText, dialog.CancelChoice.Text));
                Assert.Null(dialog.Confirmation);
            };
            await form.ShowProposal();
            Assert.Empty(Backups(form));
        }));

        /// <summary>FR-036b.</summary>
        [WindowFact]
        public void ACreatedFileIsNamedInTheBar() => WindowThread.Run(() => Run(async (form, agent) =>
        {
            var answer = await Task.Run(() => agent.Call("create_file", ProposalFixtures.NameFile("New panel", ProposalFixtures.ChangedPanel)));
            Assert.True(answer.Error == null, answer.Text);
            await Wait(() => form.AgentBar.StateText.EndsWith("new files: 1, the last one is New panel.dpar", StringComparison.Ordinal));
        }));

        /// <summary>Compared with the description within the program, each time such a file is opened.</summary>
        [WindowTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void AfterOpeningTheMissingProtectionsAreNamed(bool isFromAgent) => WindowThread.Run(async () =>
        {
            var known = DescriptionCatalog.GetAll(Folder, typeof(MainForm).Assembly).Select(e => (Entry: e, Item: e.Description?.Items.FirstOrDefault(i => i.Flags.HasFlag(ItemFlags.Communication))))
                .First(e => e.Item != null).Entry;
            string yaml;
            using (var reader = new StreamReader(typeof(MainForm).Assembly.GetManifestResourceStream(typeof(MainForm).Assembly.GetManifestResourceNames().Single(n => n.EndsWith(known.Name, StringComparison.Ordinal)))))
                yaml = reader.ReadToEnd();
            yaml = Regex.Replace(yaml, @"(?m)^(\s*)verified: \w+", "$1verified: false" + (isFromAgent ? "\n$1agent: true" : "")).Replace("flags: [communication]", "flags: [volatile]");
            var description = DescriptionFixtures.ReadText(yaml);
            Assert.True(description.Value != null, string.Join("\n", description.Problems));
            var created = ParameterArchive.Create(ArchivePath, Encoding.UTF8.GetBytes(yaml),
                new ValueVersion(description.Value, ArchiveFixtures.Time, ValueOrigin.Manual, "1.0", new Dictionary<ItemKey, RawValue>()), true);
            Assert.True(created.Succeeded, string.Join("\n", created.Problems));
            using (var form = AppFixtures.CreateMain(Folder, _dialogs))
            {
                form.Show();
                await form.OpenFile(ArchivePath);
                Assert.Equal(isFromAgent, form.SourceText.Contains("description from an agent, not verified"));
                if (!isFromAgent)
                {
                    Assert.Empty(_dialogs.MissingProtections);
                    return;
                }

                var (file, losses) = _dialogs.MissingProtections.Single();
                Assert.Equal(Path.GetFileName(ArchivePath), file);
                Assert.Contains(losses, l => l.Part == ProtectionPart.CommunicationMark);
                using (var dialog = new MissingProtectionDialog(file, losses))
                    Assert.Contains("Mark “communication setting”: communication → –", dialog.Content);
            }
        });

        /// <summary>FR-036d: it has to be seen before every write.</summary>
        [WindowFact]
        public void EveryDialogBeforeAWriteNamesTheAgent() => WindowThread.Run(() =>
        {
            AppText.SetLanguage("en");
            using (var session = DriveFixtures.Open(DriveFixtures.Create(), description: ChangeFixtures.Changed(("verified: false", "verified: false\n  agent: true"))))
            {
                using (var dialog = new WritePlanDialog(ChangeFixtures.PlanRestore(session, ChangeFixtures.Backup(session))))
                    Assert.Contains(Note, dialog.HeadingText);
                using (var dialog = new ChangeValueDialog(ChangeFixtures.Plan(session, ("F1.01", 100))))
                    Assert.Contains(Note, dialog.QuestionText);
            }
        });

        [Fact]
        public void WhatIsNotVisibleIsNamed() => Assert.Equal(@"a\u202Eb c\u000Ad\uDB40\uDC41é😀", AgentText.ToLine("a\u202Eb\tc\nd\U000E0041é😀"));
    }
}
