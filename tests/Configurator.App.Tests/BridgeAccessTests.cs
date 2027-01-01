using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Agents;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Agents;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Bridging;
using Configurator.Core.Tests.Routing;
using Configurator.Core.Resources;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.App.Tests.AgentAccessTests;

namespace Configurator.App.Tests
{
    /// <summary>The choice between the direct connection and the one through the bridge (FR-008, FR-010, FR-016 of specs/008-mcp-server).</summary>
    [Collection(nameof(WindowTests))]
    public class BridgeAccessTests : TemporaryFolder
    {
        private const int Direct = 0;
        private const int Bridge = 1;

        private string SettingsPath => Path.Combine(Folder, ProgramSettings.FileName);
        private ProgramSettings LoadSettings() => ProgramSettings.Load(SettingsPath);

        private AgentAccessDialog CreateDialog(ProgramSettings settings)
        {
            AppText.SetLanguage("en");
            var workspace = new Workspace();
            var server = LocalAccess.CreateServer(workspace, settings.Agents);
            var dialog = AppFixtures.Place(new AgentAccessDialog(server, settings.Agents, () => new[] { AgentAccessSettings.ThisComputer }));
            dialog.ShowQuestion = question => DialogResult.OK;
            dialog.Disposed += (sender, e) =>
            {
                server.Dispose();
                workspace.Dispose();
            };
            dialog.Show();
            return dialog;
        }

        /// <summary>At a port that is known before.</summary>
        private static BridgeSettings CreateBridge()
        {
            var settings = LocalBridge.CreateSettings();
            (settings.OuterPort, settings.AgentPort) = (TestRouter.GetFreePort(), TestRouter.GetFreePort());
            return settings;
        }

        private static void Enter(AgentAccessDialog dialog, BridgeSettings bridge, RouterKey key = null)
        {
            dialog.KindList.SelectedIndex = Bridge;
            (dialog.BridgeHostField.Text, dialog.BridgePortField.Text, dialog.KeyField.Text) = ("127.0.0.1", bridge.OuterPort.ToString(), (key ?? bridge.Key).Text);
        }

        [WindowFact]
        public void OnlyTheFieldsOfTheChosenKindAreShownAndBothAreKept() => WindowThread.Run(() =>
        {
            Assert.Equal(new[] { Direct, Bridge }, new[] { (int)AgentConnectionKind.Direct, (int)AgentConnectionKind.Bridge });
            var key = RouterKey.Create();
            using (var dialog = CreateDialog(LoadSettings()))
            {
                Control[] direct = { dialog.AddressList, dialog.PortField, dialog.AgentSettingsButton, dialog.NewTokenButton };
                Control[] bridge = { dialog.BridgeHostField, dialog.BridgePortField, dialog.KeyField, dialog.RevealButton, dialog.KeepKeyField };
                void AssertShown(Control[] shown, Control[] hidden)
                {
                    Assert.All(shown, c => Assert.True(c.Visible));
                    Assert.All(hidden, c => Assert.False(c.Visible));
                }

                Assert.Equal(Direct, dialog.KindList.SelectedIndex);
                AssertShown(direct, bridge);
                dialog.PortField.Text = "50123";
                dialog.KindList.SelectedIndex = Bridge;
                AssertShown(bridge, direct);
                Assert.Equal(("", "47503", "", false), (dialog.BridgeHostField.Text, dialog.BridgePortField.Text, dialog.KeyField.Text, dialog.KeepKeyField.Checked));
                (dialog.BridgeHostField.Text, dialog.BridgePortField.Text, dialog.KeyField.Text) = (" bridge.example.org ", "50124", key.Text);
                dialog.KeepKeyField.Checked = true;
                dialog.KindList.SelectedIndex = Direct;
                AssertShown(direct, bridge);
                Assert.Equal("50123", dialog.PortField.Text);
                dialog.Close();
            }

            var settings = LoadSettings();
            Assert.Equal((AgentConnectionKind.Direct, 50123, "bridge.example.org", 50124, key.Text),
                (settings.Agents.Kind, settings.Agents.Port, settings.Agents.BridgeHost, settings.Agents.BridgePort, settings.Agents.BridgeKey.Text));
            settings.Agents.Kind = AgentConnectionKind.Bridge;
            using (var dialog = CreateDialog(settings))
            {
                Assert.Equal((Bridge, "bridge.example.org", "50124", key.Text, true),
                    (dialog.KindList.SelectedIndex, dialog.BridgeHostField.Text, dialog.BridgePortField.Text, dialog.KeyField.Text, dialog.KeepKeyField.Checked));
                // Another language changes nothing.
                AppText.SetLanguage("uk");
                Assert.Equal((Bridge, "Через міст"), (dialog.KindList.SelectedIndex, dialog.KindList.Text));
                AppText.SetLanguage("en");
            }
        });

