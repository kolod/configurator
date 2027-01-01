using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Bridge;
using Configurator.Core.Agents;
using Configurator.Core.Archives;
using Configurator.Core.Bridging;
using Configurator.Core.Interfaces;
using Configurator.Core.Communication;
using Configurator.Core.Resources;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Agents;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Configurator.Router;
using Xunit;
using static Configurator.App.Tests.LayoutCheck;
using OpenResult = Configurator.Core.Workspaces.OpenResult;

namespace Configurator.App.Tests
{
    /// <summary>No text is cut off in any language, at normal and at double size, also in the smallest window (SC-010).</summary>
    [Collection(nameof(WindowTests))]
    public class LayoutTests : TemporaryFolder
    {
        /// <summary>Every window of the program, some with several contents; a new one is added here.</summary>
        internal static readonly Dictionary<string, Func<string, Form>> Windows = new Dictionary<string, Func<string, Form>>
        {
            ["Main"] = folder => new MainForm(ProgramSettings.Load(Path.Combine(folder, ProgramSettings.FileName)), new TestDialogs()),
            ["Problems"] = folder => new ProblemsDialog(OpenDamaged(folder), "a-long-name-of-a-file-that-is-still-open.dpar"),
            ["Error"] = folder => new ErrorDialog(ErrorDialog.Describe(new InvalidOperationException("Example"))),
            ["About"] = folder => new AboutDialog(),
            ["Connection"] = CreateConnection,
            ["Connection (router)"] = folder => CreateRouted(folder, false),
            ["Connection (wait)"] = folder => CreateRouted(folder, false, RouteDirection.Waits),
            ["Connection (waiting again)"] = CreateWaiting,
            ["Connection (router has called)"] = folder => CreateRouted(folder, true, RouteDirection.Waits),
            ["Connection (router, connected)"] = folder => CreateRouted(folder, true),
            ["Connection (converter)"] = folder => CreateConverted(folder, RouteDirection.Calls),
            ["Connection (converter has called)"] = folder => CreateConverted(folder, RouteDirection.Waits),
            ["Converter"] = folder => new ConverterDialog(OnlineFixtures.NamedConverter, LongRoute, false),
            ["Converter (router expected)"] = folder => new ConverterDialog(OnlineFixtures.NamedConverter, LongRoute, true),
            ["ChooseDescription"] = folder => new ChooseDescriptionDialog(new[] { OnlineFixtures.Describe(OnlineFixtures.DriveYaml), DescriptionCatalog.Read(folder) }, owner => null),
            ["DeviceFound"] = folder => new DeviceFoundDialog(DriveFixtures.Drive, OnlineTests.CompareWithOther()),
            ["OtherDescription"] = folder => new OtherDescriptionDialog("a-long-name-of-a-file-with-another-description.dpar"),
            ["Save"] = folder => new SaveDialog(SaveDialogTests.CreateOffer(folder, isMeasuredMissing: true), null),
            ["UpdateLast"] = folder => new UpdateLastDialog(SaveDialogTests.CreateOffer(folder), false),
            ["IncompleteReading"] = folder => new IncompleteReadingDialog(SaveDialogTests.CreateOffer(folder), ReadEnd.DeviceLost),
            ["IncompleteReading (measured)"] = folder => new IncompleteReadingDialog(SaveDialogTests.CreateMeasuredOffer(), ReadEnd.DeviceLost),
            ["Compare"] = folder => new CompareDialog(CompareTests.CreateOffer(folder), owner => null),
            ["WritePlan"] = folder => new WritePlanDialog(WriteDialogTests.CreatePlan(folder)),
            ["WritePlan (converter)"] = folder => new WritePlanDialog(WriteDialogTests.CreatePlan(folder, true)),
            ["Proposal"] = folder =>
            {
                var (server, proposal, plan) = ProposalFixtures.GetRich();
                return new ProposalDialog(server, proposal, plan);
            },
            ["FileProposal"] = folder => CreateFileProposal(FileChangeKind.Description),
            ["FileProposal (values)"] = folder => CreateFileProposal(FileChangeKind.Values),
            ["MissingProtection"] = folder => new MissingProtectionDialog("a-long-name-of-a-file-from-an-agent.dpar", ProposalFixtures.GetFile(FileChangeKind.Description).Plan.Losses),
            ["WriteReport"] = folder => new WriteReportDialog(WriteDialogTests.CreateReport(folder)),
            ["WriteReport (converter)"] = folder => new WriteReportDialog(WriteDialogTests.CreateReport(folder, true)),
            ["Unsaved"] = folder => new UnsavedDialog(PendingLoss.LoadedValues | PendingLoss.OfflineEdits),
            ["ChangeValue"] = folder => new ChangeValueDialog(EditingTests.CreatePlan()),
            ["ChangeValue (converter)"] = folder => new ChangeValueDialog(CreateChange("F0.23", true)),
            ["GoingOffline"] = folder => new GoingOfflineDialog(EditingTests.CreateChanged(), GoingOfflineReason.LeavingLost),
            ["AgentSettings"] = CreateAgentSettings,
            ["AgentLog"] = folder => new AgentLogDialog(CreateAgentLog(folder)),
            ["AgentLog (missing)"] = folder => new AgentLogDialog(Path.Combine(folder, "missing.jsonl")),
            ["AgentAccess"] = folder => CreateAgentAccess(folder),
            ["AgentAccess (bridge)"] = folder =>
            {
                var dialog = CreateAgentAccess(folder);
                dialog.KindList.SelectedIndex = 1;
                dialog.BridgeHostField.Text = "not a name";
                return dialog;
            },
            ["AgentAccess (wrong folder)"] = folder =>
            {
                var dialog = CreateAgentAccess(folder);
                dialog.ChoosePath = path => folder;
                dialog.FolderButton.PerformClick();
                // Only a window that is shown has buttons that can be clicked.
                dialog.Shown += (sender, e) => dialog.FolderButton.PerformClick();
                return dialog;
            },
            ["Question"] = folder => new QuestionForm("Save_Question", "Button_Replace", Path.Combine(folder, "settings.json")),
            ["FramesWindow"] = folder => new FramesWindow(() => null, () => null),
            ["FramesWindow (converter)"] = folder => new FramesWindow(() => null, () => OnlineFixtures.ConverterAdapter)
        };

