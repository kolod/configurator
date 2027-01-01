using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Forms;
using Configurator.Core.Agents;
using Configurator.Core.Communication;
using Configurator.Core.Tests.Agents;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Bridging;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Routing;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.App.Tests
{
    /// <summary>The access of agents in the window: dialog, bar, menu and title (contracts/screens.md of specs/008-mcp-server).</summary>
    [Collection(nameof(WindowTests))]
    public class AgentAccessTests : TemporaryFolder
    {
        private readonly SimulatedDevice _device = DriveFixtures.Create();
        private readonly TestDialogs _dialogs = new TestDialogs
        {
            OnChoose = entries => OnlineFixtures.Describe(OnlineFixtures.DriveYaml),
            OnConnect = proposal => OnlineFixtures.Direct(proposal.Description)
        };

        private MainForm Create()
        {
            var form = AppFixtures.CreateMain(Folder, _dialogs, workspace: OnlineFixtures.Create(_device, true));
            form.Settings.Agents.Port = TestRouter.GetFreePort();
            form.Show();
            return form;
        }

        internal static async Task Wait(Func<bool> condition)
        {
            for (var watch = Stopwatch.StartNew(); watch.Elapsed < TimeSpan.FromSeconds(15) && !condition();)
                await Task.Delay(10);
            Assert.True(condition());
        }

        /// <summary>Without the dialog.</summary>
        internal static async Task Start(MainForm form, AgentFunctions functions = AgentFunctions.All)
        {
            form.Settings.Agents.Port = TestRouter.GetFreePort();
            form.Agents.SetFunctions(functions);
            form.Agents.Start();
            await Wait(() => form.Agents.Status.State == AccessState.Waiting && form.AgentBar.Visible);
        }

        /// <summary>The agent waits for answers, so it is used outside the thread of the window.</summary>
        internal static Task<SimulatedMcpAgent> CreateAgent(MainForm form, string name = "Test agent") => CreateAgent(form.Settings.Agents, name);

        internal static Task<SimulatedMcpAgent> CreateAgent(AgentAccessSettings settings, string name = "Test agent")
        {
            var (address, token, certificate) = (new Uri(Core.Bridging.AgentSettings.GetAddress(settings)), settings.Token.Text, File.ReadAllText(settings.CertificatePath));
            return Task.Run(() =>
            {
                var agent = new SimulatedMcpAgent(() => new SimulatedAgent(address, token, SimulatedAgent.FromPem(certificate)));
                agent.Initialize(name);
                return agent;
            });
        }

        /// <summary>The arguments for reading many parameters, so that something is left to be cancelled.</summary>
        private static string GetNumbers(MainForm form) => "{\"numbers\":[" +
            string.Join(",", form.Workspace.Description.Items.Where(i => i.Access != Core.Descriptions.Access.Write).Take(40).Select(i => "\"" + i.Key + "\"")) + "]}";

        private static ToolStripMenuItem Item(MainForm form, string name) =>
            form.MainMenuStrip.Items.Cast<ToolStripMenuItem>().SelectMany(m => m.DropDownItems.OfType<ToolStripMenuItem>()).Single(i => i.Name == name);

        private static bool IsPortOpen(int port)
        {
            using (var client = new TcpClient())
            {
                try
                {
                    client.Connect(IPAddress.Loopback, port);
                    return true;
                }
                catch (SocketException)
                {
                    return false;
                }
            }
        }

        private AgentAccessDialog CreateDialog(ProgramSettings settings, params string[] addresses)
        {
            settings.Agents.Port = TestRouter.GetFreePort();
            var server = new AgentServer(new Workspace(), settings.Agents, () => new DescriptionEntry[0], "1.0");
            var dialog = AppFixtures.Place(new AgentAccessDialog(server, settings.Agents, () => new[] { AgentAccessSettings.ThisComputer }.Concat(addresses).ToList()));
            dialog.Disposed += (sender, e) => server.Dispose();
            dialog.Show();
            return dialog;
        }

        private ProgramSettings LoadSettings() => ProgramSettings.Load(Path.Combine(Folder, ProgramSettings.FileName));

        /// <summary>FR-001, FR-006, FR-048.</summary>
        [WindowFact]
        public void AccessBeginsOnlyAfterTheNoticeAndEndsWithTheProgram() => WindowThread.Run(async () =>
        {
            int port;
            using (var form = Create())
            {
                port = form.Settings.Agents.Port;
                Assert.False(form.AgentBar.Visible);
                Assert.Equal("Configurator", form.Text);
                Assert.False(Item(form, "Menu_StopAgents").Enabled);
                Assert.False(Item(form, "Menu_AgentLog").Enabled);

                var questions = new List<string>();
                var answer = DialogResult.Cancel;
                _dialogs.OnAgentAccess = async dialog =>
                {
                    dialog.ShowQuestion = question =>
                    {
                        questions.Add(question.QuestionText);
                        Assert.Same(question.CancelButton, question.ActiveControl);
                        return answer;
                    };
                    Assert.Equal("Access is off.", dialog.StateText);
                    dialog.StartButton.PerformClick();
                    Assert.Equal("Access is off.", dialog.StateText);
                    answer = DialogResult.OK;
                    dialog.StartButton.PerformClick();
                    await Wait(() => dialog.StateText == "Access is on. No agent is connected.");
                    // The connection cannot be changed now, but the functions can.
                    Assert.False(dialog.AddressList.Enabled || dialog.PortField.Enabled || dialog.FolderButton.Enabled || dialog.LogFolderButton.Enabled);
                    Assert.All(dialog.FunctionChoices, b => Assert.True(b.Enabled));
                    Assert.Equal("Stop access", dialog.StartButton.Text);
                };
                Item(form, "Menu_AgentAccess").PerformClick();
                Assert.Equal(2, questions.Count);
                Assert.Contains("language model", questions[0]);

                await Wait(() => form.AgentBar.Visible);
                Assert.Equal("Agents: waiting", form.AgentBar.StateText);
                Assert.Equal("Agent access – Configurator", form.Text);
                Assert.True(IsPortOpen(port));

                // It cannot be selected, so "PerformClick" would do nothing; this is what a mouse or a screen reader does.
                form.AgentBar.StopButton.AccessibilityObject.DoDefaultAction();
                await Wait(() => !form.AgentBar.Visible);
                Assert.Equal("Configurator", form.Text);
                await Wait(() => !IsPortOpen(port));

                // The notice is not repeated.
                _dialogs.OnAgentAccess = async dialog =>
                {
                    dialog.ShowQuestion = question => throw new InvalidOperationException();
                    dialog.StartButton.PerformClick();
                    await Wait(() => dialog.StateText == "Access is on. No agent is connected.");
                };
                Item(form, "Menu_AgentAccess").PerformClick();
                await Wait(() => Item(form, "Menu_StopAgents").Enabled);
                form.Close();
            }

            await Wait(() => !IsPortOpen(port));
            using (var form = AppFixtures.CreateMain(Folder, _dialogs, workspace: OnlineFixtures.Create(_device, true)))
            {
                form.Show();
                Assert.Equal(port, form.Settings.Agents.Port);
                Assert.Equal(AccessState.Off, form.Agents.Status.State);
                Assert.False(form.AgentBar.Visible);
                Assert.False(IsPortOpen(port));
            }
        });

        /// <summary>FR-002, FR-005: each function by itself, at once, and kept.</summary>
        [WindowFact]
        public void EachFunctionIsPermittedByItself() => WindowThread.Run(async () =>
        {
            var names = new[] { "interfaces", "files", "search", "read", "write", "change-files" };
            var settings = LoadSettings();
            using (var dialog = CreateDialog(settings))
            {
                dialog.ShowQuestion = question => DialogResult.OK;
                Assert.All(dialog.FunctionChoices, b => Assert.False(b.Checked));
                dialog.StartButton.PerformClick();
                await Wait(() => dialog.StateText == "Access is on. No agent is connected.");
                using (var form = new Form())
                using (var agent = await Task.Run(() =>
                {
                    var result = new SimulatedMcpAgent(() => new SimulatedAgent(new Uri(Core.Bridging.AgentSettings.GetAddress(settings.Agents)), settings.Agents.Token.Text,
                        SimulatedAgent.FromPem(File.ReadAllText(settings.Agents.CertificatePath))));
                    result.Initialize();
                    return result;
                }))
                {
                    for (var i = 0; i < names.Length; i++)
                    {
                        dialog.FunctionChoices[i].Checked = true;
                        Assert.Equal(new[] { names[i] }, (await Task.Run(() => agent.Call("get_program_info"))).Texts("permitted"));
                        Assert.Equal((AgentFunctions)(1 << i), LoadSettings().Agents.Functions);
                        dialog.FunctionChoices[i].Checked = false;
                    }

                    await Wait(() => dialog.StateText == "Access is on. Connected: Test agent");
                }

                Assert.Contains("confirmed here", dialog.FunctionChoices[4].Text);
                Assert.Contains("confirmed here", dialog.FunctionChoices[5].Text);
            }
        });

        /// <summary>FR-009.</summary>
        [WindowFact]
        public void AnotherAddressIsTakenOnlyAfterAQuestion() => WindowThread.Run(() =>
        {
            var settings = LoadSettings();
            using (var dialog = CreateDialog(settings, "192.168.1.35"))
            {
                var answer = DialogResult.Cancel;
                var questions = new List<string>();
                dialog.ShowQuestion = question =>
                {
                    questions.Add(question.QuestionText);
                    return answer;
                };
                Assert.Equal(new[] { "This computer only", "192.168.1.35" }, dialog.AddressList.Items.Cast<string>());
                dialog.AddressList.SelectedIndex = 1;
                Assert.Equal(0, dialog.AddressList.SelectedIndex);
                Assert.Equal("127.0.0.1", settings.Agents.AddressText);
                answer = DialogResult.OK;
                dialog.AddressList.SelectedIndex = 1;
                Assert.Equal("192.168.1.35", settings.Agents.AddressText);
                // The way back needs no question.
                dialog.AddressList.SelectedIndex = 0;
                Assert.Equal("127.0.0.1", settings.Agents.AddressText);
                Assert.Equal(2, questions.Count);
                Assert.All(questions, q => Assert.Contains("192.168.1.35", q));
            }
        });

        [WindowFact]
        public void AWrongPortStartsNothing() => WindowThread.Run(() =>
        {
            var settings = LoadSettings();
            using (var dialog = CreateDialog(settings))
            {
                dialog.ShowQuestion = question => throw new InvalidOperationException();
                dialog.ShowAgentSettings = form => throw new InvalidOperationException();
                foreach (var text in new[] { "", "0", "65536", "x" })
                {
                    dialog.PortField.Text = text;
                    Assert.Equal("A port is a number from 1 to 65535.", dialog.HintText);
                    dialog.StartButton.PerformClick();
                    dialog.AgentSettingsButton.PerformClick();
                    Assert.Equal("Access is off.", dialog.StateText);
                }

                dialog.PortField.Text = "50123";
                Assert.Equal("", dialog.HintText);
                Assert.Equal(50123, settings.Agents.Port);
            }
        });

        [WindowFact]
        public void APortThatIsInUseIsTold() => WindowThread.Run(async () =>
        {
            var settings = LoadSettings();
            using (var dialog = CreateDialog(settings))
            {
                var other = new TcpListener(IPAddress.Loopback, settings.Agents.Port) { ExclusiveAddressUse = true };
                other.Start();
                try
                {
                    dialog.ShowQuestion = question => DialogResult.OK;
                    dialog.StartButton.PerformClick();
                    await Wait(() => dialog.StateText.StartsWith("The port is used by another program", StringComparison.Ordinal));
                    Assert.True(dialog.PortField.Enabled);
                }
                finally
                {
                    other.Stop();
                }

                dialog.StartButton.PerformClick();
                await Wait(() => dialog.StateText == "Access is on. No agent is connected.");
            }
        });

        /// <summary>FR-013, FR-014.</summary>
        [WindowFact]
        public void ANewTokenEndsTheConnectionOfAnAgentAfterAQuestion() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                await Start(form);
                var former = form.Settings.Agents.Token.Text;
                using (var agent = await CreateAgent(form))
                {
                    await Wait(() => form.AgentBar.StateText == "Agents: Test agent");
                    _dialogs.OnAgentAccess = dialog =>
                    {
                        dialog.ShowQuestion = question => DialogResult.Cancel;
                        dialog.NewTokenButton.PerformClick();
                        Assert.Equal(former, form.Settings.Agents.Token.Text);
                        dialog.ShowQuestion = question => DialogResult.OK;
                        dialog.NewTokenButton.PerformClick();
                        Assert.NotEqual(former, form.Settings.Agents.Token.Text);
                        Assert.Contains("new token", dialog.HintText);

                        // Without a session of an agent there is nothing to ask.
                        dialog.ShowQuestion = question => throw new InvalidOperationException();
                        dialog.NewTokenButton.PerformClick();

                        var shown = 0;
                        dialog.ShowAgentSettings = settings =>
                        {
                            AppFixtures.Place(settings).Show();
                            Assert.DoesNotContain(form.Settings.Agents.Token.Text, settings.ServerField.Text);
                            settings.ShowButton.PerformClick();
                            Assert.Contains(form.Settings.Agents.Token.Text, settings.ServerField.Text);
                            shown++;
                        };
                        dialog.AgentSettingsButton.PerformClick();
                        Assert.Equal(1, shown);
                        return Task.CompletedTask;
                    };
                    Item(form, "Menu_AgentAccess").PerformClick();
                    await Assert.ThrowsAnyAsync<Exception>(() => Task.Run(() => agent.Call("get_program_info")));
                }

                using (var agent = await CreateAgent(form))
                    Assert.False((await Task.Run(() => agent.Call("get_program_info"))).IsError);
            }
        });

        /// <summary>FR-036b.</summary>
        [WindowFact]
        public void TheFolderOfTheDescriptionsCannotBeChosen() => WindowThread.Run(() =>
        {
            var settings = LoadSettings();
            using (var dialog = CreateDialog(settings))
            {
                var usual = settings.Agents.Folder;
                foreach (var path in new[] { Path.Combine(Folder, "devices"), Path.Combine(Folder, "devices", "x"), Folder })
                {
                    dialog.ChoosePath = present => path;
                    dialog.FolderButton.PerformClick();
                    Assert.Contains(path, dialog.HintText);
                    Assert.Equal(usual, settings.Agents.Folder);
                    Assert.Equal(usual, dialog.FolderField.Text);
                }

                var other = Path.Combine(Folder, "other");
                dialog.ChoosePath = present => other;
                dialog.FolderButton.PerformClick();
                dialog.LogFolderButton.PerformClick();
                Assert.Equal("", dialog.HintText);
                Assert.Equal((other, other), (dialog.FolderField.Text, dialog.LogFolderField.Text));
                dialog.ChoosePath = present => null;
                dialog.FolderButton.PerformClick();
                Assert.Equal((other, other), (LoadSettings().Agents.Folder, LoadSettings().Agents.LogFolder));
            }
        });

        /// <summary>FR-046, SC-009: what an agent does is seen within 0.2 s, takes no focus and does not hold the window up.</summary>
        [WindowFact]
        public void TheBarFollowsTheAgentWithoutTakingTheFocus() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                await form.Connect();
                await Wait(() => !form.Workspace.IsBusy);
                form.ActiveControl = form.SearchBox;
                await Start(form);
                Assert.Same(form.SearchBox, form.ActiveControl);
                Assert.DoesNotContain(form.AgentBar.Controls.Cast<Control>(), c => c.TabStop && c.CanSelect);
                using (var agent = await CreateAgent(form))
                {
                    var goOn = new ManualResetEventSlim();
                    var begun = new Stopwatch();
                    _device.OnRequest = number =>
                    {
                        begun.Start();
                        Assert.True(goOn.Wait(TimeSpan.FromSeconds(30)));
                    };
                    var reading = Task.Run(() => agent.Call("read_parameters", "{\"numbers\":[\"F0.07\"]}"));
                    // The values that are visible are read as well, and then nothing is told about an agent.
                    while (!form.AgentBar.StateText.StartsWith("Test agent: reading", StringComparison.Ordinal))
                    {
                        Assert.True(begun.Elapsed < TimeSpan.FromSeconds(10));
                        await Task.Delay(1);
                    }

                    Assert.True(begun.Elapsed < TimeSpan.FromSeconds(0.2), begun.Elapsed.ToString());
                    Assert.Same(form.SearchBox, form.ActiveControl);
                    _device.OnRequest = number => { };
                    goOn.Set();
                    Assert.False((await reading).IsError);
                    await Wait(() => form.AgentBar.StateText == "Agents: Test agent");
                }

                Item(form, "Menu_AgentLog").PerformClick();
                form.MainMenuStrip.Items.Cast<ToolStripMenuItem>().Single(i => i.Name == "Menu_Agents").ShowDropDown();
                Item(form, "Menu_AgentLog").PerformClick();
                Assert.StartsWith(form.Settings.Agents.LogFolder, _dialogs.ShownLog);
                using (var dialog = new AgentLogDialog(_dialogs.ShownLog))
                {
                    Assert.Contains(_dialogs.ShownLog, dialog.Heading);
                    Assert.Contains("read_parameters", dialog.Content);
                }
            }
        });

        /// <summary>FR-021: a command of the person stays enabled, ends the reading of an agent, and then begins.</summary>
        [WindowFact]
        public void ACommandOfThePersonComesFirst() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                await form.Connect();
                await Wait(() => !form.Workspace.IsBusy);
                await Start(form);
                using (var agent = await CreateAgent(form))
                {
                    var all = GetNumbers(form);
                    var goOn = new ManualResetEventSlim();
                    _device.OnRequest = number => Assert.True(goOn.Wait(TimeSpan.FromSeconds(30)));
                    var reading = Task.Run(() => agent.Call("read_parameters", all));
                    await Wait(() => form.Workspace.Operation == WorkspaceOperation.Reading);
                    Assert.Contains("An agent is reading", form.OperationText);
                    Assert.True(form.CancelOperation.Visible && form.CancelOperation.Enabled);
                    foreach (var name in new[] { "Menu_Open", "Menu_ReadAgain", "Menu_Load", "Menu_Disconnect" })
                        Assert.True(Item(form, name).Enabled, name);

                    var wasReserved = false;
                    _dialogs.SaveFile = ArchivePath;
                    _dialogs.OnSave = (offer, start) =>
                    {
                        wasReserved = form.Workspace.IsReserved;
                        return null;
                    };
                    var loading = form.Load();
                    Assert.False(loading.IsCompleted);
                    // A second command meanwhile does nothing.
                    var second = form.Load();
                    Assert.True(second.IsCompleted && !second.Result);
                    Assert.True(form.Workspace.IsReserved);
                    _device.OnRequest = number => { };
                    goOn.Set();
                    Assert.Equal("cancelled", (await reading).Error);
                    await loading;
                    Assert.True(wasReserved);
                    Assert.False(form.Workspace.IsReserved);
                    Assert.NotNull(form.Workspace.Loaded);
                    Assert.Empty(_dialogs.Messages);
                }

                _dialogs.Unsaved = DialogResult.No;
            }
        });

        [WindowFact]
        public void AMenuCommandWaitsForTheAgentToo() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                await form.Connect();
                await Wait(() => !form.Workspace.IsBusy);
                await Start(form);
                using (var agent = await CreateAgent(form))
                {
                    var all = GetNumbers(form);
                    var goOn = new ManualResetEventSlim();
                    _device.OnRequest = number => Assert.True(goOn.Wait(TimeSpan.FromSeconds(30)));
                    var reading = Task.Run(() => agent.Call("read_parameters", all));
                    await Wait(() => form.Workspace.Operation == WorkspaceOperation.Reading);
                    Item(form, "Menu_ReadAgain").PerformClick();
                    _device.OnRequest = number => { };
                    goOn.Set();
                    Assert.Equal("cancelled", (await reading).Error);
                    await Wait(() => !form.Workspace.IsReserved && !form.Workspace.IsBusy);
                    Assert.Empty(_dialogs.Messages);
                }
            }
        });

        /// <summary>FR-007: closing needs no question because of an agent.</summary>
        [WindowFact]
        public void ClosingEndsTheAccess() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                await form.Connect();
                await Wait(() => !form.Workspace.IsBusy);
                await Start(form);
                var port = form.Settings.Agents.Port;
                using (var agent = await CreateAgent(form))
                {
                    var all = GetNumbers(form);
                    _device.OnRequest = number => Thread.Sleep(50);
                    var reading = Task.Run(() => agent.Call("read_parameters", all));
                    await Wait(() => form.Workspace.Operation == WorkspaceOperation.Reading);
                    form.Close();
                    await Wait(() => form.IsDisposed);
                    await Task.WhenAny(reading);
                    _ = reading.Exception;
                    Assert.True(reading.IsFaulted || reading.Result.IsError);
                }

                await Wait(() => !IsPortOpen(port));
                Assert.Equal(0, _device.OpenPorts);
            }
        });
    }
}
