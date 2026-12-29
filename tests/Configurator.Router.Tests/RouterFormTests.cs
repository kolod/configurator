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
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Routing;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Router.Tests
{
    /// <summary>"Window" in contracts/router-program.md. Nothing here waits on an address that others can reach.</summary>
    [Collection(nameof(AppText))]
    public class RouterFormTests : TemporaryFolder, IDisposable
    {
        private readonly SimulatedLines _lines = new SimulatedLines();
        private readonly SimulatedLine _line;
        private readonly LocalRouter _router;

        /// <summary>What the window finds plugged in.</summary>
        private readonly List<AdapterInfo> _present = new List<AdapterInfo> { Adapter("COM5", "A"), Adapter("COM12", "B") };

        /// <summary>The questions that were asked, and the answers.</summary>
        private readonly List<string> _questions = new List<string>();

        private DialogResult _answer = DialogResult.Cancel;
        private int _created;

        public RouterFormTests()
        {
            AppText.SetLanguage("en");
            _line = _lines.Add(Adapter("COM5", "A"));
            _lines.AddDrive(_line, DriveFixtures.Settings);
            _lines.Add(Adapter("COM12", "B"));
            _router = new LocalRouter(_lines);
        }

        private static AdapterInfo Adapter(string port, string serial) => new AdapterInfo(port, serial, "0403", "6001", $"USB Serial Port ({port})");
        private string SettingsPath => Path.Combine(Folder, RouterSettings.FileName);

        private RouterForm Create()
        {
            var form = new RouterForm(RouterSettings.Load(SettingsPath), () => _present.ToList(), () => new[] { "192.168.1.20", "10.8.0.3" }, settings =>
            {
                _created++;
                return _router.Create(settings);
            }) { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-10000, -10000) };
            form.ShowQuestion = dialog =>
            {
                dialog.StartPosition = FormStartPosition.Manual;
                dialog.Location = new Point(-10000, -10000);
                dialog.Show();
                Assert.Same(dialog.CancelButton, dialog.AcceptButton);
                Assert.Same(dialog.CancelButton, dialog.ActiveControl);
                Assert.Equal(DialogResult.Cancel, dialog.CancelButton.DialogResult);
                _questions.Add(dialog.QuestionText + " " + dialog.Accept.Text);
                return _answer;
            };
            form.Show();
            return form;
        }

        private static async Task Wait(Func<bool> condition)
        {
            for (var i = 0; i < 2000 && !condition(); i++)
                await Task.Delay(10);
            Assert.True(condition());
        }

        private static async Task Start(RouterForm form)
        {
            Assert.True(form.StartButton.Enabled, form.HintText);
            form.StartButton.PerformClick();
            await Wait(() => form.StartButton.Text == "Stop" || form.StartButton.Enabled);
        }

        private static async Task Stop(RouterForm form)
        {
            form.StartButton.PerformClick();
            await Wait(() => form.StartButton.Text == "Start");
        }

        private static IEnumerable<string> GetPorts(RouterForm form) => form.PortList.Items.Cast<object>().Select((p, i) => (form.PortList.GetItemChecked(i) ? "+" : "-") + p);
        private static RouterKey GetKey(RouterForm form) => RouterKey.TryParse(form.KeyField.Text, out var key) ? key : null;

        /// <summary>Acceptance scenario 1.</summary>
        [WindowFact]
        public void NothingIsOpenAtTheStart() => WindowThread.Run(() =>
        {
            using (var form = Create())
            {
                Assert.Equal("Configurator router", form.Text);
                Assert.Equal(new[] { "-COM5  USB Serial Port", "-COM12  USB Serial Port" }, GetPorts(form));
                Assert.True(form.WaitChoice.Checked && form.WaitChoice.Visible && form.CallChoice.Visible && form.AddressesField.Visible);
                Assert.Equal(("192.168.1.20, 10.8.0.3", "47502", Environment.MachineName), (form.AddressesField.Text, form.PortField.Text, form.NameField.Text));
                Assert.NotNull(GetKey(form));
                Assert.Equal(("Not started", "Not in use"), (form.StateText, form.LineText));
                Assert.Equal((0, 0), (_created, _lines.OpenPorts));
                Assert.False(File.Exists(SettingsPath));
            }
        });

        [WindowFact]
        public void TheOnlyPortIsChosen() => WindowThread.Run(() =>
        {
            _present.RemoveAt(1);
            using (var form = Create())
            {
                Assert.Equal(new[] { "+COM5  USB Serial Port" }, GetPorts(form));
                Assert.True(form.StartButton.Enabled);
                Assert.StartsWith("Nothing is open yet. “Start” begins", form.HintText);
                Assert.Contains("Windows firewall", form.HintText);
                Assert.Equal(0, _created);
            }
        });

        [WindowFact]
        public void StartNeedsEverything() => WindowThread.Run(() =>
        {
            using (var form = Create())
            {
                Expect("Tick the serial port");
                form.PortList.SetItemChecked(0, true);
                Expect(null);
                form.CallChoice.Checked = true;
                Assert.True(form.HostField.Visible);
                Assert.False(form.AddressesField.Visible);
                Expect("Enter the name or address");
                form.HostField.Text = "http://office";
                Expect("Enter the name or address");
                form.HostField.Text = " office ";
                Expect(null);
                Assert.DoesNotContain("firewall", form.HintText);
                foreach (var port in new[] { "", "0", "65536", "x" })
                {
                    form.PortField.Text = port;
                    Expect("The network port is a number from 1 to 65535.");
                }

                form.PortField.Text = "502";
                var key = form.KeyField.Text;
                form.KeyField.Text = key.Substring(1);
                Expect("The key is missing or has a mistake.");
                form.KeyField.Text = key.ToLowerInvariant();
                Expect(null);
                form.PortList.SetItemChecked(0, false);
                Expect("Tick the serial port");
                _present.Clear();
                App.Tests.NativeMethods.SendDeviceChange(form);

                void Expect(string hint)
                {
                    Assert.Equal(hint == null, form.StartButton.Enabled);
                    Assert.StartsWith(hint ?? "Nothing is open yet.", form.HintText);
                }
            }

            Assert.Equal(0, _created);
        });

        /// <summary>Acceptance scenarios 2, 3 and 5, without a question where nobody is disturbed.</summary>
        [WindowFact]
        public void ShowsWhatHappens() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                form.PortList.SetItemChecked(0, true);
                form.NameField.Text = " Hall 3 ";
                await Start(form);
                Assert.Equal(("Waiting for the main program on network port 47502", "Not in use"), (form.StateText, form.LineText));
                Assert.StartsWith("The main program has to call an address shown above", form.HintText);
                foreach (var control in new Control[] { form.NameField, form.PortList, form.WaitChoice, form.CallChoice, form.HostField, form.PortField, form.KeyField, form.NewKeyButton })
                    Assert.False(control.Enabled);
                Assert.Equal(0, _lines.OpenPorts);

                Assert.Equal("Hall 3", (await TestRouter.Run(() => _router.Connect(GetKey(form)))).Name);
                await Wait(() => form.StateText == "Connected with 127.0.0.1");
                Assert.Equal("", form.HintText);
                Assert.True(_router.OpenLine(0, DriveFixtures.Settings));
                Assert.Equal(7, _router.Read());
                Assert.Equal(7, _router.Read());
                Assert.Equal(0, _router.Read(9));
                await Wait(() => form.CountsText == "Requests: 3 · Answers: 2 · No answer: 1");
                Assert.Equal("COM5, 38400 8N1", form.LineText);

                _router.Disconnect();
                await Wait(() => form.StateText.StartsWith("Waiting") && form.LineText == "Not in use");
                await Stop(form);
                Assert.Equal(("Not started", 0), (form.StateText, _lines.OpenPorts));
                Assert.True(form.PortList.Enabled && form.KeyField.Enabled);
                Assert.Empty(_questions);

                // And once more.
                await Start(form);
                Assert.Equal(2, _created);
                form.CloseButton.PerformClick();
                await Wait(() => !form.Visible);
                Assert.Empty(_questions);
            }

            // Not one byte of a request or answer is kept (FR-025).
            Assert.Equal(new[] { "direction", "key", "name", "port", "ports", "window" }, File.ReadAllLines(SettingsPath).Select(l => l.Split('=')[0]));
        });

        /// <summary>Acceptance scenario 4.</summary>
        [WindowFact]
        public void FailuresAreTold() => WindowThread.Run(async () =>
        {
            var other = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
            other.Start();
            _router.RealPort = ((IPEndPoint)other.LocalEndpoint).Port;
            using (var form = Create())
            {
                form.PortList.SetItemChecked(0, true);
                await Start(form);
                Assert.Equal(("Start", "Not started"), (form.StartButton.Text, form.StateText));
                Assert.StartsWith("The network port is used by another program.", form.HintText);
                form.PortField.Text = "47503";
                Assert.StartsWith("Nothing is open yet.", form.HintText);
                other.Stop();
                await Start(form);
                Assert.Equal("Stop", form.StartButton.Text);

                Assert.Equal(RouteFailureKind.WrongKey, await TestRouter.Run(() => _router.ConnectWrongly()));
                await Wait(() => form.HintText.StartsWith("The keys of the program and of the router are different."));
                await TestRouter.Run(() => _router.Connect(GetKey(form)));
                await Wait(() => form.StateText.StartsWith("Connected"));
                LocalRouter.PullOut(_line);
                Assert.False(_router.OpenLine(0, DriveFixtures.Settings));
                await Wait(() => form.HintText.StartsWith("COM5: The port does not exist."));
                _line.Failure = null;
                Assert.True(_router.OpenLine(0, DriveFixtures.Settings));
                await Wait(() => form.HintText == "" && form.LineText.StartsWith("COM5"));
            }

            Assert.Equal(0, _lines.OpenPorts);
        });

        [WindowFact]
        public void AsksBeforeAMainProgramLosesTheDevice() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                form.PortList.SetItemChecked(0, true);
                await Start(form);
                await TestRouter.Run(() => _router.Connect(GetKey(form)));
                await Wait(() => form.StateText.StartsWith("Connected"));

                form.StartButton.PerformClick();
                form.Close();
                Assert.Equal(2, _questions.Count);
                Assert.All(_questions, q => Assert.Matches(@"^A main program is connected \(127\.0\.0\.1\)\. .* Stop$", q));
                await Task.Delay(100);
                Assert.True(form.Visible);
                Assert.Equal(("Connected with 127.0.0.1", null), (form.StateText, _router.Loss));

                // The refused closing is forgotten.
                _answer = DialogResult.OK;
                await Stop(form);
                Assert.True(form.Visible);
                Assert.Equal((3, PortFailureKind.RouterStopped), (_questions.Count, _router.Loss));

                await Start(form);
                await TestRouter.Run(() => _router.Connect(GetKey(form)));
                await Wait(() => form.StateText.StartsWith("Connected"));
                form.Close();
                await Wait(() => !form.Visible);
                Assert.Equal(4, _questions.Count);
            }
        });

        /// <summary>Closing while the router is only about to start.</summary>
        [WindowFact]
        public void ClosesAlsoDuringTheStart() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                form.PortList.SetItemChecked(0, true);
                form.StartButton.PerformClick();
                Assert.Equal("Starting …", form.StateText);
                Assert.False(form.StartButton.Enabled);
                form.Close();
                await Wait(() => !form.Visible);
                Assert.Empty(_questions);
                await Assert.ThrowsAnyAsync<Exception>(() => TestRouter.Run(() => _router.Connect(TestRouter.Key)));
            }
        });

        [WindowFact]
        public void CallsTheMainProgram() => WindowThread.Run(async () =>
        {
            _router.RealPort = TestRouter.GetFreePort();
            using (var form = Create())
            {
                form.PortList.SetItemChecked(1, true);
                form.CallChoice.Checked = true;
                form.HostField.Text = "office";
                await Start(form);
                Assert.Equal((RouteDirection.Calls, "office"), (_router.Settings.Direction, _router.Settings.Host));
                Assert.Equal("Calling the main program at office, port 47502", form.StateText);
                await Wait(() => form.HintText.StartsWith("The main program does not answer yet."));
                Assert.DoesNotContain("firewall", form.HintText);
                await TestRouter.Run(() => _router.Connect(GetKey(form)));
                await Wait(() => form.StateText == "Connected with 127.0.0.1" && form.HintText == "");
            }
        });

        /// <summary>The list follows the adapters; one that has another name now stays chosen.</summary>
        [WindowFact]
        public void FollowsTheAdapters() => WindowThread.Run(async () =>
        {
            using (var form = Create())
            {
                form.PortList.SetItemChecked(0, true);
                await Change(Adapter("COM12", "B"));
                Assert.Equal(new[] { "+COM5 (not connected)", "-COM12  USB Serial Port" }, GetPorts(form));
                Assert.False(form.StartButton.Enabled);
                await Change(Adapter("COM9", "A"), Adapter("COM12", "B"));
                Assert.Equal(new[] { "+COM9  USB Serial Port", "-COM12  USB Serial Port" }, GetPorts(form));

                // The main program knows the port by the name with which the router was started.
                await Start(form);
                Assert.Equal(new[] { "COM9" }, _router.Settings.Ports);
                await Change(Adapter("COM5", "A"));
                Assert.Equal(new[] { "+COM9 (now COM5)  USB Serial Port" }, GetPorts(form));
                await Stop(form);
                Assert.Equal(new[] { "+COM5  USB Serial Port" }, GetPorts(form));

                async Task Change(params AdapterInfo[] adapters)
                {
                    var before = string.Join("|", GetPorts(form));
                    _present.Clear();
                    _present.AddRange(adapters);
                    App.Tests.NativeMethods.SendDeviceChange(form);
                    await Wait(() => string.Join("|", GetPorts(form)) != before);
                }
            }
        });

        [WindowFact]
        public void RemembersEverything() => WindowThread.Run(async () =>
        {
            string key;
            using (var form = Create())
            {
                key = form.KeyField.Text;
                form.PortList.SetItemChecked(0, true);
                form.PortList.SetItemChecked(1, true);
                form.PortField.Text = "50123";
                form.HostField.Text = "2001:db8::1";
                form.LanguageList.SelectedItem = "Українська";
                Assert.Equal(("uk", "Роутер Configurator", "Запустити"), (AppText.Language, form.Text, form.StartButton.Text));
                form.LanguageList.SelectedItem = "English";
                // Already the start keeps it: the computer may be switched off without an end.
                await Start(form);
                Assert.Equal((key, 50123), (RouterSettings.Load(SettingsPath).Key.Text, RouterSettings.Load(SettingsPath).NetworkPort));
                await Stop(form);
                form.CallChoice.Checked = true;
                form.Location = new Point(30, 40);
                form.Close();
            }

            _present.RemoveAt(0);
            var settings = RouterSettings.Load(SettingsPath);
            Assert.Equal((RouteDirection.Calls, "2001:db8::1", "en"), (settings.Direction, settings.Host, settings.Language));
            using (var form = new RouterForm(settings, () => _present, () => new string[0], _router.Create))
            {
                Assert.Equal((FormStartPosition.Manual, new Point(30, 40)), (form.StartPosition, form.Location));
                Assert.Equal((key, "50123", "2001:db8::1", true), (form.KeyField.Text, form.PortField.Text, form.HostField.Text, form.CallChoice.Checked));
                Assert.Equal(new[] { "+COM5 (not connected)", "+COM12  USB Serial Port" }, GetPorts(form));
            }
        });

        [WindowFact]
        public void ANewKeyIsMadeOnlyAfterAQuestion() => WindowThread.Run(() =>
        {
            using (var form = Create())
            {
                var key = form.KeyField.Text;
                form.NewKeyButton.PerformClick();
                Assert.Equal(key, form.KeyField.Text);
                _answer = DialogResult.OK;
                form.NewKeyButton.PerformClick();
                Assert.NotEqual(key, form.KeyField.Text);
                Assert.NotNull(GetKey(form));
                Assert.All(_questions, q => Assert.Matches("^With a new key, .* New key$", q));
                Assert.Equal(2, _questions.Count);
            }
        });

        public new void Dispose()
        {
            _router.Dispose();
            base.Dispose();
        }
    }
}
