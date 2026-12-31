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
    /// <summary>Converters of other manufacturers in the windows (user story 5, specs/004-modbus-router/contracts/screens.md).</summary>
    [Collection(nameof(WindowTests))]
    public class ConverterDialogTests : TemporaryFolder
    {
        private const string Name = "converter 127.0.0.1";
        private const string UnknownKind = "The kind of the converter is not known until a device answers.";

        private readonly SimulatedLines _lines = new SimulatedLines();
        private readonly SimulatedDevice _drive;
        private readonly DescriptionEntry _description = OnlineFixtures.Describe(OnlineFixtures.DriveYaml);

        /// <summary>Whether a router was expected, for each question.</summary>
        private readonly List<bool> _asked = new List<bool>();

        private bool _agrees = true;

        public ConverterDialogTests()
        {
            _drive = _lines.AddDrive(_lines.Add("COM5"), DriveFixtures.Settings, "A");
            AppText.SetLanguage("en");
        }

        private ProgramSettings Settings => ProgramSettings.Load(Path.Combine(Folder, "x.ini"));

        private void Run(RouteKind kind, RouteDirection direction, Func<ConvertedWorkspace, Task> test, params string[] statement) => WindowThread.Run(async () =>
        {
            using (var converted = new ConvertedWorkspace(_lines, kind, direction, statement))
            {
                converted.Converter.Start();
                await test(converted);
            }
        });

        private static async Task Wait(Func<bool> condition)
        {
            for (var i = 0; i < 2000 && !condition(); i++)
                await Task.Delay(10);
            Assert.True(condition());
        }

        private ConnectionDialog Create(ConvertedWorkspace converted, ProgramSettings settings = null)
        {
            var dialog = AppFixtures.Place(new ConnectionDialog(converted.Workspace, converted.Workspace.GetProposal(settings ?? Settings, _description)));
            dialog.Show();
            Answer(dialog);
            return dialog;
        }

        private void Answer(ConnectionDialog dialog) => dialog.AskConverter = (identity, isRouterExpected) =>
        {
            _asked.Add(isRouterExpected);
            return _agrees;
        };

        private static void Enter(ConnectionDialog dialog, ConvertedWorkspace converted)
        {
            var route = converted.Converter.Route;
            dialog.Route.Mode.SelectedIndex = route.Direction == RouteDirection.Waits ? 2 : 1;
            dialog.Route.HostField.Text = route.Host;
            dialog.Route.PortField.Text = route.Port.ToString();
            dialog.Address.Text = "1";
            dialog.AnswerTime.Value = 100;
            dialog.Repetitions.Value = 0;
        }

        private static async Task Open(ConnectionDialog dialog, ConvertedWorkspace converted)
        {
            Enter(dialog, converted);
            dialog.Route.OpenButton.PerformClick();
            await Wait(() => converted.Workspace.RouteState == RouteState.Open && converted.Workspace.Operation == WorkspaceOperation.None);
        }

        private static async Task Scan(ConnectionDialog dialog)
        {
            dialog.Scan.PerformClick();
            await Wait(() => dialog.Scan.Enabled && dialog.Scan.Text == "&Scan");
        }

        private static string GetTexts(Control control) => control.Text + "\n" + string.Join("\n", control.Controls.Cast<Control>().Select(GetTexts));

        /// <summary>
        /// The whole way of a user: agreement, search without ports, frames, both ways of writing, report, and what is remembered
        /// (FR-006, FR-021, FR-021a, FR-021c).
        /// </summary>
        [WindowTheory]
        [InlineData(RouteKind.Translating, RouteDirection.Calls)]
        [InlineData(RouteKind.Translating, RouteDirection.Waits)]
        [InlineData(RouteKind.Transparent, RouteDirection.Calls)]
        [InlineData(RouteKind.Transparent, RouteDirection.Waits)]
        public void WorksWithAConverter(RouteKind kind, RouteDirection direction) => Run(kind, direction, async converted =>
        {
            var isTranslating = kind == RouteKind.Translating;
            var kindText = isTranslating ? "The converter translates between Modbus TCP and Modbus RTU." : "The converter passes Modbus RTU on unchanged.";
            var path = Path.Combine(Folder, "drive.dpar");
            OnlineFixtures.WriteDriveFile(path, _drive);
            var settings = Settings;
            settings.Key = RouterKey.Create();
            var workspace = converted.Workspace;
            var dialogs = new TestDialogs
            {
                OnSearch = async dialog =>
                {
                    Answer(dialog);
                    dialog.Route.KeyField.Text = "";
                    await Open(dialog, converted);
                    Assert.Equal(new[] { false }, _asked);
                    Assert.Equal("Unknown converter at 127.0.0.1", dialog.Route.IdentityText);
                    Assert.Equal("Close connection", dialog.Route.OpenButton.Text);
                    Assert.StartsWith(UnknownKind, dialog.StatusText);
                    Assert.Contains("only read", dialog.StatusText);
                    // What is set in the converter cannot be chosen here.
                    Assert.Equal(("(set in the converter)", "–", "–"), (dialog.Port.Text, dialog.BaudRate.Text, dialog.Frame.Text));
                    Assert.Equal((1, 1, 1), (dialog.Port.Items.Count, dialog.BaudRate.Items.Count, dialog.Frame.Items.Count));
                    Assert.False(dialog.Port.Enabled || dialog.BaudRate.Enabled || dialog.Frame.Enabled);
                    Assert.True(dialog.Address.Enabled && dialog.Scan.Enabled);

                    await Scan(dialog);
                    Assert.Equal(Name + " · 1", Assert.Single(dialog.List.Items.Cast<ListViewItem>()).Text);
                    dialog.List.Items[0].Selected = true;
                    Assert.StartsWith(Name + ", address 1", dialog.DetailsText);
                    dialog.AnswerTime.Value = 500;
                    dialog.Connect.PerformClick();
                }
            };
            using (var form = AppFixtures.Place(new MainForm(settings, dialogs, null, workspace)))
            {
                form.Show();
                await form.OpenFile(path);
                await form.Connect();
                Assert.Equal(ConnectionState.Online, workspace.Connection);
                Assert.Contains(Name + ", address 1", form.SourceText);
                Assert.DoesNotContain("38400", form.SourceText);
                Assert.Equal((kind, null, null), (settings.Route.Kind, settings.Port, settings.Key));
                using (var frames = AppFixtures.Place(new FramesWindow(() => workspace.Frames, () => workspace.Attempt?.Adapter)))
                {
                    frames.Show();
                    Assert.EndsWith(" – " + Name, frames.Text);
                    Assert.Equal(isTranslating, frames.Remark.Visible);
                    Assert.StartsWith("The converter gets the requests in the form of Modbus TCP.", frames.Remark.Text);
                }

                var restore = await workspace.PlanRestore("1.0");
                using (var ask = AppFixtures.Place(new WritePlanDialog(restore)))
                {
                    ask.Show();
                    Assert.Contains(Name + ", address 1", ask.HeadingText);
                    Assert.Contains(Decision.ConverterAccepted, ask.Decisions.Keys);
                    Assert.False(ask.Decisions[Decision.ConverterAccepted].Checked);
                    Assert.StartsWith("The converter may answer from its memory", ask.Decisions[Decision.ConverterAccepted].Text);
                }

                var row = OnlineFixtures.Find(workspace, "F1.01");
                workspace.SetVisible(new[] { row });
                await Wait(() => workspace.Values.Get(row).State == RowState.Normal);
                using (var ask = AppFixtures.Place(new ChangeValueDialog(await workspace.PlanChange(row, RawValue.FromInteger(3)))))
                {
                    ask.Show();
                    var box = ask.Decisions[Decision.ConverterAccepted];
                    Assert.Equal((false, false), (box.Checked, ask.Accept.Enabled));
                    Assert.StartsWith("The converter may answer from its memory", box.Text);
                    box.Checked = true;
                    Assert.True(ask.Accept.Enabled);
                    ask.Accept.PerformClick();
                    var report = await workspace.Execute(ask.Confirmation);
                    Assert.Equal(ChangeEnd.Finished, report.End);
                    using (var told = AppFixtures.Place(new WriteReportDialog(report)))
                    {
                        told.Show();
                        Assert.Contains(Name + ", address 1", GetTexts(told));
                        Assert.Equal(isTranslating, GetTexts(told).Contains("The values were read again through a converter."));
                        Assert.Equal(isTranslating, GetTexts(told).Contains("Written and confirmed by the converter."));
                    }
                }

                // Once for a connection.
                using (var ask = AppFixtures.Place(new ChangeValueDialog(await workspace.PlanChange(row, RawValue.FromInteger(4)))))
                    Assert.Empty(ask.Decisions);
                await form.Disconnect();
            }

            // The next run of the program knows the way and the kind, but the agreement was only for this one.
            settings.Save();
            converted.StartAgain();
            using (var dialog = Create(converted, Settings))
            {
                Assert.Equal((direction == RouteDirection.Waits ? 2 : 1, converted.Converter.Route.Port.ToString(), ""), (dialog.Route.Mode.SelectedIndex, dialog.Route.PortField.Text, dialog.Route.KeyField.Text));
                Assert.Equal(kind, dialog.Entry.Route.Kind);
                dialog.Route.OpenButton.PerformClick();
                await Wait(() => converted.Workspace.RouteState == RouteState.Open && dialog.Route.OpenButton.Enabled);
                // The settings of the converter may be others now, so the kind of the last time only comes first.
                Assert.StartsWith(UnknownKind, dialog.StatusText);
                Assert.Equal(kind, converted.Workspace.GetAdapters()[0].Route.Kind);
                dialog.Address.Text = "1";
                await Scan(dialog);
                Assert.Single(dialog.List.Items);
                using (var other = Create(converted, Settings))
                    Assert.StartsWith(kindText, other.StatusText);
            }

            Assert.Equal(new[] { false, false }, _asked);
        });

        /// <summary>What it tells about itself is only told on, and its line in the window has a limit.</summary>
        [WindowFact]
        public void TheConverterIsNamed() => Run(RouteKind.Translating, RouteDirection.Calls, async converted =>
        {
            using (var dialog = Create(converted))
            {
                await Open(dialog, converted);
                Assert.Equal("Converter “Fictional Gate-1 3.2” at 127.0.0.1, according to its own statement", dialog.Route.IdentityText);
                Assert.StartsWith("The converter translates between Modbus TCP and Modbus RTU.", dialog.StatusText);
                await Scan(dialog);
                Assert.Equal("Fictional Gate-1 · 1", dialog.List.Items[0].Text);
            }
        }, "Fictional", "Gate-1", "3.2");

        /// <summary>FR-006 of feature 006: no question that leads to nothing, but the reason; and nothing is sent.</summary>
        [WindowFact]
        public void OvenDoesNotWorkWithAConverter() => Run(RouteKind.Transparent, RouteDirection.Calls, async converted =>
        {
            const string reason = "This protocol works only directly or through the router of this program, not through a converter of another manufacturer.";
            var oven = OnlineFixtures.Describe(DescriptionFixtures.FileText("aqteck.tpm138-oven.yaml"));
            ConnectionDialog CreateOven()
            {
                var dialog = AppFixtures.Place(new ConnectionDialog(converted.Workspace, converted.Workspace.GetProposal(Settings, oven)));
                dialog.Show();
                Answer(dialog);
                return dialog;
            }

            using (var dialog = CreateOven())
            {
                var route = converted.Converter.Route;
                dialog.Route.Mode.SelectedIndex = 1;
                dialog.Route.HostField.Text = route.Host;
                dialog.Route.PortField.Text = route.Port.ToString();
                dialog.Route.OpenButton.PerformClick();
                await Wait(() => converted.Calls.Count == 1 && converted.Workspace.Operation == WorkspaceOperation.None && dialog.StatusText == reason);
                Assert.Equal(RouteState.Closed, converted.Workspace.RouteState);
                Assert.False(dialog.Scan.Enabled);
                Assert.True(dialog.Route.OpenButton.Enabled);
                Assert.Empty(_asked);
            }

            // It was connected for a device with Modbus.
            using (var dialog = Create(converted))
                await Open(dialog, converted);
            Assert.Single(_asked);
            using (var dialog = CreateOven())
            {
                Assert.Equal(reason, dialog.StatusText);
                Assert.False(dialog.Scan.Enabled);
                Assert.Null(dialog.Settings);
                Assert.Equal((true, "Close connection"), (dialog.Route.OpenButton.Enabled, dialog.Route.OpenButton.Text));
                dialog.Route.OpenButton.PerformClick();
                Assert.Equal(RouteState.Closed, converted.Workspace.RouteState);
            }

            Assert.Empty(_lines.Requests);
        });

        /// <summary>A greeting can have any length and line ends.</summary>
        [WindowFact]
        public void ALongGreetingIsShortened() => WindowThread.Run(async () =>
        {
            using (var converted = new ConvertedWorkspace(_lines, RouteKind.Transparent))
            {
                converted.Converter.Greeting = Encoding.ASCII.GetBytes("Example\r\n" + new string('x', 200));
                converted.Converter.Start();
                using (var dialog = Create(converted))
                {
                    await Open(dialog, converted);
                    Assert.Matches("^Converter “Example +x{30,34}…” at 127.0.0.1, according to its own statement$", dialog.Route.IdentityText);
                }
            }
        });

        /// <summary>FR-021a: what is missing and what is dangerous is told before the first use, and Enter does not accept it.</summary>
        [WindowTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheQuestionTellsWhatIsMissing(bool isRouterExpected) => WindowThread.Run(() =>
        {
            var route = new Route(RouteDirection.Calls, "hall3", 502, RouteKind.Unknown);
            using (var dialog = AppFixtures.Place(new ConverterDialog(OnlineFixtures.UnknownConverter, route, isRouterExpected)))
            {
                dialog.Show();
                foreach (var text in new[] { "not a router of this program", "Unknown converter at hall3", "neither protected nor encrypted", "Not available: a list of its ports", "its own tools" })
                    Assert.Contains(text, dialog.QuestionText);
                Assert.Equal(isRouterExpected, dialog.QuestionText.StartsWith("A router of this program was expected here, but somebody else answers."));
                Assert.Equal((dialog.CancelButton, "Cancel", DialogResult.Cancel), (dialog.AcceptButton, ((Button)dialog.AcceptButton).Text, dialog.AcceptButton.DialogResult));
                Assert.Same(dialog.AcceptButton, dialog.ActiveControl);
                Assert.Equal("&Use the converter", dialog.Accept.Text);
            }
        });

        /// <summary>With the real question, which stands in front of the dialog.</summary>
        [WindowFact]
        public void TheQuestionDecides() => Run(RouteKind.Transparent, RouteDirection.Calls, async converted =>
        {
            using (var dialog = AppFixtures.Place(new ConnectionDialog(converted.Workspace, converted.Workspace.GetProposal(Settings, _description))))
            using (var timer = new Timer { Interval = 20 })
            {
                var agrees = false;
                var asked = 0;
                timer.Tick += (sender, e) =>
                {
                    var question = Application.OpenForms.OfType<ConverterDialog>().SingleOrDefault();
                    if (question == null)
                        return;
                    asked++;
                    Assert.Same(dialog, question.Owner);
                    if (agrees)
                        question.Accept.PerformClick();
                    else
                        question.Close();
                };
                timer.Start();
                dialog.Show();
                Enter(dialog, converted);
                dialog.Route.OpenButton.PerformClick();
                await Wait(() => asked == 1 && converted.Workspace.Operation == WorkspaceOperation.None);
                Assert.Equal(RouteState.Closed, converted.Workspace.RouteState);
                Assert.Equal("The other side is not a router of this program.", dialog.StatusText);
                Assert.Equal((true, true, false), (dialog.Route.OpenButton.Enabled, dialog.Route.HostField.Enabled, dialog.Scan.Enabled));

                agrees = true;
                dialog.Route.OpenButton.PerformClick();
                await Wait(() => asked == 2 && converted.Workspace.RouteState == RouteState.Open);
            }
        });

        /// <summary>Somebody may stand in the place of the router.</summary>
        [WindowFact]
        public void AnExpectedRouterIsASeparateQuestion() => Run(RouteKind.Transparent, RouteDirection.Calls, async converted =>
        {
            using (var dialog = Create(converted))
            {
                dialog.Route.KeyField.Text = RouterKey.Create().Text;
                Assert.Equal("", dialog.Route.IdentityText);
                await Open(dialog, converted);
                Assert.Equal(new[] { true }, _asked);
                _agrees = false;
                dialog.Route.OpenButton.PerformClick();
                dialog.Route.OpenButton.PerformClick();
                await Wait(() => _asked.Count == 2 && converted.Workspace.Operation == WorkspaceOperation.None);
                Assert.Equal((RouteState.Closed, true), (converted.Workspace.RouteState, _asked[1]));
            }
        });

        [WindowFact]
        public void ARouterWithoutAKeyAsksForIt() => WindowThread.Run(async () =>
        {
            using (var routed = new RoutedWorkspace(_lines, new SimulatedLines()))
            using (var dialog = AppFixtures.Place(new ConnectionDialog(routed.Workspace, routed.Workspace.GetProposal(Settings, _description))))
            {
                dialog.Show();
                Answer(dialog);
                dialog.Route.Mode.SelectedIndex = 1;
                dialog.Route.HostField.Text = routed.Route.Host;
                dialog.Route.PortField.Text = routed.Route.Port.ToString();
                dialog.Route.OpenButton.PerformClick();
                await Wait(() => routed.Calls.Count == 1 && routed.Workspace.Operation == WorkspaceOperation.None);
                Assert.Equal("This is a router of this program. Enter the key that it shows.", dialog.StatusText);
                Assert.Empty(_asked);
                dialog.Route.KeyField.Text = routed.Key.Text;
                dialog.Route.OpenButton.PerformClick();
                await Wait(() => routed.Workspace.RouteState == RouteState.Open);
                Assert.StartsWith("Router “Hall 3”", dialog.Route.IdentityText);
            }
        });

        /// <summary>Speed and frame that were entered for a line come back, also in another language.</summary>
        [WindowFact]
        public void WhatWasEnteredForALineStays() => Run(RouteKind.Transparent, RouteDirection.Calls, async converted =>
        {
            using (var dialog = Create(converted))
            {
                dialog.BaudRate.Text = "12345";
                dialog.Frame.SelectedItem = "8N1";
                await Open(dialog, converted);
                Assert.Equal(("–", "–"), (dialog.BaudRate.Text, dialog.Frame.Text));
                Assert.Equal((null, null, 1), (dialog.Settings.BaudRate, dialog.Settings.Frame, dialog.Settings.Address));
                AppText.SetLanguage("de");
                Assert.Equal(("–", "–", 1), (dialog.BaudRate.Text, dialog.Frame.Text, dialog.Port.Items.Count));
                AppText.SetLanguage("en");
                dialog.Route.OpenButton.PerformClick();
                Assert.Equal((RouteState.Closed, "12345", "8N1", "Any", "1"), (converted.Workspace.RouteState, dialog.BaudRate.Text, dialog.Frame.Text, dialog.Port.Text, dialog.Address.Text));
                Assert.True(dialog.Port.Enabled && dialog.BaudRate.Enabled && dialog.Frame.Enabled);
                Assert.Equal((12345, "8N1"), (dialog.Settings.BaudRate, dialog.Settings.Frame.ToString()));
            }
        });

        /// <summary>FR-021b: the settings of the converter may be the reason, and only its own tools can change them.</summary>
        [WindowFact]
        public void NothingFoundRefersToTheConverter() => Run(RouteKind.Transparent, RouteDirection.Calls, async converted =>
        {
            _drive.IsAbsent = true;
            using (var dialog = Create(converted))
            {
                await Open(dialog, converted);
                await Scan(dialog);
                Assert.StartsWith("No device answered through the converter. Check the speed, character format and kind that are set in it, with its own tools", dialog.StatusText);
                Assert.Empty(dialog.List.Items);
            }
        });

        /// <summary>Only the converter can make the new connection for the other kind.</summary>
        [WindowFact]
        public void ACallingConverterHasToCallAgain() => Run(RouteKind.Translating, RouteDirection.Waits, async converted =>
        {
            using (var dialog = Create(converted))
            {
                await Open(dialog, converted);
                converted.Converter.IsResting = true;
                dialog.Scan.PerformClick();
                await Wait(() => dialog.StatusText.StartsWith("The converter has to call again"));
                Assert.Contains("port " + converted.Converter.Route.Port + ": 192.168.1.20, 10.8.0.3", dialog.StatusText);
                Assert.Equal("&Stop", dialog.Scan.Text);
                converted.Converter.IsResting = false;
                await Wait(() => dialog.Scan.Enabled && dialog.Scan.Text == "&Scan");
                Assert.Single(dialog.List.Items);
                Assert.DoesNotContain("call again", dialog.StatusText);
            }
        });

        /// <summary>FR-021d: nobody but the user changes the converter, so a changed speed ends the work with the device.</summary>
        [WindowTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void CommunicationSettingsNeedTheToolsOfTheConverter(bool isConverter) => WindowThread.Run(() =>
        {
            const string Warning = "Afterwards the converter has to be changed by hand, with its own tools";
            using (var dialog = AppFixtures.Place(new ChangeValueDialog(LayoutTests.CreateChange("F0.23", isConverter))))
            {
                dialog.Show();
                Assert.Equal(isConverter, dialog.QuestionText.Contains(Warning));
            }

            using (var dialog = AppFixtures.Place(new ChangeValueDialog(LayoutTests.CreateChange("F1.01", isConverter))))
                Assert.DoesNotContain(Warning, dialog.QuestionText);
            using (var dialog = AppFixtures.Place(new WritePlanDialog(WriteDialogTests.CreatePlan(Folder, isConverter))))
            {
                dialog.Show();
                Assert.Equal(isConverter, dialog.Decisions.ContainsKey(Decision.ConverterAccepted));
                Assert.DoesNotContain(Warning, GetRemarks(dialog.Grid));
                dialog.Kinds[ExclusionReason.Communication].Checked = true;
                Assert.Equal(isConverter, GetRemarks(dialog.Grid).Contains(Warning));
            }
        });

        private static string GetRemarks(PlanGrid grid) => string.Join("\n", grid.Rows.Cast<DataGridViewRow>().SelectMany(r => r.Cells.Cast<DataGridViewCell>()).Select(c => c.Value as string));
    }
}