        [WindowFact]
        public void TheKeyIsMaskedAndKeptOnlyIfWanted() => WindowThread.Run(() =>
        {
            var key = RouterKey.Create();
            var settings = LoadSettings();
            using (var dialog = CreateDialog(settings))
            {
                dialog.KindList.SelectedIndex = Bridge;
                dialog.KeyField.Text = key.Text;
                Assert.True(dialog.KeyField.UseSystemPasswordChar);
                dialog.RevealButton.PerformClick();
                Assert.Equal((false, "Hide"), (dialog.KeyField.UseSystemPasswordChar, dialog.RevealButton.Text));
                dialog.RevealButton.PerformClick();
                Assert.True(dialog.KeyField.UseSystemPasswordChar);
                dialog.Close();
            }

            Assert.DoesNotContain("agent-bridge-key", File.ReadAllText(SettingsPath));
            // While the program runs it need not be entered again, and it is masked again.
            using (var dialog = CreateDialog(settings))
            {
                Assert.Equal((key.Text, true, false), (dialog.KeyField.Text, dialog.KeyField.UseSystemPasswordChar, dialog.KeepKeyField.Checked));
                dialog.KeepKeyField.Checked = true;
                Assert.Equal(key.Text, LoadSettings().Agents.BridgeKey.Text);
                Assert.DoesNotContain(key.Text, File.ReadAllText(SettingsPath));
                dialog.KeepKeyField.Checked = false;
                Assert.Null(LoadSettings().Agents.BridgeKey);
            }
        });

        [WindowFact]
        public void WhatIsMissingOrWrongIsToldAndStartsNothing() => WindowThread.Run(() =>
        {
            using (var dialog = CreateDialog(LoadSettings()))
            {
                dialog.ShowQuestion = question => throw new InvalidOperationException();
                void AssertRefused(string text)
                {
                    dialog.StartButton.PerformClick();
                    Assert.Equal((text, "Access is off."), (dialog.HintText, dialog.StateText));
                }

                // A mistake in the fields that are not shown does not matter.
                dialog.PortField.Text = "x";
                dialog.KindList.SelectedIndex = Bridge;
                Assert.Equal("", dialog.HintText);
                AssertRefused("Enter the name or address of the computer with the bridge.");
                dialog.BridgeHostField.Text = "a b";
                Assert.StartsWith("This is not a name or address", dialog.HintText);
                AssertRefused(dialog.HintText);
                dialog.BridgeHostField.Text = "127.0.0.1";
                Assert.Equal("", dialog.HintText);
                dialog.BridgePortField.Text = "0";
                AssertRefused("A port is a number from 1 to 65535.");
                dialog.BridgePortField.Text = "47503";
                AssertRefused("Enter the key that the bridge shows.");
                dialog.KeyField.Text = RouterKey.Create().Text.Substring(1);
                Assert.StartsWith("There is a mistake in the key.", dialog.HintText);
                AssertRefused(dialog.HintText);
                dialog.KeyField.Text = RouterKey.Create().Text;
                Assert.Equal("", dialog.HintText);
            }
        });