        public static IEnumerable<object[]> Cases =>
            from window in Windows.Keys from language in TextTables.Languages from scale in new[] { 1, 2 } select new object[] { window, language, scale };

        private static FileProposalDialog CreateFileProposal(FileChangeKind kind)
        {
            var (server, proposal, plan) = ProposalFixtures.GetFile(kind);
            return new FileProposalDialog(server, proposal, plan, server.BackupFolder);
        }

        private static readonly Route LongRoute = new Route(RouteDirection.Calls, "converter-in-the-switch-room.example.org", 502, RouteKind.Translating);

        /// <summary>One value; the port is closed already.</summary>
        internal static ChangePlan CreateChange(string key, bool isConverter)
        {
            var device = DriveFixtures.Create();
            using (var session = isConverter ? OnlineFixtures.OpenByConverter(device) : DriveFixtures.Open(device))
                return ChangeFixtures.Plan(session, (key, 2));
        }

        /// <summary>With devices of all kinds in the list.</summary>
        internal static ConnectionDialog CreateConnection(string folder)
        {
            var workspace = OnlineFixtures.Create(OnlineFixtures.CreateKinds());
            var proposal = workspace.GetProposal(OnlineFixtures.Remember(ProgramSettings.Load(Path.Combine(folder, "x.ini"))), OnlineFixtures.Describe(OnlineFixtures.DriveYaml));
            workspace.Search(new SearchRequest(proposal, proposal.Interface, workspace.GetAdapters()));
            OnlineFixtures.Run(workspace);
            Assert.Equal(4, workspace.FoundDevices.Select(d => d.Kind).Distinct().Count());
            return new ConnectionDialog(workspace, proposal);
        }

        private static string CreateAgentLog(string folder)
        {
            var path = Path.Combine(folder, "agent-2026-12-31-001.jsonl");
            File.WriteAllText(path, "{\"event\":\"start\"}\n");
            return path;
        }

