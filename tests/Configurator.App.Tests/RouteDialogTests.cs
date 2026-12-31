using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.App.Tests
{
    /// <summary>Working through a router, in the windows (specs/004-modbus-router/contracts/screens.md).</summary>
    [Collection(nameof(WindowTests))]
    public class RouteDialogTests : TemporaryFolder
    {
        private const string First = "Open the connection to the router or converter first. Then devices can be searched for.";

        private readonly SimulatedLines _lines = new SimulatedLines();
        private readonly SimulatedLines _local = new SimulatedLines();
        private readonly SimulatedDevice _drive;
        private readonly DescriptionEntry _description = OnlineFixtures.Describe(OnlineFixtures.DriveYaml);

        public RouteDialogTests()
        {
            _drive = _lines.AddDrive(_lines.Add("COM5"), DriveFixtures.Settings, "A");
            _lines.Add("COM6");
            _local.Add("COM1");
            AppText.SetLanguage("en");
        }

        private ProgramSettings Settings => ProgramSettings.Load(Path.Combine(Folder, "x.ini"));

        private ConnectionDialog Create(RoutedWorkspace routed, ProgramSettings settings = null, ConnectionEntry entry = null)
        {
            var dialog = AppFixtures.Place(new ConnectionDialog(routed.Workspace, routed.Workspace.GetProposal(settings ?? Settings, _description), entry));
            dialog.Show();
            return dialog;
        }

        private void Run(Func<RoutedWorkspace, Task> test) => WindowThread.Run(async () =>
        {
            using (var routed = new RoutedWorkspace(_lines, _local))
                await test(routed);
        });

        private void RunWaiting(Func<RoutedWorkspace, Task> test) => WindowThread.Run(async () =>
        {
            using (var routed = new RoutedWorkspace(_lines, _local, RouteDirection.Waits))
                await test(routed);
        });

        private static async Task Wait(Func<bool> condition)
        {
            for (var i = 0; i < 2000 && !condition(); i++)
                await Task.Delay(10);
            Assert.True(condition());
        }

        private static void Enter(ConnectionDialog dialog, RoutedWorkspace routed)
        {
            dialog.Route.Mode.SelectedIndex = routed.Route.Direction == RouteDirection.Waits ? 2 : 1;
            if (routed.Route.Direction == RouteDirection.Calls)
                dialog.Route.HostField.Text = routed.Route.Host;
            dialog.Route.PortField.Text = routed.Route.Port.ToString();
            dialog.Route.KeyField.Text = routed.Key.Text;
        }

        private static async Task Open(ConnectionDialog dialog, RoutedWorkspace routed)
        {
            Enter(dialog, routed);
            dialog.Route.OpenButton.PerformClick();
            await Wait(() => routed.Workspace.RouteState == RouteState.Open);
        }

        /// <summary>With known settings the search is short.</summary>
        private static async Task Scan(ConnectionDialog dialog)
        {
            dialog.BaudRate.Text = "38400";
            dialog.Frame.SelectedItem = "8N1";
            dialog.Address.Text = "1";
            dialog.Scan.PerformClick();
            await Wait(() => dialog.List.Items.Count > 0 && dialog.Scan.Enabled && dialog.Scan.Text == "&Scan");
        }

        [WindowFact]
        public void OpeningChoosingAndEnteringConnectsToNothing() => Run(async routed =>
        {
            using (var dialog = Create(routed))
            {
                Assert.Equal(new[] { "Direct", "Call a router or converter", "Wait for a router or converter" }, dialog.Route.Mode.Items.Cast<string>());
                Assert.Equal(0, dialog.Route.Mode.SelectedIndex);
                Assert.False(dialog.Route.HostField.Visible || dialog.Route.KeyField.Visible || dialog.Route.OpenButton.Visible || dialog.Route.KeepField.Visible);
                Assert.Equal(new[] { "Any", "COM1" }, dialog.Port.Items.Cast<string>());
                Assert.True(dialog.Scan.Enabled);

                dialog.Route.Mode.SelectedIndex = 1;
                Assert.True(dialog.Route.HostField.Visible && dialog.Route.KeyField.Visible && dialog.Route.OpenButton.Visible && dialog.Route.KeepField.Visible);
                Assert.Equal("47502", dialog.Route.PortField.Text);
                Assert.Equal(new[] { "47502", "502" }, dialog.Route.PortField.Items.Cast<string>());
                // Its own ports are not those of the router.
                Assert.Equal(new[] { "Any" }, dialog.Port.Items.Cast<string>());
                Assert.False(dialog.Scan.Enabled);
                Assert.False(dialog.Route.OpenButton.Enabled);

                Enter(dialog, routed);
                Assert.True(dialog.Route.OpenButton.Enabled);
                Assert.Same(dialog.Route.OpenButton, dialog.AcceptButton);
                Assert.Equal(First, dialog.StatusText);
                Assert.False(dialog.Scan.Enabled);
                await Task.Delay(100);
                Assert.Empty(routed.Calls);

                dialog.Route.Mode.SelectedIndex = 0;
                Assert.Equal(new[] { "Any", "COM1" }, dialog.Port.Items.Cast<string>());
                Assert.True(dialog.Scan.Enabled);
                Assert.Null(dialog.Entry.Route);
            }

            Assert.Empty(routed.Calls);
            Assert.Empty(_lines.Requests.Concat(_local.Requests));
        });

        /// <summary>Feature 006.</summary>
        [WindowFact]
        public void OvenWorksThroughARouter() => WindowThread.Run(async () =>
        {
            var lines = new SimulatedLines();
            lines.Add("COM5").Devices.Add(OvenFixtures.Create(OvenFixtures.Connection(16), lines.Clock));
            using (var routed = new RoutedWorkspace(lines, _local))
            {
                var description = OnlineFixtures.Describe(DescriptionFixtures.FileText("aqteck.tpm138-oven.yaml"));
                ConnectionRequest request;
                using (var dialog = AppFixtures.Place(new ConnectionDialog(routed.Workspace, routed.Workspace.GetProposal(Settings, description))))
                {
                    dialog.Show();
                    Enter(dialog, routed);
                    Assert.Equal(First, dialog.StatusText);
                    await Open(dialog, routed);
                    Assert.Equal(new[] { "Any", "COM5" }, dialog.Port.Items.Cast<string>());
                    dialog.BaudRate.Text = "9600";
                    dialog.Address.Text = "16";
                    dialog.Scan.PerformClick();
                    await Wait(() => dialog.List.Items.Count > 0 && dialog.Scan.Enabled && dialog.Scan.Text == "&Scan");
                    Assert.Equal("Hall 3 / COM5 · 16", Assert.Single(dialog.List.Items.Cast<ListViewItem>()).Text);
                    dialog.List.Items[0].Selected = true;
                    request = dialog.Request;
                }

                Assert.True((await routed.Workspace.Connect(request)).Succeeded);
                var version = (await routed.Workspace.Load("1.0"));
                Assert.NotNull(version);
                Assert.Empty(lines.Writes);
                Assert.Empty(_local.Requests);
                // FR-007: proposed again.
                var saved = routed.Workspace.GetProposal(Settings, description).Saved;
                Assert.Equal((routed.Route, OvenFixtures.Connection(16)), (saved.Route, saved.Settings));
            }
        });

        [WindowFact]
        public void MistakesAreToldBeforeConnecting() => Run(routed =>
        {
            using (var dialog = Create(routed))
            {
                dialog.Route.Mode.SelectedIndex = 1;
                AssertMistake("Enter the address of the converter");
                foreach (var host in new[] { "a b", "192.168.1.20:47502", "[::1]", "http://x" })
                {
                    dialog.Route.HostField.Text = host;
                    AssertMistake("This is not a name or address");
                }

                dialog.Route.HostField.Text = " hall3 ";
                foreach (var port in new[] { "", "0", "65536", "x", "-1", "47502.5" })
                {
                    dialog.Route.PortField.Text = port;
                    AssertMistake("The network port must be a whole number from 1 to 65535");
                }

                dialog.Route.PortField.Text = "502";
                // A converter has no key.
                Assert.Equal((First, "Leave the key empty for a converter of another manufacturer.", true), (dialog.StatusText, dialog.Route.IdentityText, dialog.Route.OpenButton.Enabled));
                Assert.Equal(new Route(RouteDirection.Calls, "hall3", 502, RouteKind.Unknown), dialog.Entry.Route);
                var key = routed.Key.Text;
                foreach (var wrong in new[] { "1", key.Substring(1), key + "0", (key[0] == '7' ? "8" : "7") + key.Substring(1), key.Replace('-', '_') })
                {
                    dialog.Route.KeyField.Text = wrong;
                    AssertMistake("There is a mistake in the key");
                    Assert.Equal("", dialog.Route.IdentityText);
                }

                dialog.Route.KeyField.Text = key.ToLowerInvariant().Replace("-", " ");
                Assert.True(dialog.Route.OpenButton.Enabled);
                Assert.Equal(("hall3", 502, key), (dialog.Entry.Route.Host, dialog.Entry.Route.Port, dialog.Entry.Key.Text));

                void AssertMistake(string text)
                {
                    Assert.StartsWith(text, dialog.StatusText);
                    Assert.False(dialog.Route.OpenButton.Enabled || dialog.Scan.Enabled);
                }
            }

            Assert.Empty(routed.Calls);
            return Task.CompletedTask;
        });

        [WindowFact]
        public void TheKeyIsHiddenUntilTheUserWantsToSeeIt() => Run(routed =>
        {
            using (var dialog = Create(routed))
            {
                Enter(dialog, routed);
                Assert.True(dialog.Route.KeyField.UseSystemPasswordChar);
                Assert.Equal("Show", dialog.Route.ShowButton.Text);
                dialog.Route.ShowButton.PerformClick();
                Assert.False(dialog.Route.KeyField.UseSystemPasswordChar);
                Assert.Equal("Hide", dialog.Route.ShowButton.Text);
                dialog.Route.ShowButton.PerformClick();
                Assert.True(dialog.Route.KeyField.UseSystemPasswordChar);
            }

            return Task.CompletedTask;
        });

        [WindowFact]
        public void ConnectsSearchesAndChooses() => Run(async routed =>
        {
            using (var dialog = Create(routed))
            {
                await Open(dialog, routed);
                Assert.Equal("Router “Hall 3”, version 1.0, according to its own statement", dialog.Route.IdentityText);
                Assert.Equal("Close connection", dialog.Route.OpenButton.Text);
                Assert.False(dialog.Route.HostField.Enabled || dialog.Route.KeyField.Enabled || dialog.Route.Mode.Enabled);
                Assert.Equal(new[] { "Any", "COM5", "COM6" }, dialog.Port.Items.Cast<string>());
                Assert.True(dialog.Scan.Enabled);
                Assert.Same(dialog.Scan, dialog.AcceptButton);
                Assert.Empty(_lines.Requests);

                await Scan(dialog);
                Assert.Equal("Hall 3 / COM5 · 1", dialog.List.Items[0].Text);
                dialog.List.Items[0].Selected = true;
                Assert.StartsWith("Hall 3 / COM5, 38400 8N1, address 1", dialog.DetailsText);
                Assert.Equal(routed.Route, dialog.Request.Attempt.Adapter.Route);
                dialog.Connect.PerformClick();
                Assert.False(dialog.Visible);
            }

            // The connection stays for the device.
            Assert.Equal(RouteState.Open, routed.Workspace.RouteState);
            Assert.Single(routed.Calls);
            Assert.Empty(_local.Requests);
        });

        [WindowFact]
        public void ClosingWithoutADeviceDisconnects() => Run(async routed =>
        {
            foreach (var way in new Action<ConnectionDialog>[] { d => d.Close.PerformClick(), d => ((Form)d).Close(), d => d.Route.OpenButton.PerformClick() })
            {
                using (var dialog = Create(routed))
                {
                    await Open(dialog, routed);
                    way(dialog);
                    Assert.Equal(RouteState.Closed, routed.Workspace.RouteState);
                    await Wait(() => routed.IsRouterFree);
                    if (!dialog.Visible)
                        continue;
                    Assert.Equal("", dialog.Route.IdentityText);
                    Assert.Equal("Open connection", dialog.Route.OpenButton.Text);
                    Assert.True(dialog.Route.HostField.Enabled);
                    Assert.Equal(new[] { "Any" }, dialog.Port.Items.Cast<string>());
                    Assert.False(dialog.Scan.Enabled);
                }
            }
        });

        [WindowTheory]
        [InlineData("button")]
        [InlineData("escape")]
        [InlineData("close")]
        [InlineData("window")]
        public void CallingCanBeGivenUp(string way) => Run(async routed =>
        {
            routed.IsUnreachable = true;
            using (var dialog = Create(routed))
            {
                Enter(dialog, routed);
                dialog.Route.OpenButton.PerformClick();
                Assert.Equal("Connecting to the router or converter…", dialog.StatusText);
                Assert.Equal("Cancel", dialog.Route.OpenButton.Text);
                Assert.False(dialog.Route.HostField.Enabled || dialog.Scan.Enabled);
                Assert.Null(dialog.AcceptButton);
                await Wait(() => routed.Calls.Count == 1);
                GiveUp(dialog, way);
                await Wait(() => routed.Workspace.Operation == WorkspaceOperation.None);
                Assert.Equal(RouteState.Closed, routed.Workspace.RouteState);
                if (way == "close" || way == "window")
                    await Wait(() => !dialog.Visible);
                else
                    Assert.Equal((true, true, First), (dialog.Visible, dialog.Route.OpenButton.Enabled, dialog.StatusText));
            }
        });

        [WindowFact]
        public void AFailureIsToldUntilSomethingElseIsEntered() => Run(async routed =>
        {
            using (var dialog = Create(routed))
            {
                Enter(dialog, routed);
                dialog.Route.KeyField.Text = RouterKey.Create().Text;
                dialog.Route.OpenButton.PerformClick();
                await Wait(() => routed.Workspace.Operation == WorkspaceOperation.None && dialog.Route.OpenButton.Enabled);
                Assert.Equal("The keys of the program and of the router are different.", dialog.StatusText);
                dialog.Route.KeyField.Text = "";
                Assert.Equal(First, dialog.StatusText);

                // One that ends by itself is told too.
                await Wait(() => routed.IsRouterFree);
                await Open(dialog, routed);
                routed.StopRouter();
                await Wait(() => routed.Workspace.RouteState == RouteState.Lost);
                Assert.Equal("The router was stopped.", dialog.StatusText);
                Assert.False(dialog.Scan.Enabled);
                Assert.True(dialog.Route.OpenButton.Enabled);
            }
        });

        [WindowFact]
        public void WhatWasEnteredComesAgain() => Run(async routed =>
        {
            ConnectionEntry entry;
            using (var dialog = Create(routed))
            {
                Enter(dialog, routed);
                dialog.Route.KeepField.Checked = true;
                entry = dialog.Entry;
            }

            using (var dialog = Create(routed, entry: entry))
                Check(dialog, routed.Route.Host, routed.Route.Port, routed.Key, true);

            var settings = Settings;
            var key = RouterKey.Create();
            OnlineFixtures.Remember(settings).Route = new Route(RouteDirection.Calls, "10.0.0.7", 502, RouteKind.Router, "Hall 9");
            settings.Key = key;
            using (var dialog = Create(routed, settings))
            {
                Check(dialog, "10.0.0.7", 502, key, true);
                dialog.Route.Mode.SelectedIndex = 0;
                Assert.Contains("previous session (Hall 9 / COM7, 38400 8N1, address 1)", dialog.StatusText);
            }

            settings.Key = null;
            using (var dialog = Create(routed, settings))
                Check(dialog, "10.0.0.7", 502, null, false);

            // A connection that exists already is shown as such.
            Assert.True((await routed.Workspace.OpenRoute(routed.Route, routed.Key)).Succeeded);
            using (var dialog = Create(routed, settings))
            {
                Check(dialog, routed.Route.Host, routed.Route.Port, routed.Key, false);
                Assert.Contains("Hall 3", dialog.Route.IdentityText);
                Assert.Equal(new[] { "Any", "COM5", "COM6" }, dialog.Port.Items.Cast<string>());
            }

            void Check(ConnectionDialog dialog, string host, int port, RouterKey expected, bool keeps)
            {
                Assert.Equal((1, host, port.ToString(), expected?.Text ?? "", keeps), (dialog.Route.Mode.SelectedIndex, dialog.Route.HostField.Text, dialog.Route.PortField.Text,
                    dialog.Route.KeyField.Text, dialog.Route.KeepField.Checked));
                AppText.SetLanguage("ja");
                Assert.Equal((1, port.ToString()), (dialog.Route.Mode.SelectedIndex, dialog.Route.PortField.Text));
                AppText.SetLanguage("en");
            }
        });

        /// <summary>FR-003: the addresses are shown, and the network port is opened only by the button.</summary>
        [WindowFact]
        public void ChoosingToWaitOpensNothing() => RunWaiting(async routed =>
        {
            routed.StopRouter();
            using (var dialog = Create(routed))
            {
                dialog.Route.Mode.SelectedIndex = 2;
                Assert.True(dialog.Route.AddressesField.Visible && dialog.Route.PortField.Visible && dialog.Route.KeyField.Visible);
                Assert.False(dialog.Route.HostField.Visible);
                Assert.Equal(("192.168.1.20, 10.8.0.3", true), (dialog.Route.AddressesField.Text, dialog.Route.AddressesField.ReadOnly));
                Assert.Equal("Wait", dialog.Route.OpenButton.Text);
                Assert.False(dialog.Scan.Enabled);

                Enter(dialog, routed);
                Assert.StartsWith("“Wait” opens the network port " + routed.Route.Port + ".", dialog.StatusText);
                Assert.Contains("Windows firewall", dialog.StatusText);
                Assert.True(dialog.Route.OpenButton.Enabled);
                Assert.Equal(routed.Route, dialog.Entry.Route);
                await Task.Delay(100);
                Assert.Empty(routed.Calls);
                Assert.False(routed.IsPortOpen);

                dialog.Route.Mode.SelectedIndex = 1;
                Assert.True(dialog.Route.HostField.Visible);
                Assert.False(dialog.Route.AddressesField.Visible);
                Assert.Equal("Open connection", dialog.Route.OpenButton.Text);
            }
        });

        [WindowFact]
        public void WaitsSearchesAndChooses() => RunWaiting(async routed =>
        {
            routed.StopRouter();
            using (var dialog = Create(routed))
            {
                Enter(dialog, routed);
                dialog.Route.OpenButton.PerformClick();
                await Wait(() => routed.IsPortOpen);
                Assert.StartsWith("Waiting for the router or converter. It has to call one of these addresses, port " + routed.Route.Port + ": 192.168.1.20, 10.8.0.3", dialog.StatusText);
                Assert.Contains("Windows firewall", dialog.StatusText);
                Assert.Equal("Cancel", dialog.Route.OpenButton.Text);
                Assert.False(dialog.Scan.Enabled || dialog.Route.PortField.Enabled || dialog.Route.Mode.Enabled);

                // Somebody else is refused without a question.
                await Task.Run(routed.CallAsStranger);
                await Wait(() => dialog.StatusText.Contains("A caller from 127.0.0.1 was refused: The other side is not a router of this program."));
                Assert.Equal(RouteState.Opening, routed.Workspace.RouteState);

                routed.StartRouter();
                await Wait(() => routed.Workspace.RouteState == RouteState.Open);
                Assert.False(routed.IsPortOpen);
                Assert.Equal("Router “Hall 3”, version 1.0, according to its own statement; called from 127.0.0.1", dialog.Route.IdentityText);
                await Scan(dialog);
                Assert.Equal("Hall 3 / COM5 · 1", dialog.List.Items[0].Text);
                dialog.List.Items[0].Selected = true;
                dialog.Connect.PerformClick();
                Assert.False(dialog.Visible);
            }

            Assert.Equal(RouteState.Open, routed.Workspace.RouteState);
        });

        [WindowTheory]
        [InlineData("button")]
        [InlineData("escape")]
        [InlineData("close")]
        [InlineData("window")]
        public void WaitingCanBeStopped(string way) => RunWaiting(async routed =>
        {
            routed.StopRouter();
            using (var dialog = Create(routed))
            {
                Enter(dialog, routed);
                dialog.Route.OpenButton.PerformClick();
                await Wait(() => routed.IsPortOpen);
                GiveUp(dialog, way);
                await Wait(() => routed.Workspace.Operation == WorkspaceOperation.None);
                Assert.Equal(RouteState.Closed, routed.Workspace.RouteState);
                Assert.False(routed.IsPortOpen);
                if (way == "close" || way == "window")
                    await Wait(() => !dialog.Visible);
                else
                    Assert.Equal((true, true, "Wait"), (dialog.Visible, dialog.Route.OpenButton.Enabled, dialog.Route.OpenButton.Text));
            }
        });

        /// <summary>After a loss the dialog waits already, and goes on without the user as soon as the router has called.</summary>
        [WindowFact]
        public void ConnectingAgainWaitsForTheRouter() => RunWaiting(async routed =>
        {
            var settings = Settings;
            var shown = 0;
            var dialogs = new TestDialogs
            {
                OnChoose = entries => _description,
                OnSearch = async dialog =>
                {
                    await Open(dialog, routed);
                    await Scan(dialog);
                    dialog.List.Items[0].Selected = true;
                    dialog.Connect.PerformClick();
                }
            };
            using (var form = AppFixtures.Place(new MainForm(settings, dialogs, null, routed.Workspace)))
            {
                form.Show();
                await form.Connect();
                Assert.Equal(ConnectionState.Online, routed.Workspace.Connection);
                Assert.Equal((routed.Route, RouteDirection.Waits, null), (settings.Route, settings.Route.Direction, settings.Key));

                routed.StopRouter();
                await Wait(() => routed.Workspace.Connection == ConnectionState.Lost);
                Assert.False(routed.IsPortOpen);
                dialogs.OnSearch = async dialog =>
                {
                    shown++;
                    await Wait(() => routed.IsPortOpen);
                    Assert.StartsWith("Waiting for the router or converter.", dialog.StatusText);
                    Assert.Contains("192.168.1.20", dialog.StatusText);
                    routed.StartRouter();
                };
                await form.Connect();
                Assert.Equal((1, ConnectionState.Online), (shown, routed.Workspace.Connection));
                Assert.Empty(dialogs.Messages);
                Assert.Contains("Hall 3 / COM5", form.SourceText);

                // It can be stopped, and then it is a dialog like at the first time.
                routed.StopRouter();
                await Wait(() => routed.Workspace.Connection == ConnectionState.Lost);
                dialogs.OnSearch = async dialog =>
                {
                    await Wait(() => routed.IsPortOpen);
                    dialog.Route.OpenButton.PerformClick();
                    await Wait(() => !routed.IsPortOpen && dialog.Route.OpenButton.Enabled);
                    Assert.True(dialog.Visible);
                    routed.StartRouter();
                    dialog.Route.OpenButton.PerformClick();
                    await Wait(() => routed.Workspace.RouteState == RouteState.Open);
                    await Task.Delay(100);
                    Assert.True(dialog.Visible);
                    Assert.Null(dialog.Request);
                    dialog.Close.PerformClick();
                };
                await form.Connect();
                Assert.Equal((ConnectionState.Lost, RouteState.Closed), (routed.Workspace.Connection, routed.Workspace.RouteState));
            }

            Assert.Empty(_local.Requests);
        });

        /// <summary>The device is lost, but not the router: nobody has to call again.</summary>
        [WindowFact]
        public void ALostDeviceNeedsNoNewCall() => RunWaiting(async routed =>
        {
            Assert.True((await routed.Workspace.OpenRoute(routed.Route, routed.Key)).Succeeded);
            var dialogs = new TestDialogs { OnChoose = entries => _description };
            Assert.True((await routed.Workspace.Connect(OnlineFixtures.Direct(_description, adapter: routed.Workspace.GetAdapters()[0]))).Succeeded);
            using (var form = AppFixtures.Place(new MainForm(Settings, dialogs, null, routed.Workspace)))
            {
                form.Show();
                _drive.IsAbsent = true;
                routed.Workspace.SetVisible(routed.Workspace.Rows.Rows.Where(r => r.Key != null).Take(25));
                await Wait(() => routed.Workspace.Connection == ConnectionState.Lost);
                _drive.IsAbsent = false;
                await form.Connect();
                Assert.Equal(ConnectionState.Online, routed.Workspace.Connection);
                Assert.Single(routed.Calls);
            }
        });

        /// <summary>The whole way of a user, with the name of the router in every place, in particular before writing (FR-006).</summary>
        [WindowFact]
        public void TheMainWindowNamesTheRouterEverywhere() => Run(async routed =>
        {
            const string Port = "Hall 3 / COM5";
            var path = Path.Combine(Folder, "drive.dpar");
            OnlineFixtures.WriteDriveFile(path, _drive);
            var settings = Settings;
            var plans = new List<string>();
            var dialogs = new TestDialogs
            {
                OnSearch = async dialog =>
                {
                    await Open(dialog, routed);
                    dialog.Route.KeepField.Checked = true;
                    await Scan(dialog);
                    dialog.List.Items[0].Selected = true;
                    dialog.Connect.PerformClick();
                }
            };
            using (var form = AppFixtures.Place(new MainForm(settings, dialogs, null, routed.Workspace)))
            {
                form.Show();
                await form.OpenFile(path);
                await form.Connect();
                Assert.Equal(ConnectionState.Online, routed.Workspace.Connection);
                Assert.Contains(Port + ", 38400 8N1, address 1", form.SourceText);
                Assert.Equal((routed.Route, "Hall 3", "COM5", routed.Key.Text), (settings.Route, settings.Route.Name, settings.Port, settings.Key.Text));
                using (var frames = AppFixtures.Place(new FramesWindow(() => routed.Workspace.Frames, () => routed.Workspace.Attempt?.Adapter)))
                    Assert.EndsWith(" – " + Port, frames.Text);

                var row = OnlineFixtures.Find(routed.Workspace, "F1.00");
                routed.Workspace.SetVisible(new[] { row });
                await Wait(() => routed.Workspace.Values.Get(row).State == RowState.Normal);
                var change = await routed.Workspace.PlanChange(row, RawValue.FromInteger(3));
                using (var ask = AppFixtures.Place(new ChangeValueDialog(change)))
                {
                    ask.Show();
                    Assert.Contains(Port, GetTexts(ask));
                }

                var restore = await routed.Workspace.PlanRestore("1.0");
                using (var ask = AppFixtures.Place(new WritePlanDialog(restore)))
                {
                    ask.Show();
                    Assert.Contains(Port, GetTexts(ask));
                }

                using (var told = AppFixtures.Place(new WriteReportDialog(WriteDialogTests.CreateReport(Folder))))
                {
                    told.Show();
                    Assert.Contains("COM7, 38400 8N1, address 1", GetTexts(told));
                }

                // The kinds of loss are told apart, and the same way is used again without asking.
                routed.StopRouter();
                await Wait(() => routed.Workspace.Connection == ConnectionState.Lost);
                Assert.Contains("The router was stopped.", form.SourceText);
                Assert.Contains(Port, form.SourceText);
                dialogs.OnSearch = null;
                await form.Connect();
                Assert.Equal(new[] { routed.Route, routed.Route }, routed.Calls);
                Assert.StartsWith("Nothing answers at this address", Assert.Single(dialogs.Messages));
            }

            Assert.Empty(_local.Requests);
        });

        /// <summary>Without the box the key is not in the settings, also if it was there before.</summary>
        [WindowFact]
        public void TheKeyIsKeptOnlyIfItIsWanted() => Run(async routed =>
        {
            var settings = Settings;
            settings.Key = routed.Key;
            var keeps = false;
            var dialogs = new TestDialogs
            {
                OnSearch = async dialog =>
                {
                    await Open(dialog, routed);
                    dialog.Route.KeepField.Checked = keeps;
                    await Scan(dialog);
                    dialog.List.Items[0].Selected = true;
                    dialog.Connect.PerformClick();
                },
                OnChoose = entries => _description
            };
            using (var form = AppFixtures.Place(new MainForm(settings, dialogs, null, routed.Workspace)))
            {
                form.Show();
                await form.Connect();
                Assert.Equal((routed.Route, null), (settings.Route, settings.Key));
                await form.Disconnect();
                await Wait(() => routed.IsRouterFree);
                // Within this run it is not asked again.
                Assert.Equal(routed.Key.Text, routed.Workspace.GetProposal(settings, _description).Key.Text);
            }
        });

        private static void GiveUp(ConnectionDialog dialog, string way)
        {
            if (way == "button")
                dialog.Route.OpenButton.PerformClick();
            else if (way == "escape")
                typeof(ConnectionDialog).GetMethod("ProcessDialogKey", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(dialog, new object[] { Keys.Escape });
            else if (way == "close")
                dialog.Close.PerformClick();
            else
                ((Form)dialog).Close();
        }

        private static string GetTexts(Control control) => control.Text + "\n" + string.Join("\n", control.Controls.Cast<Control>().Select(GetTexts));
    }
}