        [WindowFact]
        public void TheWayThroughTheBridgeIsShown() => WindowThread.Run(async () =>
        {
            var bridge = CreateBridge();
            using (var dialog = CreateDialog(LoadSettings()))
            {
                Enter(dialog, bridge);
                dialog.StartButton.PerformClick();
                await Wait(() => dialog.StateText.StartsWith("The bridge does not answer.", StringComparison.Ordinal));
                Assert.EndsWith("It is called again.", dialog.StateText);
                Assert.Equal("Stop access", dialog.StartButton.Text);
                Assert.All(new Control[] { dialog.KindList, dialog.BridgeHostField, dialog.BridgePortField, dialog.KeyField, dialog.KeepKeyField, dialog.FolderButton },
                    c => Assert.False(c.Enabled));
                // Looking at the key is still possible, to compare it.
                Assert.True(dialog.RevealButton.Enabled);

                using (var host = LocalBridge.CreateHost(bridge))
                {
                    Assert.Null(await Task.Run(() => host.Start()));
                    await Wait(() => dialog.StateText == "Access is on. The bridge “Office” is connected, but no agent.");
                    Assert.Equal(Environment.MachineName, host.Status.ServerName);
                    using (var agent = await Task.Run(() => SimulatedMcpAgent.Create(bridge, "Claude Code")))
                    {
                        Assert.False((await Task.Run(() => agent.Call("get_program_info"))).IsError);
                        await Wait(() => dialog.StateText == "Access is on. Connected: Claude Code");
                    }
                }

                await Wait(() => dialog.StateText.EndsWith("It is called again.", StringComparison.Ordinal));
                dialog.StartButton.PerformClick();
                await Wait(() => dialog.StateText == "Access is off.");
                Assert.True(dialog.KeyField.Enabled);
            }
        });

        [WindowFact]
        public void AWrongKeyIsToldApart() => WindowThread.Run(async () =>
        {
            var bridge = CreateBridge();
            using (var host = LocalBridge.CreateHost(bridge))
            using (var dialog = CreateDialog(LoadSettings()))
            {
                Assert.Null(await Task.Run(() => host.Start()));
                Enter(dialog, bridge, RouterKey.Create());
                dialog.StartButton.PerformClick();
                await Wait(() => dialog.StateText.StartsWith("The bridge does not accept the key.", StringComparison.Ordinal));
                dialog.StartButton.PerformClick();
                await Wait(() => dialog.KeyField.Enabled);
                dialog.KeyField.Text = bridge.Key.Text;
                dialog.StartButton.PerformClick();
                await Wait(() => dialog.StateText == "Access is on. The bridge “Office” is connected, but no agent.");
            }
        });

        /// <summary>Each one in words of its own, in every language, and short enough for the place in the dialog, so that nothing moves.</summary>
        [WindowFact]
        public void EveryFailureHasItsOwnText() => WindowThread.Run(() =>
        {
            using (var dialog = CreateDialog(LoadSettings()))
            {
                foreach (var language in TextTables.Languages)
                {
                    AppText.SetLanguage(language);
                    var height = dialog.StateLabel.MinimumSize.Height;
                    var texts = Enum.GetValues(typeof(AccessFailureKind)).Cast<AccessFailureKind>().Select(k => AppText.Get(k)).ToList();
                    Assert.Equal(texts.Count, new HashSet<string>(texts).Count);
                    Assert.All(texts, t =>
                    {
                        dialog.StateLabel.Text = AppText.Format("AgentAccess_CallsAgain", t);
                        Assert.True(dialog.StateLabel.Height == height, language + ": " + dialog.StateLabel.Text);
                    });
                }

                AppText.SetLanguage("en");
            }
        });

        [WindowFact]
        public void TheBarWarnsWhileTheBridgeIsNotConnected() => WindowThread.Run(async () =>
        {
            var bridge = CreateBridge();
            using (var host = LocalBridge.CreateHost(bridge))
            using (var form = AppFixtures.CreateMain(Folder, new TestDialogs()))
            {
                form.Show();
                var settings = form.Settings.Agents;
                (settings.Kind, settings.BridgeHost, settings.BridgePort, settings.BridgeKey) = (AgentConnectionKind.Bridge, "127.0.0.1", bridge.OuterPort, bridge.Key);
                form.Agents.Start();
                await Wait(() => form.AgentBar.Visible && form.AgentBar.StateText == "Agents: no connection to the bridge, calling again …");
                Assert.True(form.AgentBar.IsWarning);
                Assert.Equal("Agent access – Configurator", form.Text);
                Assert.Null(await Task.Run(() => host.Start()));
                await Wait(() => form.AgentBar.StateText == "Agents: waiting");
                Assert.False(form.AgentBar.IsWarning);
                form.Close();
                // The bridge learns it at once.
                await Wait(() => host.Status.State == BridgeState.Waiting);
            }
        });
    }
}