        private static AgentAccessDialog CreateAgentAccess(string folder)
        {
            var settings = ProgramSettings.Load(Path.Combine(folder, "x.ini")).Agents;
            return new AgentAccessDialog(new AgentServer(new Workspace(), settings, () => new DescriptionEntry[0], "1.0"), settings, () => new[] { AgentAccessSettings.ThisComputer, "192.168.100.200" });
        }

        /// <summary>The form belongs to the bridge too, whose settings are as good as any.</summary>
        private static AgentSettingsForm CreateAgentSettings(string folder)
        {
            var settings = BridgeSettings.Load(Path.Combine(folder, "x.ini"));
            Assert.True(settings.Prepare());
            return new AgentSettingsForm(settings);
        }

        /// <summary>With a router that has a long name.</summary>
        private static ConnectionDialog CreateRouted(string folder, bool isConnected, RouteDirection direction = RouteDirection.Calls)
        {
            var lines = new SimulatedLines();
            lines.Add("COM12");
            var routed = new RoutedWorkspace(lines, new SimulatedLines(), direction);
            var settings = OnlineFixtures.Remember(ProgramSettings.Load(Path.Combine(folder, "x.ini")));
            settings.Route = routed.Route;
            settings.Key = routed.Key;
            if (isConnected)
            {
                var opening = routed.Workspace.OpenRoute(routed.Route, routed.Key);
                for (var i = 0; i < 2000 && !opening.IsCompleted; i++)
                {
                    Application.DoEvents();
                    Thread.Sleep(5);
                }

                Assert.True(opening.Result.Succeeded);
            }

            var dialog = new ConnectionDialog(routed.Workspace, routed.Workspace.GetProposal(settings, OnlineFixtures.Describe(OnlineFixtures.DriveYaml)));
            dialog.Disposed += (sender, e) => routed.Dispose();
            return dialog;
        }

        /// <summary>With the consent of the user; the kind is not known.</summary>
        private static ConnectionDialog CreateConverted(string folder, RouteDirection direction)
        {
            var lines = new SimulatedLines();
            lines.Add("COM12");
            var converted = new ConvertedWorkspace(lines, RouteKind.Transparent, direction);
            converted.Converter.Greeting = System.Text.Encoding.ASCII.GetBytes(new string('W', 60));
            converted.Converter.Start();
            var opening = converted.Workspace.OpenRoute(converted.Converter.Route, null, (identity, isRouterExpected) => true);
            for (var i = 0; i < 2000 && !opening.IsCompleted; i++)
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }

            Assert.True(opening.Result.Succeeded);
            var settings = ProgramSettings.Load(Path.Combine(folder, "x.ini"));
            var dialog = new ConnectionDialog(converted.Workspace, converted.Workspace.GetProposal(settings, OnlineFixtures.Describe(OnlineFixtures.DriveYaml)));
            dialog.Disposed += (sender, e) => converted.Dispose();
            return dialog;
        }

        /// <summary>After a loss: it waits as soon as it is shown.</summary>
        private static ConnectionDialog CreateWaiting(string folder)
        {
            var lines = new SimulatedLines();
            lines.Add("COM12");
            var routed = new RoutedWorkspace(lines, new SimulatedLines(), RouteDirection.Waits);
            routed.StopRouter();
            var settings = OnlineFixtures.Remember(ProgramSettings.Load(Path.Combine(folder, "x.ini")));
            settings.Key = routed.Key;
            var description = OnlineFixtures.Describe(OnlineFixtures.DriveYaml);
            var lost = OnlineFixtures.Direct(description, adapter: new AdapterInfo("COM12", null, null, null, "USB Serial Port", routed.Route));
            var dialog = new ConnectionDialog(routed.Workspace, routed.Workspace.GetProposal(settings, description), null, lost);
            dialog.Disposed += (sender, e) => routed.Dispose();
            return dialog;
        }

        private static OpenResult OpenDamaged(string folder)
        {
            var path = Path.Combine(folder, "damaged file with a long name.dpar");
            File.WriteAllText(path, "nothing");
            return Task.Run(() => new Workspace().Open(path)).GetAwaiter().GetResult();
        }

