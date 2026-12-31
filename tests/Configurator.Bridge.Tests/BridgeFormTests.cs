using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Localization;
using Configurator.App.Tests;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Bridging;
using Configurator.Core.Tests.Routing;
using Configurator.Router;
using Xunit;

namespace Configurator.Bridge.Tests
{
    /// <summary>"Window" in contracts/bridge-program.md. Nothing here waits on an address that others can reach.</summary>
    [Collection(nameof(AppText))]
    public class BridgeFormTests : TemporaryFolder
    {
        private const string Request = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":\"confidential\"}";
        private static readonly IPAddress Lan = IPAddress.Parse("192.168.1.20");

        /// <summary>The questions that were asked, and the answer.</summary>
        private readonly List<string> _questions = new List<string>();

        private readonly List<string> _copied = new List<string>();
        private readonly int _port = TestRouter.GetFreePort();
        private readonly int _agentPort = TestRouter.GetFreePort();
        private readonly List<string> _addresses = new List<string> { "192.168.1.20", "10.8.0.3" };
        private TimeSpan _agentPresence = TimeSpan.FromSeconds(30);
        private DialogResult _answer = DialogResult.Cancel;
        private bool _isClipboardFree = true;
        private int _created;

        /// <summary>Null without any.</summary>
        private SimulatedInternetRouter _router;

        public BridgeFormTests() => AppText.SetLanguage("en");

        private string SettingsPath => Path.Combine(Folder, BridgeSettings.FileName);

        /// <param name="hasFreePorts">Instead of the usual ones.</param>
        private BridgeForm Create(bool hasFreePorts = true)
        {
            var form = new BridgeForm(BridgeSettings.Load(SettingsPath), () => _addresses.ToList(), () => new[] { IPAddress.Loopback, Lan }, settings =>
            {
                _created++;
                return LocalBridge.CreateHost(settings, _agentPresence, _router);
            }) { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-10000, -10000), ShowQuestion = Answer, SetClipboard = Copy };
            form.Show();
            if (hasFreePorts)
                (form.PortField.Text, form.AgentPortField.Text) = (_port.ToString(), _agentPort.ToString());
            return form;
        }

        private bool Copy(string text)
        {
            if (_isClipboardFree)
                _copied.Add(text);
            return _isClipboardFree;
        }

        private static void Show(Form dialog)
        {
            dialog.StartPosition = FormStartPosition.Manual;
            dialog.Location = new Point(-10000, -10000);
            dialog.Show();
        }

        private DialogResult Answer(QuestionForm dialog)
        {
            Show(dialog);
            Assert.Same(dialog.CancelButton, dialog.AcceptButton);
            Assert.Same(dialog.CancelButton, dialog.ActiveControl);
            Assert.Equal(DialogResult.Cancel, dialog.CancelButton.DialogResult);
            _questions.Add(dialog.QuestionText + " " + dialog.Accept.Text);
            return _answer;
        }

        private static async Task Wait(Func<bool> condition)
        {
            for (var i = 0; i < 2000 && !condition(); i++)
                await Task.Delay(10);
            Assert.True(condition());
        }

        private static async Task Start(BridgeForm form)
        {
            Assert.True(form.StartButton.Enabled, form.HintText);
            form.StartButton.PerformClick();
            await Wait(() => form.StartButton.Text == "Stop" || form.StartButton.Enabled);
        }

        private static async Task Stop(BridgeForm form)
        {
            form.StartButton.PerformClick();
            await Wait(() => form.StartButton.Text == "Start");
        }

        private static RouterKey GetKey(BridgeForm form) => RouterKey.TryParse(form.KeyField.Text, out var key) ? key : null;

        /// <summary>With the key that the window shows.</summary>
        private Task<SimulatedServer> Call(BridgeForm form, Action<SimulatedCall> handle = null)
        {
            var key = GetKey(form);
            return LocalBridge.Run(() => new SimulatedServer(_port, key, handle));
        }

