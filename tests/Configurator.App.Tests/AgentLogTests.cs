using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Forms;
using Configurator.Core.Agents;
using Configurator.Core.Tests.Archives;
using Xunit;
using static Configurator.App.Tests.AgentAccessTests;

namespace Configurator.App.Tests
{
    /// <summary>The log of the agents in the window (FR-043, FR-044, contracts/screens.md of specs/008-mcp-server).</summary>
    [Collection(nameof(WindowTests))]
    public class AgentLogTests : TemporaryFolder
    {
        private const string Warning = "The log cannot be written.";
        private readonly TestDialogs _dialogs = new TestDialogs();

        private MainForm Create()
        {
            var form = AppFixtures.CreateMain(Folder, _dialogs);
            form.Show();
            return form;
        }

        /// <summary>The command, as it is when the menu is open.</summary>
        private static ToolStripMenuItem OpenMenu(MainForm form)
        {
            var menu = form.MainMenuStrip.Items.Cast<ToolStripMenuItem>().Single(i => i.Name == "Menu_Agents");
            menu.ShowDropDown();
            menu.HideDropDown();
            return menu.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Name == "Menu_AgentLog");
        }

        private static string[] ReadShown(string path)
        {
            using (var dialog = new AgentLogDialog(path))
            {
                Assert.Contains(path, dialog.Heading);
                return dialog.Content.Split(new[] { Environment.NewLine }, StringSplitOptions.None);
            }
        }

        [WindowFact]
        public void TheLogCanBeShownWhileItIsWrittenAndAfterwards() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                var item = OpenMenu(form);
                Assert.False(item.Enabled);
                Assert.NotEqual("", item.ToolTipText);

                await Start(form);
                Assert.True(OpenMenu(form).Enabled);
                item.PerformClick();
                // The newest comes first.
                Assert.Equal(new[] { "\"kind\":\"access\"", "\"kind\":\"start\"" }, ReadShown(_dialogs.ShownLog).Select(l => l.Split(',')[1]));
                using (var agent = await CreateAgent(form, "Agent 7"))
                    Assert.False((await Task.Run(() => agent.Call("get_program_info"))).IsError);
                Assert.Equal(new[] { "result", "request", "session", "access", "start" }, ReadShown(_dialogs.ShownLog).Select(l => l.Split('"')[7]));

                form.Agents.Stop();
                await Wait(() => ReadShown(_dialogs.ShownLog)[0].Contains("\"state\":\"off\""));
                Assert.True(OpenMenu(form).Enabled);
                Assert.Empty(_dialogs.Messages);
            }
        });

        /// <summary>The program can be ended at once, and nothing is missing.</summary>
        [WindowFact]
        public void ClosingTheWindowCompletesTheLog() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                await Start(form);
                form.Close();
                var line = ReadShown(Core.Agents.AgentLog.GetNewest(form.Settings.Agents.LogFolder))[0];
                Assert.Contains("\"state\":\"off\",\"cause\":\"program\"", line);
            }
        });

        [WindowFact]
        public void TheBarAndTheDialogWarnWhileTheLogCannotBeWritten() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                File.WriteAllText(form.Settings.Agents.LogFolder, "a file");
                await Start(form);
                // Also before an agent comes.
                await Wait(() => form.AgentBar.StateText == "Agents: waiting · " + Warning);
                Assert.True(form.AgentBar.IsWarning);
                Assert.NotEqual(System.Drawing.SystemColors.Control, form.AgentBar.BackColor);
                using (var dialog = AppFixtures.Place(new AgentAccessDialog(form.Agents, form.Settings.Agents, () => new[] { AgentAccessSettings.ThisComputer })))
                {
                    dialog.Show();
                    Assert.Equal("Access is on. No agent is connected. " + Warning, dialog.StateText);
                    using (var agent = await CreateAgent(form))
                    {
                        // Reading goes on.
                        Assert.False((await Task.Run(() => agent.Call("get_program_info"))).IsError);
                        Assert.True(form.AgentBar.IsWarning);
                        File.Delete(form.Settings.Agents.LogFolder);
                        Assert.False((await Task.Run(() => agent.Call("get_program_info"))).IsError);
                        await Wait(() => !form.AgentBar.IsWarning);
                        Assert.Equal("Agents: Test agent", form.AgentBar.StateText);
                        await Wait(() => dialog.StateText == "Access is on. Connected: Test agent");
                    }
                }
            }
        });

        [WindowFact]
        public void AnotherFolderIsUsedFromTheNextStart() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                await Start(form);
                form.Agents.Stop();
                var former = form.Settings.Agents.LogFolder;
                var other = Path.Combine(Folder, "інша тека");
                using (var dialog = AppFixtures.Place(new AgentAccessDialog(form.Agents, form.Settings.Agents, () => new[] { AgentAccessSettings.ThisComputer })))
                {
                    dialog.Show();
                    dialog.ChoosePath = present =>
                    {
                        Assert.Equal(former, present);
                        return other;
                    };
                    dialog.LogFolderButton.PerformClick();
                    Assert.Equal(other, dialog.LogFolderField.Text);
                }

                Assert.False(OpenMenu(form).Enabled);
                await Start(form);
                Assert.True(OpenMenu(form).Enabled);
                OpenMenu(form).PerformClick();
                Assert.Equal(other, Path.GetDirectoryName(_dialogs.ShownLog));
                Assert.Equal(2, ReadShown(_dialogs.ShownLog).Length);
                await Wait(() => ReadShown(Core.Agents.AgentLog.GetNewest(former))[0].Contains("\"state\":\"off\""));
            }
        });

        [WindowFact]
        public void ALogThatHasGoneIsTold() => WindowThread.Run(() =>
        {
            var path = Path.Combine(Folder, "agent-2026-12-31-001.jsonl");
            using (var dialog = new AgentLogDialog(path))
            {
                Assert.Contains(path, dialog.Heading);
                Assert.Contains("cannot be read", dialog.Heading);
                Assert.Equal("", dialog.Content);
            }
        });
    }
}
