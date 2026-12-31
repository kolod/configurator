using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.App.Tests
{
    /// <summary>The rules of "Connecting" in contracts/screens.md.</summary>
    [Collection(nameof(WindowTests))]
    public class ConnectionDialogTests : TemporaryFolder
    {
        private static readonly AdapterInfo Other = new AdapterInfo("COM8", null, "1A86", "7523", "USB-SERIAL CH340 (COM8)");

        private readonly DescriptionEntry _drive = OnlineFixtures.Describe(OnlineFixtures.DriveYaml);
        private readonly SimulatedLines _lines = OnlineFixtures.CreateKinds();
        private IReadOnlyList<AdapterInfo> _adapters = new[] { DriveFixtures.Adapter };
        private Workspace _workspace;

        private ConnectionDialog Create(bool isRemembered = true, DescriptionEntry description = null, ConnectionEntry entry = null)
        {
            AppText.SetLanguage("en");
            _workspace = _workspace ?? OnlineFixtures.Create(_lines, true, () => _adapters);
            var remembered = ProgramSettings.Load(Path.Combine(Folder, "x.ini"));
            var proposal = _workspace.GetProposal(isRemembered ? OnlineFixtures.Remember(remembered) : remembered, description ?? _drive);
            var dialog = AppFixtures.Place(new ConnectionDialog(_workspace, proposal, entry));
            dialog.Show();
            return dialog;
        }

        private static async Task Wait(Func<bool> condition)
        {
            for (var i = 0; i < 1000 && !condition(); i++)
                await Task.Delay(10);
            Assert.True(condition());
        }

        private Task WaitForEnd() => Wait(() => _workspace.Operation == WorkspaceOperation.None);

        private static void Press(Form dialog, Keys key) =>
            typeof(ConnectionDialog).GetMethod("ProcessDialogKey", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(dialog, new object[] { key });

        private static string[] Show(ConnectionDialog dialog) => dialog.List.Items.Cast<ListViewItem>().Select(i => i.Group.Header + ": " + i.Text).ToArray();

        [WindowFact]
        public void OpeningSendsNothingAndLeavesEverythingOpen() => WindowThread.Run(async () =>
        {
            _adapters = new[] { DriveFixtures.Adapter, Other };
            using (var dialog = Create())
            {
                await Task.Delay(100);
                Assert.Empty(_lines.Requests);
                Assert.Equal(WorkspaceOperation.None, _workspace.Operation);
                foreach (var list in new[] { dialog.Port, dialog.BaudRate, dialog.Frame, dialog.Address })
                    Assert.Equal((0, "Any"), (list.SelectedIndex, list.Text));
                Assert.Equal(new[] { "Any", "COM7", "COM8 – USB-SERIAL CH340" }, dialog.Port.Items.Cast<string>());
                Assert.Equal(new[] { "Any", "38400", "19200", "9600" }, dialog.BaudRate.Items.Cast<string>());
                Assert.Equal(new[] { "Any", "8N1", "8E1" }, dialog.Frame.Items.Cast<string>());
                Assert.Equal(248, dialog.Address.Items.Count);
                Assert.Equal(new[] { "Modbus RTU" }, dialog.Protocol.Items.Cast<string>());
                Assert.Equal((500m, 2m), (dialog.AnswerTime.Value, dialog.Repetitions.Value));
                Assert.Contains("previous session (COM7, 38400 8N1, address 1)", dialog.StatusText);
                Assert.Contains("Other devices on the same line", dialog.StatusText);
                Assert.True(dialog.Scan.Enabled);
                Assert.False(dialog.Connect.Enabled);
                Assert.Same(dialog.Scan, dialog.AcceptButton);

                var request = dialog.Settings;
                Assert.Equal((null, null, null, (int?)null), (request.BaudRate, request.Frame, request.Address, request.Options.TimeoutMs));
                Assert.Equal(_adapters, request.Adapters);
            }

            using (var dialog = Create(false))
                Assert.StartsWith("The factory settings are tried first", dialog.StatusText);
        });

        [WindowFact]
        public void EachValueCanBeGiven() => WindowThread.Run(() =>
        {
            _adapters = new[] { DriveFixtures.Adapter, Other };
            using (var dialog = Create())
            {
                dialog.Port.SelectedIndex = 2;
                Assert.Same(Other, Assert.Single(dialog.Settings.Adapters));
                dialog.BaudRate.Text = "12345";
                dialog.Frame.SelectedItem = "8E1";
                dialog.Address.Text = "17";
                dialog.AnswerTime.Value = 700;
                dialog.Repetitions.Value = 1;
                var request = dialog.Settings;
                Assert.Equal((12345, "8E1", 17), (request.BaudRate, request.Frame.ToString(), request.Address));
                Assert.Equal((700, 1), (request.Options.TimeoutMs, request.Options.Repetitions));

                foreach (var text in new[] { "49", "4000001", "9600.5", "x", "-9600" })
                {
                    dialog.BaudRate.Text = text;
                    Assert.Null(dialog.Settings);
                    Assert.False(dialog.Scan.Enabled);
                    Assert.StartsWith("The speed must be a whole number from 50 to 4000000", dialog.StatusText);
                }

                dialog.BaudRate.Text = "";
                Assert.Null(dialog.Settings.BaudRate);
                foreach (var text in new[] { "0", "248", "1.5", "x" })
                {
                    dialog.Address.Text = text;
                    Assert.False(dialog.Scan.Enabled);
                    Assert.StartsWith("The address must be a whole number from 1 to 247", dialog.StatusText);
                }

                dialog.Address.SelectedIndex = 0;
                Assert.True(dialog.Scan.Enabled);

                // In another language "any" is still "any", and what was entered stays.
                dialog.BaudRate.Text = "19200";
                AppText.SetLanguage("de");
                Assert.Equal(("Beliebig", "19200"), (dialog.Address.Text, dialog.BaudRate.Text));
                Assert.Equal((19200, (int?)null), (dialog.Settings.BaudRate, dialog.Settings.Address));
                Assert.Same(Other, Assert.Single(dialog.Settings.Adapters));
                AppText.SetLanguage("en");
            }
        });

        /// <summary>The protocol of OVEN has base addresses, also 0, and works only directly (FR-014 and FR-016 of feature 005).</summary>
        [WindowFact]
        public void OvenHasItsOwnAddressesAndNoRoute() => WindowThread.Run(async () =>
        {
            var lines = new SimulatedLines();
            var line = lines.Add(DriveFixtures.Adapter);
            line.Devices.Add(OvenFixtures.Create(OvenFixtures.Connection(16), lines.Clock));
            _workspace = OnlineFixtures.Create(lines, true, () => _adapters);
            using (var dialog = Create(false, OnlineFixtures.Describe(DescriptionFixtures.FileText("aqteck.tpm138-oven.yaml"))))
            {
                Assert.Equal(new[] { "OVEN (AQTECK)" }, dialog.Protocol.Items.Cast<string>());
                Assert.Equal(new[] { "Any", "0", "8", "16" }, dialog.Address.Items.Cast<string>().Take(4));
                Assert.Equal((33, "248"), (dialog.Address.Items.Count, dialog.Address.Items.Cast<string>().Last()));
                foreach (var text in new[] { "17", "1", "255", "256", "-8" })
                {
                    dialog.Address.Text = text;
                    Assert.Null(dialog.Settings);
                    Assert.False(dialog.Scan.Enabled);
                    Assert.StartsWith("The device occupies 8 addresses, so its address can only be 0, 8 … 248.", dialog.StatusText);
                }

                dialog.Address.Text = "0";
                Assert.Equal(0, dialog.Settings.Address);

                foreach (var mode in new[] { 1, 2 })
                {
                    dialog.Route.Mode.SelectedIndex = mode;
                    dialog.Route.HostField.Text = "192.168.1.20";
                    Assert.StartsWith("This protocol works only through a serial port of this computer", dialog.StatusText);
                    Assert.False(dialog.Scan.Enabled || dialog.Route.OpenButton.Enabled);
                    Assert.Null(dialog.Settings);
                    Assert.Null(dialog.Entry.Search);
                }

                Assert.Empty(lines.Requests);
                dialog.Route.Mode.SelectedIndex = 0;
                dialog.BaudRate.Text = "9600";
                dialog.Address.Text = "16";
                dialog.Scan.PerformClick();
                await WaitForEnd();
                Assert.Equal(new[] { "Found: COM7 · 16" }, Show(dialog));
                Assert.Empty(lines.Writes);
            }
        });

        [WindowFact]
        public void TheGivenSettingsComeAgain() => WindowThread.Run(() =>
        {
            _adapters = new[] { DriveFixtures.Adapter, Other };
            ConnectionEntry entry;
            using (var dialog = Create())
            {
                dialog.Port.SelectedIndex = 1;
                dialog.BaudRate.Text = "12345";
                dialog.Frame.SelectedItem = "8E1";
                dialog.Address.Text = "17";
                dialog.AnswerTime.Value = 700;
                entry = dialog.Entry;
            }

            using (var dialog = Create(entry: entry))
            {
                Assert.Equal(("COM7", "12345", "8E1", "17", 700m), (dialog.Port.Text, dialog.BaudRate.Text, dialog.Frame.Text, dialog.Address.Text, dialog.AnswerTime.Value));
                Assert.Equal((12345, 17), (dialog.Settings.BaudRate, dialog.Settings.Address));
            }
        });

        [WindowFact]
        public void ShowsDevicesOfEveryKind() => WindowThread.Run(async () =>
        {
            using (var dialog = Create())
            {
                dialog.Scan.PerformClick();
                await WaitForEnd();
                Assert.Equal(new[] { "Previous session: COM7 · 1", "Found: COM7 · 3", "Not identified: COM7 · 12", "Another type: COM7 · 247" }, Show(dialog));
                Assert.Equal("The search has finished. Devices found: 4.", dialog.StatusText);
                Assert.Equal("Devices found", dialog.List.AccessibleName);
                Assert.Empty(_lines.Writes);
                Assert.Equal(0, _lines.OpenPorts);

                // The program chooses none.
                Assert.Null(dialog.Request);
                Assert.False(dialog.Connect.Enabled);
                Assert.Equal("Choose a device.", dialog.DetailsText);
                Assert.Same(dialog.Scan, dialog.AcceptButton);

                Choose(0);
                Assert.Equal("COM7, 38400 8N1, address 1" + Environment.NewLine + "Model: 22 · Firmware: 3.31 · Serial number: SN-0001", dialog.DetailsText);
                Assert.True(dialog.Connect.Enabled);
                Assert.Same(dialog.Connect, dialog.AcceptButton);
                Assert.Same(_workspace.FoundDevices[0].Attempt, dialog.Request.Attempt);
                Choose(2);
                Assert.Contains("It may be of another type", dialog.DetailsText);
                Assert.DoesNotContain("Firmware", dialog.DetailsText);
                Choose(3);
                Assert.Contains("contradicts the description", dialog.DetailsText);

                void Choose(int index) => dialog.List.Items[index].Selected = true;
            }
        });

        [WindowFact]
        public void WhileSearchingDevicesAppearAndOneCanBeChosen() => WindowThread.Run(async () =>
        {
            using (var gate = new ManualResetEventSlim(true))
            using (var dialog = Create())
            {
                _lines.OnRequest = number =>
                {
                    if (number == 30)
                        gate.Reset();
                    gate.Wait(20000);
                };
                dialog.Scan.PerformClick();
                Assert.Equal("&Stop", dialog.Scan.Text);
                await Wait(() => _lines.Requests.Count == 30);
                await Wait(() => dialog.StatusText.Contains("min left"));
                Assert.Matches(@"^COM7, 38400 8N1, address \d+ – at most \d+ min left$", dialog.StatusText);
                Assert.False(dialog.Port.Enabled || dialog.Address.Enabled || dialog.Protocol.Enabled || dialog.AnswerTime.Enabled);
                Assert.True(dialog.List.Items.Count >= 2);
                Assert.False(dialog.Connect.Enabled);
                // Enter must not stop the search.
                Assert.Null(dialog.AcceptButton);
                dialog.List.Items[1].Selected = true;
                Assert.True(dialog.Connect.Enabled);

                dialog.Connect.PerformClick();
                // Not before the port is free.
                Assert.True(dialog.Visible);
                Assert.False(dialog.Connect.Enabled || dialog.Scan.Enabled || dialog.Close.Enabled);
                gate.Set();
                await Wait(() => !dialog.Visible);
                Assert.Equal((DialogResult.OK, 0), (dialog.DialogResult, _lines.OpenPorts));
                Assert.Equal(30, _lines.Requests.Count);
            }
        });

        [WindowTheory]
        [InlineData("stop")]
        [InlineData("escape")]
        [InlineData("close")]
        [InlineData("window")]
        public void StoppingAndClosingWaitForThePort(string way) => WindowThread.Run(async () =>
        {
            using (var gate = new ManualResetEventSlim(false))
            using (var dialog = Create())
            {
                _lines.OnRequest = number => gate.Wait(20000);
                dialog.Scan.PerformClick();
                await Wait(() => _lines.Requests.Count == 1);
                if (way == "stop")
                    dialog.Scan.PerformClick();
                else if (way == "escape")
                    Press(dialog, Keys.Escape);
                else if (way == "close")
                    dialog.Close.PerformClick();
                else
                    ((Form)dialog).Close();
                Assert.False(dialog.Scan.Enabled);
                Assert.True(dialog.Visible);
                Assert.Equal(1, _lines.OpenPorts);
                gate.Set();
                await WaitForEnd();
                Assert.Equal((0, 1), (_lines.OpenPorts, _lines.Requests.Count));
                if (way == "stop" || way == "escape")
                {
                    Assert.True(dialog.Visible);
                    Assert.Equal("The search was stopped. Devices found: 0.", dialog.StatusText);
                    Assert.Equal("&Scan", dialog.Scan.Text);
                    Press(dialog, Keys.Escape);
                }

                await Wait(() => !dialog.Visible);
                Assert.Equal(DialogResult.Cancel, dialog.DialogResult);
            }
        });

        [WindowFact]
        public void ADoubleClickConnects() => WindowThread.Run(async () =>
        {
            using (var dialog = Create())
            {
                dialog.Scan.PerformClick();
                await WaitForEnd();
                dialog.List.Items[1].Selected = true;
                typeof(ListView).GetMethod("OnItemActivate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(dialog.List, new object[] { EventArgs.Empty });
                Assert.False(dialog.Visible);
                Assert.Equal(DialogResult.OK, dialog.DialogResult);
            }
        });

        [WindowFact]
        public void AnotherSearchEmptiesTheList() => WindowThread.Run(async () =>
        {
            using (var dialog = Create())
            {
                dialog.Scan.PerformClick();
                await WaitForEnd();
                dialog.List.Items[0].Selected = true;
                dialog.Address.Text = "3";
                dialog.Scan.PerformClick();
                Assert.Empty(dialog.List.Items);
                Assert.False(dialog.Connect.Enabled);
                await WaitForEnd();
                Assert.Equal(new[] { "Found: COM7 · 3" }, Show(dialog));
            }
        });

        [WindowFact]
        public void TellsWhyNothingWasFound() => WindowThread.Run(async () =>
        {
            var silent = _lines.Add(Other);
            _adapters = new[] { Other };
            using (var dialog = Create())
            {
                dialog.Scan.PerformClick();
                await WaitForEnd();
                Assert.StartsWith("No device answered. Check the cable", dialog.StatusText);
                silent.SetInUse();
                dialog.Scan.PerformClick();
                await WaitForEnd();
                Assert.StartsWith("There is no adapter that can be used", dialog.StatusText);
                Assert.Contains(Environment.NewLine + "COM8: ", dialog.StatusText);
                // What was entered counts again.
                dialog.Address.Text = "x";
                Assert.StartsWith("The address must be", dialog.StatusText);
            }
        });

        [WindowFact]
        public void ADescriptionWithoutAReadableParameterIsTold() => WindowThread.Run(async () =>
        {
            var yaml = "format: 1\ndevice: { id: example.input, revision: 1, name: Input, manufacturer: Example, author: A, source: \"-\", verified: false }\n" +
                       "interfaces:\n  - { id: rs485, type: modbus-rtu, baudRates: [9600], frames: [8N1], factory: { baudRate: 9600, frame: 8N1, address: 1 } }\n" +
                       "identification: none\nparameters:\n  - { id: \"1\", name: Value, address: { modbus: { area: input, register: 1 } }, type: uint16, access: read }\n";
            using (var dialog = Create(description: OnlineFixtures.Describe(yaml)))
            {
                dialog.Scan.PerformClick();
                await WaitForEnd();
                Assert.Equal("The description has no parameter that can be read during a search.", dialog.StatusText);
                Assert.Empty(_lines.Requests);
            }
        });

        [WindowFact]
        public void SeveralInterfacesAreChosenAsProtocol() => WindowThread.Run(() =>
        {
            var yaml = OnlineFixtures.DriveYaml.Replace("\r\n", "\n").Replace("identification:\n",
                "  - id: panel\n    type: modbus-rtu\n    baudRates: [2400]\n    frames: [8N2]\n    addresses: { min: 1, max: 9 }\n    timeoutMs: 900\n" +
                "    factory: { baudRate: 2400, frame: 8N2, address: 1 }\n\nidentification:\n");
            using (var dialog = Create(description: OnlineFixtures.Describe(yaml)))
            {
                Assert.Equal(new[] { "Modbus RTU (rs485)", "Modbus RTU (panel)" }, dialog.Protocol.Items.Cast<string>());
                Assert.Equal(0, dialog.Protocol.SelectedIndex);
                dialog.Protocol.SelectedIndex = 1;
                Assert.Equal(new[] { "Any", "2400" }, dialog.BaudRate.Items.Cast<string>());
                Assert.Equal((10, 900m), (dialog.Address.Items.Count, dialog.AnswerTime.Value));
                Assert.Equal("panel", dialog.Settings.Interface.Id);
                Assert.Null(dialog.Settings.Options.TimeoutMs);
                // The previous session had the other one.
                Assert.StartsWith("The factory settings are tried first", dialog.StatusText);
            }
        });

        [WindowFact]
        public void FollowsAdaptersThatArePluggedInAndOut() => WindowThread.Run(async () =>
        {
            _adapters = new AdapterInfo[0];
            using (var gate = new ManualResetEventSlim(false))
            using (var dialog = Create())
            {
                Assert.StartsWith("There is no serial port", dialog.StatusText);
                Assert.False(dialog.Scan.Enabled);

                _adapters = new[] { DriveFixtures.Adapter, Other };
                await Change();
                Assert.True(dialog.Scan.Enabled);
                dialog.Port.SelectedIndex = 2;

                _adapters = new[] { Other };
                await Change();
                Assert.Same(Other, Assert.Single(dialog.Settings.Adapters));
                Assert.Equal(1, dialog.Port.SelectedIndex);

                _adapters = new[] { DriveFixtures.Adapter };
                await Change("COM8 – USB-SERIAL CH340");
                Assert.Equal(0, dialog.Port.SelectedIndex);

                // Not while searching.
                dialog.Port.SelectedIndex = 1;
                _lines.OnRequest = number => gate.Wait(20000);
                dialog.Scan.PerformClick();
                await Wait(() => _lines.Requests.Count == 1);
                _adapters = new[] { Other };
                NativeMethods.SendDeviceChange(dialog);
                await Task.Delay(600);
                Assert.Equal("COM7", dialog.Port.Text);
                dialog.Scan.PerformClick();
                gate.Set();
                await WaitForEnd();
                await Wait(() => dialog.Port.Items.Contains("COM8 – USB-SERIAL CH340"));
                Assert.Equal("Any", dialog.Port.Text);

                async Task Change(string gone = null)
                {
                    NativeMethods.SendDeviceChange(dialog);
                    await Wait(() => dialog.Port.Items.Count == _adapters.Count + 1 && (gone == null || !dialog.Port.Items.Contains(gone)));
                }
            }
        });

        [WindowFact]
        public void TheListStaysWhenTheDialogComesAgain() => WindowThread.Run(async () =>
        {
            using (var dialog = Create())
            {
                dialog.Scan.PerformClick();
                await WaitForEnd();
            }

            using (var dialog = Create())
            {
                Assert.Equal(4, dialog.List.Items.Count);
                Assert.False(dialog.Connect.Enabled);
            }
        });

        /// <summary>The signs differ in their shape and not only in colour (FR-015b).</summary>
        [Theory]
        [InlineData(32)]
        [InlineData(64)]
        public void EveryKindHasItsOwnPicture(int size)
        {
            var pictures = Enum.GetValues(typeof(DeviceKind)).Cast<DeviceKind>().Select(k =>
            {
                using (var bitmap = DeviceList.Draw(k, size))
                    return string.Concat(from x in Enumerable.Range(0, size) from y in Enumerable.Range(0, size) select bitmap.GetPixel(x, y).GetBrightness() < 0.5f ? 1 : 0);
            }).ToList();
            Assert.Equal(pictures.Count, pictures.Distinct().Count());
            Assert.All(pictures, p => Assert.Contains("1", p));
        }

        [WindowFact]
        public void ListsDescriptionsWithTheirProblems() => WindowThread.Run(() =>
        {
            AppText.SetLanguage("en");
            var damaged = Path.Combine(Folder, "damaged.yaml");
            File.WriteAllText(damaged, "format: 1\nnothing: 2\n");
            using (var dialog = AppFixtures.Place(new ChooseDescriptionDialog(new[] { DescriptionCatalog.Read(damaged), _drive }, owner => null)))
            {
                dialog.Show();
                // The first one that can be used.
                Assert.Same(_drive, dialog.Chosen);
                Assert.True(dialog.Accept.Enabled);
                Assert.Equal("", dialog.ProblemsText);
                dialog.AddFile();
                Assert.Equal(2, dialog.List.Items.Count);

                dialog.List.Items[0].Selected = true;
                Assert.Null(dialog.Chosen);
                Assert.False(dialog.Accept.Enabled);
                Assert.Contains("damaged.yaml", dialog.ProblemsText);
            }
        });

        [WindowFact]
        public void ADescriptionCanBeChosenWhenThereIsNone() => WindowThread.Run(() =>
        {
            AppText.SetLanguage("en");
            var file = Path.Combine(Folder, "drive.yaml");
            File.WriteAllText(file, OnlineFixtures.DriveYaml);
            using (var dialog = AppFixtures.Place(new ChooseDescriptionDialog(new DescriptionEntry[0], owner => file)))
            {
                dialog.Show();
                Assert.StartsWith("The program has no descriptions", dialog.HeadingText);
                Assert.False(dialog.Accept.Enabled);
                dialog.AddFile();
                Assert.Equal("example.drive22", dialog.Chosen.Description.Device.Id);
                Assert.True(dialog.Accept.Enabled);
            }
        });
    }
}