        /// <summary>With the settings that are in the file.</summary>
        private Task<SimulatedAgent> Connect(string token = null)
        {
            var settings = BridgeSettings.Load(SettingsPath);
            var certificate = SimulatedAgent.FromPem(File.ReadAllText(settings.CertificatePath));
            return LocalBridge.Run(() => new SimulatedAgent(new Uri($"https://127.0.0.1:{_agentPort}/mcp"), token ?? settings.Token.Text, certificate));
        }

        private static bool IsOpen(int port) => System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(l => l.Port == port);

        /// <summary>Acceptance scenario 1 of user story 1.</summary>
        [WindowFact]
        public void NothingIsOpenAtTheStart() => WindowThread.Run(() =>
        {
            using (var form = Create(false))
            {
                // Only now does the window learn that it is shown, and could begin something by itself.
                Application.DoEvents();
                Assert.Equal("Configurator MCP bridge", form.Text);
                Assert.Equal(("47503", "47504"), (form.PortField.Text, form.AgentPortField.Text));
                Assert.Equal(new[] { "192.168.1.20", "10.8.0.3" }, form.AddressList.Items.Cast<string>());
                Assert.Equal(("192.168.1.20", "This computer only"), (form.AddressList.Text, form.AgentAddressList.Text));
                Assert.Equal(("Not started", "Not connected", "Requests: 0 · Answers: 0 · Failures: 0 · Last: –"), (form.StateText, form.AgentStateText, form.CountsText));
                Assert.StartsWith("Nothing is open yet. “Start” opens both ports;", form.HintText);
                Assert.Contains("Windows firewall", form.HintText);
                Assert.Equal((0, "Start", true), (_created, form.StartButton.Text, form.StartButton.Enabled));

                // The new key and the new token are ready, and kept.
                var settings = BridgeSettings.Load(SettingsPath);
                Assert.NotNull(settings.Token);
                Assert.Equal(form.KeyField.Text, settings.Key.Text);
            }
        });

        [WindowFact]
        public void StartNeedsTwoPorts() => WindowThread.Run(() =>
        {
            using (var form = Create())
            {
                foreach (var field in new[] { form.PortField, form.AgentPortField })
                {
                    var right = field.Text;
                    foreach (var port in new[] { "", "0", "65536", "x" })
                    {
                        field.Text = port;
                        Expect("A port is a number from 1 to 65535.");
                    }

                    field.Text = (field == form.PortField ? form.AgentPortField : form.PortField).Text;
                    Expect("The MCP server and the agent need different ports.");
                    field.Text = right;
                    Assert.True(form.StartButton.Enabled && form.AgentSettingsButton.Enabled);
                }

                void Expect(string hint)
                {
                    Assert.False(form.StartButton.Enabled || form.AgentSettingsButton.Enabled);
                    Assert.Equal(hint, form.HintText);
                }
            }

            Assert.Equal(0, _created);
        });