        private static void With(string language, int scale, Action action)
        {
            try
            {
                UiFont.Scale = scale;
                AppText.SetLanguage(language);
                action();
            }
            finally
            {
                UiFont.Scale = 1;
                AppText.SetLanguage("en");
            }
        }

        [Fact]
        public void EveryWindowIsTested() => Assert.Equal(
            typeof(MainForm).Assembly.GetTypes().Where(t => typeof(Form).IsAssignableFrom(t) && !t.IsAbstract).Select(t => t.Name).OrderBy(n => n),
            Windows.Keys.Select(k => k.Split(' ')[0]).Distinct().Select(k => k == "Main" ? "MainForm" : k == "FramesWindow" ? k : k == "AgentSettings" || k == "Question" ? k + "Form" : k + "Dialog").OrderBy(n => n));

        [WindowTheory]
        [MemberData(nameof(Cases))]
        public void NoTextIsCutOff(string window, string language, int scale) => WindowThread.Run(() => With(language, scale, () =>
        {
            using (var form = AppFixtures.Place(Windows[window](Folder)))
            {
                form.Show();
                Assert.NotEmpty(form.Text);
                Check(form);
                form.Size = form.MinimumSize;
                Check(form);
            }
        }));

        /// <summary>The longest texts of the dialog for connecting, which need a choice or an end; its size stays.</summary>
        [WindowTheory]
        [InlineData("en", 1)]
        [InlineData("uk", 2)]
        [InlineData("de", 2)]
        [InlineData("fr", 1)]
        [InlineData("es", 2)]
        [InlineData("ja", 1)]
        public void NoTextIsCutOffWithAChosenDevice(string language, int scale) => WindowThread.Run(() => With(language, scale, () =>
        {
            using (var form = AppFixtures.Place(CreateConnection(Folder)))
            {
                form.Show();
                Check(form);
                var size = form.Size;
                foreach (ListViewItem item in form.List.Items)
                {
                    item.Selected = true;
                    Check(form);
                    Assert.Equal(size, form.Size);
                }

                form.Scan.PerformClick();
                Check(form);
                Assert.Equal(size, form.Size);
                form.BaudRate.Text = "x";
                Check(form);
            }
        }));

        [WindowTheory]
        [InlineData("de", 1)]
        [InlineData("fr", 2)]
        [InlineData("ja", 2)]
        public void NoTextIsCutOffWithAFile(string language, int scale) => WindowThread.Run(async () =>
        {
            WorkspaceFixtures.WritePanelFile(ArchivePath);
            using (var form = AppFixtures.CreateMain(Folder))
            {
                form.Show();
                try
                {
                    // The language is changed in the open window.
                    UiFont.Scale = scale;
                    AppText.SetLanguage(language);
                    form.Size = form.MinimumSize;
                    var opening = form.OpenFile(ArchivePath);
                    Assert.True(form.Workspace.IsBusy);
                    Check(form);
                    await opening;
                    Check(form);

                    // The list has the modes only during a comparison, and its text must not be cut off either.
                    var offer = form.Workspace.GetComparisonOffer();
                    form.Workspace.Compare(offer.First, offer.Second);
                    foreach (var mode in new[] { ComparisonMode.Settings, ComparisonMode.Everything })
                    {
                        form.Workspace.SetComparisonMode(mode);
                        Check(form);
                        Assert.All(form.DisplayList.Items.Cast<string>(), t => Assert.True(
                            TextRenderer.MeasureText(t, form.DisplayList.Font).Width + SystemInformation.VerticalScrollBarWidth <= form.DisplayList.Width, t));
                    }
                }
                finally
                {
                    UiFont.Scale = 1;
                    AppText.SetLanguage("en");
                }
            }
        });