        /// <summary>Acceptance scenarios 1 and 2 of user story 4.</summary>
        [WindowFact]
        public void ShowsWhatHappens() => WindowThread.Run(async () =>
        {
            _agentPresence = TimeSpan.FromMilliseconds(500);
            using (var form = Create())
            {
                await Start(form);
                Assert.True(IsOpen(_port) && IsOpen(_agentPort));
                Assert.Equal(($"Waiting for an MCP server on network port {_port}", "Not connected"), (form.StateText, form.AgentStateText));
                Assert.StartsWith("The MCP server has to call an address shown above", form.HintText);
                Assert.Contains("Windows firewall", form.HintText);
                foreach (var control in new Control[] { form.PortField, form.AgentAddressList, form.AgentPortField })
                    Assert.False(control.Enabled);
                foreach (var control in new Control[] { form.NewKeyButton, form.NewTokenButton, form.AgentSettingsButton, form.AddressList, form.CopyKeyButton })
                    Assert.True(control.Enabled);

                using (var server = await Call(form))
                {
                    await Wait(() => form.StateText.StartsWith("Connected with Hall 3 (127.0.0.1) since "));
                    Assert.Matches(@" since \d\d:\d\d:\d\d$", form.StateText);
                    Assert.Equal("The agent needs its settings, if it does not have them yet: “Settings for the agent …”.", form.HintText);
                    using (var agent = await Connect())
                    {
                        Assert.Equal(200, (await LocalBridge.Run(() => agent.Ask("POST", Request))).Status);
                        server.Handle = c => c.Cancel();
                        Assert.Equal(502, (await LocalBridge.Run(() => agent.Ask("POST", Request))).Status);
                        await Wait(() => form.CountsText.StartsWith("Requests: 2 · Answers: 1 · Failures: 1 · Last: "));
                        Assert.Matches(@" Last: \d\d:\d\d:\d\d$", form.CountsText);
                        Assert.Equal(("Connected", ""), (form.AgentStateText, form.HintText));
                        // The contents are nowhere.
                        Assert.DoesNotContain(LayoutCheck.Descendants(form), c => c.Text.Contains("confidential") || c.Text.Contains("tools"));
                    }

                    // Nothing tells the window when the time is over.
                    await Wait(() => form.AgentStateText == "Not connected");
                    var second = await Assert.ThrowsAsync<RefusedException>(() => Call(form));
                    Assert.StartsWith("in use", second.Message);
                    await Wait(() => form.HintText == "127.0.0.1 was refused: Another MCP server is connected.");
                }

                await Wait(() => form.StateText.StartsWith("Waiting"));
                Assert.Matches(@"^Hall 3 \(127\.0\.0\.1\) was disconnected at \d\d:\d\d:\d\d\.", form.HintText);
                Assert.DoesNotContain("firewall", form.HintText);
                Assert.Empty(_questions);
            }
        });

        [WindowFact]
        public void RefusedCallersAreShownAndCounted() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                await Start(form);
                for (var i = 1; i <= 3; i++)
                {
                    await Assert.ThrowsAsync<RefusedException>(() => LocalBridge.Run(() => new SimulatedServer(_port, RouterKey.Create())));
                    var expected = i == 1 ? "127.0.0.1 was refused: The key is different." : i + " callers were refused. The last one: 127.0.0.1 was refused: The key is different.";
                    await Wait(() => form.HintText.StartsWith(expected));
                }

                Assert.StartsWith("Waiting", form.StateText);
                using (await Call(form))
                    await Wait(() => form.StateText.StartsWith("Connected") && !form.HintText.Contains("refused"));
            }
        });

        /// <summary>Acceptance scenario 3 of user story 4: at once, whoever is connected.</summary>
        [WindowFact]
        public void StopAsksNothing() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                await Start(form);
                using (var server = await Call(form))
                using (var agent = await Connect())
                {
                    Assert.Equal(200, (await LocalBridge.Run(() => agent.Ask("POST", Request))).Status);
                    await Wait(() => form.StateText.StartsWith("Connected") && form.AgentStateText == "Connected");
                    await Stop(form);
                    Assert.False(IsOpen(_port) || IsOpen(_agentPort));
                    Assert.Equal(("Not started", "Not connected", true), (form.StateText, form.AgentStateText, form.PortField.Enabled));
                    Assert.True(await LocalBridge.Run(() => server.Ended.Wait(30000)));
                    Assert.Equal((byte?)1, server.Farewell);
                    Assert.True(await LocalBridge.Run(() => agent.HasEnded()));
                }

                Assert.Empty(_questions);
                // And once more.
                await Start(form);
                Assert.Equal((2, "Stop"), (_created, form.StartButton.Text));
                form.CloseButton.PerformClick();
                await Wait(() => !form.Visible);
                Assert.Empty(_questions);
                Assert.False(IsOpen(_port) || IsOpen(_agentPort));
            }
        });

        [WindowFact]
        public void ClosingAsksIfSomebodyIsConnected() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                await Start(form);
                using (await Call(form))
                {
                    await Wait(() => form.StateText.StartsWith("Connected"));
                    form.Close();
                    await Task.Delay(100);
                    Assert.True(form.Visible);
                    Assert.Matches("^The bridge is in use\\. .* Close$", _questions.Single());
                    Assert.StartsWith("Connected", form.StateText);
                }

                // An agent alone is enough.
                await Wait(() => form.StateText.StartsWith("Waiting"));
                using (var agent = await Connect())
                {
                    Assert.Equal(503, (await LocalBridge.Run(() => agent.Ask("POST", Request))).Status);
                    await Wait(() => form.AgentStateText == "Connected");
                    form.Close();
                    Assert.Equal(2, _questions.Count);
                    Assert.True(form.Visible);
                    _answer = DialogResult.OK;
                    form.Close();
                    await Wait(() => !form.Visible);
                    Assert.Equal(3, _questions.Count);
                }
            }

            Assert.False(IsOpen(_port) || IsOpen(_agentPort));
        });

        /// <summary>Closing while the bridge is only about to start.</summary>
        [WindowFact]
        public void ClosesAlsoDuringTheStart() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                form.StartButton.PerformClick();
                Assert.Equal("Starting …", form.StateText);
                Assert.False(form.StartButton.Enabled || form.NewKeyButton.Enabled || form.NewTokenButton.Enabled);
                form.Close();
                Assert.True(form.Visible);
                await Wait(() => !form.Visible);
                Assert.Empty(_questions);
                Assert.False(IsOpen(_port) || IsOpen(_agentPort));
            }
        });

        [WindowFact]
        public void FailuresAreTold() => WindowThread.Run(async () =>
        {
            var other = new TcpListener(IPAddress.Loopback, _agentPort) { ExclusiveAddressUse = true };
            other.Start();
            using (var form = Create())
            {
                await Start(form);
                Assert.Equal(("Start", "Not started", true), (form.StartButton.Text, form.StateText, form.AgentPortField.Enabled));
                Assert.Equal("The port for the agent is used by another program. Choose another one and take the settings for the agent over again.", form.HintText);
                // Both or none.
                Assert.False(IsOpen(_port));
                form.AgentPortField.Text = TestRouter.GetFreePort().ToString();
                Assert.StartsWith("Nothing is open yet.", form.HintText);
                await Start(form);
                Assert.Equal("Stop", form.StartButton.Text);
            }

            other.Stop();
        });

        /// <summary>While the bridge runs (FR-016), with a question only if somebody loses the connection.</summary>
        [WindowFact]
        public void KeyAndTokenCanBeReplaced() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                var (key, token) = (form.KeyField.Text, BridgeSettings.Load(SettingsPath).Token.Text);
                form.NewKeyButton.PerformClick();
                form.NewTokenButton.PerformClick();
                Assert.Empty(_questions);
                Assert.Contains("There is a new token.", form.HintText);
                Assert.NotEqual((key, token), (form.KeyField.Text, BridgeSettings.Load(SettingsPath).Token.Text));

                await Start(form);
                using (var server = await Call(form))
                using (var agent = await Connect())
                {
                    Assert.Equal(200, (await LocalBridge.Run(() => agent.Ask("POST", Request))).Status);
                    await Wait(() => form.StateText.StartsWith("Connected") && form.AgentStateText == "Connected");
                    (key, token) = (form.KeyField.Text, BridgeSettings.Load(SettingsPath).Token.Text);
                    form.NewKeyButton.PerformClick();
                    form.NewTokenButton.PerformClick();
                    Assert.Equal((key, token), (form.KeyField.Text, BridgeSettings.Load(SettingsPath).Token.Text));
                    Assert.Matches(@"^The MCP server Hall 3 \(127\.0\.0\.1\) is connected\. .* New key$", _questions[0]);
                    Assert.Matches("^An agent is connected\\. .* New token$", _questions[1]);

                    _answer = DialogResult.OK;
                    form.NewTokenButton.PerformClick();
                    await Wait(() => form.NewTokenButton.Enabled && form.AgentStateText == "Not connected");
                    Assert.StartsWith("Connected", form.StateText);
                    Assert.True(await LocalBridge.Run(() => agent.HasEnded()));
                    using (var old = await Connect(token))
                        Assert.Equal(401, (await LocalBridge.Run(() => old.Ask("POST", Request))).Status);

                    form.NewKeyButton.PerformClick();
                    await Wait(() => form.NewKeyButton.Enabled && form.StateText.StartsWith("Waiting"));
                    Assert.Equal((byte?)2, server.Farewell);
                    Assert.Contains("There is a new key.", form.HintText);
                    Assert.NotEqual(key, form.KeyField.Text);
                }

                using (await Call(form))
                using (var agent = await Connect())
                {
                    await Wait(() => form.StateText.StartsWith("Connected") && !form.HintText.Contains("new key"));
                    Assert.Equal(200, (await LocalBridge.Run(() => agent.Ask("POST", Request))).Status);
                }
            }
        });

        [WindowFact]
        public void AnotherAgentAddressIsAQuestion() => WindowThread.Run(() =>
        {
            using (var form = Create())
            {
                Assert.Equal(new[] { "This computer only", "192.168.1.20" }, form.AgentAddressList.Items.Cast<string>());
                form.AgentAddressList.SelectedIndex = 1;
                Assert.Equal("This computer only", form.AgentAddressList.Text);
                Assert.Matches(@"^With the address 192\.168\.1\.20 .* local network\. .* Use the address$", _questions.Single());

                _answer = DialogResult.OK;
                form.AgentAddressList.SelectedIndex = 1;
                Assert.Equal("192.168.1.20", form.AgentAddressList.Text);
                var before = File.ReadAllText(Path.ChangeExtension(SettingsPath, ".pem"));
                string shown = null;
                form.ShowAgentSettings = dialog => shown = dialog.ServerField.Text;
                form.AgentSettingsButton.PerformClick();
                Assert.Contains($"\"https://192.168.1.20:{_agentPort}/mcp\"", shown);
                // The certificate has to name the address.
                Assert.NotEqual(before, File.ReadAllText(Path.ChangeExtension(SettingsPath, ".pem")));
                Assert.StartsWith("Nothing is open yet.", form.HintText);

                form.AgentAddressList.SelectedIndex = 0;
                Assert.Equal(("This computer only", 2), (form.AgentAddressList.Text, _questions.Count));
            }
        });

        /// <summary>Acceptance scenario 2 of user story 2.</summary>
        [WindowFact]
        public void TheTokenIsHidden() => WindowThread.Run(() =>
        {
            using (var form = Create())
            {
                form.NewTokenButton.PerformClick();
                Assert.Contains("There is a new token.", form.HintText);
                var token = BridgeSettings.Load(SettingsPath).Token.Text;
                var isShown = false;
                form.ShowAgentSettings = dialog =>
                {
                    Show(dialog);
                    isShown = true;
                    Assert.StartsWith("These settings are secret", dialog.SecretText);
                    AssertHidden(true);
                    Assert.Contains("NODE_EXTRA_CA_CERTS", dialog.EnvironmentField.Text);

                    // Copying gives everything although it is hidden.
                    var settings = BridgeSettings.Load(SettingsPath);
                    dialog.CopyServerButton.PerformClick();
                    dialog.CopyEnvironmentButton.PerformClick();
                    Assert.Equal(new[] { AgentSettings.CreateServerPart(settings), AgentSettings.CreateEnvironmentPart(settings) }, _copied);
                    Assert.Contains(token, _copied[0]);
                    Assert.DoesNotContain(token, _copied[1]);

                    _copied.Clear();
                    dialog.GeneralChoice.Checked = true;
                    Assert.True(dialog.ValueFields.All(f => f.Visible) && !dialog.ServerField.Visible);
                    foreach (var button in dialog.CopyValueButtons)
                        button.PerformClick();
                    Assert.Equal(AgentSettings.GetGeneral(settings).Select(v => v.Value), _copied);

                    dialog.ShowButton.PerformClick();
                    Assert.Equal("Hide token", dialog.ShowButton.Text);
                    AssertHidden(false);
                    dialog.ShowButton.PerformClick();
                    AssertHidden(true);

                    _isClipboardFree = false;
                    dialog.CopyValueButtons[0].PerformClick();
                    Assert.StartsWith("The clipboard is used by another program.", dialog.ResultText);

                    void AssertHidden(bool isHidden) => Assert.Equal(isHidden, !LayoutCheck.Descendants(dialog).Any(c => c.Text.Contains(token)));
                };
                form.AgentSettingsButton.PerformClick();
                Assert.True(isShown);
                Assert.DoesNotContain("new token", form.HintText);
                Assert.DoesNotContain(LayoutCheck.Descendants(form), c => c.Text.Contains(token));
            }
        });

        [WindowFact]
        public void SettingsCanBeSaved() => WindowThread.Run(() =>
        {
            using (var form = Create())
            {
                form.ShowAgentSettings = dialog =>
                {
                    var settings = BridgeSettings.Load(SettingsPath);
                    var names = new List<string>();
                    var target = Path.Combine(Folder, "part");
                    Show(dialog);
                    dialog.ShowQuestion = Answer;
                    dialog.ChoosePath = name =>
                    {
                        names.Add(name);
                        return target;
                    };
                    dialog.SaveServerButton.PerformClick();
                    Assert.Equal((AgentSettings.CreateServerPart(settings), "Saved: " + target), (File.ReadAllText(target), dialog.ResultText));

                    // The other settings of the agent may be in it.
                    dialog.SaveEnvironmentButton.PerformClick();
                    Assert.Equal((AgentSettings.CreateServerPart(settings), ""), (File.ReadAllText(target), dialog.ResultText));
                    Assert.StartsWith(target + " exists already. Everything in it would be replaced.", _questions.Single());
                    _answer = DialogResult.OK;
                    dialog.SaveEnvironmentButton.PerformClick();
                    Assert.Equal(AgentSettings.CreateEnvironmentPart(settings), File.ReadAllText(target));
                    dialog.GeneralChoice.Checked = true;
                    dialog.SaveValuesButton.PerformClick();
                    Assert.Equal(AgentSettings.GetGeneral(settings).Select(v => v.Key + ": " + v.Value), File.ReadAllLines(target));
                    Assert.Equal(new[] { ".mcp.json", "settings.json", "settings.json", "" }, names);

                    target = Path.Combine(Folder, "missing", "part");
                    dialog.SaveValuesButton.PerformClick();
                    Assert.Equal("The file cannot be written: " + target, dialog.ResultText);
                    dialog.ChoosePath = name => null;
                    dialog.SaveValuesButton.PerformClick();
                    Assert.Equal("", dialog.ResultText);
                };
                form.AgentSettingsButton.PerformClick();
                Assert.Equal(3, _questions.Count);
            }
        });

        /// <summary>What has to be told to the person at the device (FR-003).</summary>
        [WindowFact]
        public void AddressAndKeyCanBeCopied() => WindowThread.Run(() =>
        {
            using (var form = Create())
            {
                form.AddressList.SelectedIndex = 1;
                form.CopyAddressButton.PerformClick();
                form.CopyKeyButton.PerformClick();
                Assert.Equal(new[] { "10.8.0.3", form.KeyField.Text }, _copied);
                _isClipboardFree = false;
                form.CopyKeyButton.PerformClick();
                Assert.StartsWith("The clipboard is used by another program.", form.HintText);
                _isClipboardFree = true;
                form.CopyKeyButton.PerformClick();
                Assert.StartsWith("Nothing is open yet.", form.HintText);
            }

            _addresses.Clear();
            using (var form = Create())
                Assert.False(form.CopyAddressButton.Enabled);
        });

        /// <summary>Acceptance scenarios 1 and 2 of user story 3.</summary>
        [WindowFact]
        public void TheForwardingIsAskedForShownAndRemoved() => WindowThread.Run(async () =>
        {
            using (_router = new SimulatedInternetRouter())
            using (var form = Create())
            {
                Assert.Equal((false, "", false), (form.ForwardChoice.Checked, form.PublicAddressField.Text, form.CopyPublicAddressButton.Enabled));
                form.ForwardChoice.Checked = true;
                Assert.False(form.ForwardChoice.Checked);
                Assert.Matches("calls from the whole internet .* Allow$", _questions.Single());
                _answer = DialogResult.OK;
                form.ForwardChoice.Checked = true;
                Assert.Equal((true, 2, 0), (form.ForwardChoice.Checked, _questions.Count, _router.Searches));

                await Start(form);
                Assert.False(form.ForwardChoice.Enabled);
                await Wait(() => form.PublicAddressField.Text == "203.0.113.7:" + _port);
                Assert.StartsWith("Over the internet the MCP server has to call the public address with its port.", form.HintText);
                form.CopyPublicAddressButton.PerformClick();
                Assert.Equal("203.0.113.7:" + _port, _copied.Single());
                using (await Call(form))
                    await Wait(() => form.StateText.StartsWith("Connected") && !form.HintText.Contains("internet"));
                Assert.Equal("203.0.113.7:" + _port, form.PublicAddressField.Text);
                await Stop(form);
                Assert.Empty(_router.Entries);
                Assert.Equal(("", false, true), (form.PublicAddressField.Text, form.CopyPublicAddressButton.Enabled, form.ForwardChoice.Enabled));
                form.Close();
            }

            // It was allowed already.
            using (var form = Create())
            {
                Assert.True(form.ForwardChoice.Checked);
                form.ForwardChoice.Checked = false;
                form.Close();
                Assert.Equal(2, _questions.Count);
            }

            Assert.False(BridgeSettings.Load(SettingsPath).IsForwardingWanted);
        });

        /// <summary>Acceptance scenarios 3 and 4 of user story 3.</summary>
        [WindowFact]
        public void AFailedForwardingIsToldWithAdvice() => WindowThread.Run(async () =>
        {
            _answer = DialogResult.OK;
            var byHand = $" For calls from the internet, forward TCP port {_port} to this computer by hand in the settings of the internet router.";
            using (var router = new SimulatedInternetRouter())
            using (var form = Create())
            {
                form.ForwardChoice.Checked = true;
                await Expect("No internet router answers by UPnP. Perhaps UPnP is switched off in its settings." + byHand);
                _router = router;
                router.Refuse = (action, port) => action == "AddPortMapping" ? 606 : 0;
                await Expect("The internet router does not allow the port forwarding." + byHand);
                router.Refuse = (action, port) => action == "AddPortMapping" ? 718 : 0;
                await Expect($"The internet router forwards port {_port} and the next ones to others already." + byHand);
                router.Refuse = (action, port) => action == "AddPortMapping" ? 501 : 0;
                await Expect("The internet router reports error 501." + byHand);
                router.Refuse = (action, port) => action == "AddPortMapping" ? 0 : 1000;
                await Expect("The internet router reports error 1000." + byHand);
                router.Refuse = (action, port) => 0;
                router.PublicAddress = "100.64.1.2";
                await Expect("The internet router itself has only the address 100.64.1.2, which is not public.");
                router.PublicAddress = "";
                router.AllowsOnlyUnlimited = true;
                await Expect($"The internet router forwards port {_port}, but tells no public address. Perhaps it has none, and a call from the internet will not arrive. " +
                             "The internet router allows only a port forwarding without an end.");

                async Task Expect(string hint)
                {
                    await Start(form);
                    await Wait(() => form.HintText.StartsWith(hint));
                    Assert.Equal(("", $"Waiting for an MCP server on network port {_port}"), (form.PublicAddressField.Text, form.StateText));
                    (await Call(form)).Dispose();
                    await Stop(form);
                }
            }
        });

        /// <summary>Acceptance scenario 5 of user story 3: without "Start", and without the forwarding being wanted.</summary>
        [WindowFact]
        public void AForwardingLeftBehindIsRemovedAtTheStart() => WindowThread.Run(async () =>
        {
            using (_router = new SimulatedInternetRouter())
            {
                await LocalBridge.Run(() => _router.LeaveBehind(SettingsPath));
                _router.IsSilent = true;
                using (var form = Create())
                {
                    await Wait(() => form.HintText.Contains("A port forwarding without an end could not be removed. The next start tries it again; or remove “Configurator MCP bridge” by hand"));
                    Assert.Single(_router.Entries);
                    form.Close();
                }

                _router.IsSilent = false;
                using (var form = Create())
                {
                    // Also if the user does not wait for it.
                    await Start(form);
                    await Stop(form);
                    Assert.Contains("is gone from the internet router.", form.HintText);
                    Assert.False(form.ForwardChoice.Checked);
                    form.Close();
                }

                Assert.Empty(_router.Entries);
                var searches = _router.Searches;
                using (var form = Create())
                {
                    Assert.DoesNotContain("internet router", form.HintText);
                    form.Close();
                }

                Assert.Equal(searches, _router.Searches);
            }
        });

        [WindowFact]
        public void RemembersEverything() => WindowThread.Run(async () =>
        {
            string key;
            using (var form = Create())
            {
                key = form.KeyField.Text;
                form.LanguageList.SelectedItem = "Українська";
                Assert.Equal(("uk", "MCP-міст Configurator", "Запустити"), (AppText.Language, form.Text, form.StartButton.Text));
                Assert.Equal("Лише цей комп’ютер", form.AgentAddressList.Text);
                form.LanguageList.SelectedItem = "English";
                // Already the start keeps it: the computer may be switched off without an end.
                await Start(form);
                Assert.Equal((_port, _agentPort), (BridgeSettings.Load(SettingsPath).OuterPort, BridgeSettings.Load(SettingsPath).AgentPort));
                await Stop(form);
                form.Location = new Point(30, 40);
                form.Close();
            }

            var settings = BridgeSettings.Load(SettingsPath);
            Assert.Equal(("en", LostValidity.None), (settings.Language, settings.Lost));
            using (var form = new BridgeForm(settings, () => _addresses, () => new[] { IPAddress.Loopback }, LocalBridge.CreateHost))
            {
                Assert.Equal((FormStartPosition.Manual, new Point(30, 40)), (form.StartPosition, form.Location));
                Assert.Equal((key, _port.ToString(), _agentPort.ToString()), (form.KeyField.Text, form.PortField.Text, form.AgentPortField.Text));
            }

            // Not one byte of a request or answer is kept (FR-030).
            Assert.Equal(new[] { "agent-address", "agent-port", "certificate-path", "identity", "key", "language", "port", "token", "window" },
                File.ReadAllLines(SettingsPath).Select(l => l.Split('=')[0]).OrderBy(n => n, StringComparer.Ordinal));
        });

        /// <summary>FR-028 and FR-031: what an agent has got does not work any more, or cannot be kept.</summary>
        [WindowFact]
        public void TellsWhenTheSettingsOfTheAgentAreLost() => WindowThread.Run(() =>
        {
            using (var form = Create())
                form.Close();
            var other = Path.Combine(Directory.CreateDirectory(Path.Combine(Folder, "moved")).FullName, BridgeSettings.FileName);
            File.Copy(SettingsPath, other);
            using (var form = new BridgeForm(BridgeSettings.Load(other), () => _addresses, () => new[] { IPAddress.Loopback }, LocalBridge.CreateHost) { ShowAgentSettings = d => { } })
            {
                Assert.StartsWith("The program was moved to another folder.", form.HintText);
                form.AgentSettingsButton.PerformClick();
                Assert.StartsWith("The program was moved to another folder.", form.HintText);
            }

            var missing = Path.Combine(Folder, "missing", BridgeSettings.FileName);
            using (var form = new BridgeForm(BridgeSettings.Load(missing), () => _addresses, () => new[] { IPAddress.Loopback }, LocalBridge.CreateHost))
            {
                Assert.StartsWith("Key, token and certificate cannot be kept, because this folder cannot be written to: " + Path.GetDirectoryName(missing), form.HintText);
                Assert.True(form.StartButton.Enabled);
            }
        });
    }
}