        /// <summary>The bar has a long text of an agent in the smallest window.</summary>
        [WindowTheory]
        [InlineData("en", 1)]
        [InlineData("uk", 2)]
        [InlineData("de", 1)]
        [InlineData("fr", 2)]
        [InlineData("es", 1)]
        [InlineData("ja", 2)]
        public void NoTextIsCutOffWithAnAgent(string language, int scale) => WindowThread.Run(async () =>
        {
            var device = DriveFixtures.Create();
            var dialogs = new TestDialogs { OnChoose = entries => OnlineFixtures.Describe(OnlineFixtures.DriveYaml), OnConnect = proposal => OnlineFixtures.Direct(proposal.Description) };
            using (var form = AppFixtures.CreateMain(Folder, dialogs, workspace: OnlineFixtures.Create(device, true)))
            {
                form.Show();
                try
                {
                    UiFont.Scale = scale;
                    AppText.SetLanguage(language);
                    form.Size = form.MinimumSize;
                    await form.Connect();
                    await AgentAccessTests.Start(form);
                    Check(form);
                    using (var agent = await AgentAccessTests.CreateAgent(form, string.Join(" ", Enumerable.Repeat("Long name", 9))))
                    {
                        await AgentAccessTests.Wait(() => form.AgentBar.StateText.Contains("Long name"));
                        Check(form);
                        await Task.Run(() => agent.Call("propose_device_changes", ProposalFixtures.Propose("x", ("F1.01", "100"))));
                        await AgentAccessTests.Wait(() => form.AgentBar.ProposalText.Length > 0);
                        Check(form);
                    }

                    form.Agents.Stop();
                    await form.Workspace.Disconnect(true);
                }
                finally
                {
                    UiFont.Scale = 1;
                    AppText.SetLanguage("en");
                }
            }
        });

        [WindowTheory]
        [InlineData("uk", 1)]
        [InlineData("es", 2)]
        [InlineData("ja", 1)]
        public void NoTextIsCutOffWithADevice(string language, int scale) => WindowThread.Run(async () =>
        {
            var device = DriveFixtures.Create();
            OnlineFixtures.WriteDriveFile(ArchivePath, device);
            var dialogs = new TestDialogs { OnConnect = proposal => OnlineFixtures.Direct(proposal.Description) };
            var adapters = new[] { DriveFixtures.Adapter };
            using (var form = AppFixtures.CreateMain(Folder, dialogs, workspace: OnlineFixtures.Create(device, true, () => adapters)))
            {
                form.Show();
                try
                {
                    UiFont.Scale = scale;
                    AppText.SetLanguage(language);
                    form.Size = form.MinimumSize;
                    await form.OpenFile(ArchivePath);
                    var connecting = form.Connect();
                    Assert.True(form.Workspace.IsBusy);
                    Check(form);
                    await connecting;
                    form.Workspace.Show(WorkspaceDisplay.FileAndDevice);
                    Check(form);
                    var offer = form.Workspace.GetComparisonOffer();
                    form.Workspace.Compare(offer.First, offer.Second);
                    Check(form);
                    form.Workspace.CheckAdapter(new AdapterInfo[0]);
                    for (var i = 0; i < 500 && form.Workspace.Connection != ConnectionState.Lost; i++)
                        await Task.Delay(10);
                    Assert.Equal(ConnectionState.Lost, form.Workspace.Connection);
                    Check(form);
                }
                finally
                {
                    UiFont.Scale = 1;
                    AppText.SetLanguage("en");
                }
            }
        });

        [WindowTheory]
        [InlineData("en")]
        [InlineData("uk")]
        [InlineData("de")]
        [InlineData("fr")]
        [InlineData("es")]
        [InlineData("ja")]
        public void EveryAccessKeyIsUsedOnce(string language) => WindowThread.Run(() => With(language, 1, () =>
        {
            using (var form = Windows["Main"](Folder))
            {
                var menu = Descendants(form).OfType<MenuStrip>().Single();
                AssertUnique(menu.Items.Cast<ToolStripItem>().Select(i => i.Text)
                    .Concat(Descendants(form).Where(c => c is Button || c is Label && ((Label)c).UseMnemonic).Select(c => c.Text)));
                foreach (ToolStripMenuItem item in menu.Items)
                    AssertUnique(item.DropDownItems.Cast<ToolStripItem>().Select(i => i.Text));
            }
        }));

        private static void AssertUnique(IEnumerable<string> texts)
        {
            var keys = texts.Select(t => Regex.Match(t, "&(.)").Groups[1].Value.ToUpperInvariant()).Where(k => k.Length > 0).ToList();
            Assert.True(keys.Distinct().Count() == keys.Count, string.Join(" ", keys));
        }
    }
}
