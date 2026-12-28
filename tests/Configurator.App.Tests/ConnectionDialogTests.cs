using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.App.Tests
{
    [Collection(nameof(WindowTests))]
    public class ConnectionDialogTests : TemporaryFolder
    {
        private static readonly AdapterInfo Known = new AdapterInfo("COM12", "A10XYZ12", "0403", "6001");
        private static readonly AdapterInfo Other = new AdapterInfo("COM8", null, "1A86", "7523", "USB-SERIAL CH340 (COM8)");

        private readonly DescriptionEntry _drive = OnlineFixtures.Describe(OnlineFixtures.DriveYaml);
        private IReadOnlyList<AdapterInfo> _adapters = new[] { DriveFixtures.Adapter, Other };

        private ConnectionDialog Create(ConnectionProposal proposal = null)
        {
            AppText.SetLanguage("en");
            var dialog = AppFixtures.Place(new ConnectionDialog(proposal ?? new Workspace().GetProposal(null, _drive), () => _adapters));
            dialog.Show();
            return dialog;
        }

        private ConnectionProposal ProposeFile(AdapterInfo adapter)
        {
            OnlineFixtures.WriteDriveFile(ArchivePath, DriveFixtures.Create(), adapter: adapter);
            var workspace = new Workspace();
            Assert.True(Task.Run(() => workspace.Open(ArchivePath)).GetAwaiter().GetResult().Succeeded);
            return workspace.GetProposal(null);
        }

        [WindowFact]
        public void TakesTheEnteredSettings() => WindowThread.Run(() =>
        {
            using (var dialog = Create())
            {
                Assert.True(dialog.Manual.Checked);
                Assert.False(dialog.Saved.Enabled);
                // With two adapters the user has to choose.
                Assert.Null(dialog.Request);
                Assert.False(dialog.Connect.Enabled);
                Assert.Equal("Choose the port.", dialog.HintText);
                Assert.Equal(new[] { "COM7", "COM8 – USB-SERIAL CH340" }, dialog.Port.Items.Cast<string>());

                dialog.Port.SelectedIndex = 1;
                Assert.True(dialog.Connect.Enabled);
                Assert.Null(dialog.Request.Options.TimeoutMs);
                dialog.BaudRate.Text = "12345";
                dialog.Frame.SelectedItem = "8E1";
                dialog.Address.Value = 17;
                dialog.AnswerTime.Value = 700;
                dialog.Repetitions.Value = 1;
                var request = dialog.Request;
                Assert.Same(Other, request.Attempt.Adapter);
                Assert.Equal(new ModbusRtuConnection(12345, new SerialFrame('E', 1), 17), request.Attempt.Settings);
                Assert.Equal((700, 1), (request.Options.TimeoutMs, request.Options.Repetitions));

                foreach (var speed in new[] { "", "49", "4000001", "9600.5", "x", "-9600" })
                {
                    dialog.BaudRate.Text = speed;
                    Assert.False(dialog.Connect.Enabled);
                    Assert.Contains("whole number", dialog.HintText);
                }
            }
        });

        [WindowFact]
        public void OffersTheConnectionOfTheFileWhenItsAdapterIsRecognised() => WindowThread.Run(() =>
        {
            _adapters = new[] { DriveFixtures.Adapter, new AdapterInfo("COM3", Known.Serial, Known.Vid, Known.Pid) };
            using (var dialog = Create(ProposeFile(Known)))
            {
                Assert.True(dialog.Saved.Checked);
                Assert.Equal("COM3, 38400 8N1, address 1", dialog.SavedText);
                Assert.Equal("COM3", dialog.Request.Attempt.Adapter.Port);
                Assert.True(dialog.Request.Attempt.IsSaved);
            }
        });

        [WindowFact]
        public void FillsInTheSettingsOfTheFileWhenItsAdapterIsNotRecognised() => WindowThread.Run(() =>
        {
            using (var dialog = Create(ProposeFile(DriveFixtures.Adapter)))
            {
                Assert.True(dialog.Manual.Checked);
                Assert.False(dialog.Saved.Enabled);
                Assert.Contains("last on COM7", dialog.SavedText);
                Assert.Equal(("38400", "8N1", 1m), (dialog.BaudRate.Text, (string)dialog.Frame.SelectedItem, dialog.Address.Value));
                Assert.Null(dialog.Request);
            }
        });

        [WindowFact]
        public void SearchesOnOneOrAllPorts() => WindowThread.Run(() =>
        {
            using (var dialog = Create())
            {
                dialog.Search.Checked = true;
                Assert.False(dialog.Port.Enabled);
                Assert.Null(dialog.Request);
                dialog.SearchPort.SelectedIndex = 1;
                Assert.Equal(new[] { Other }, dialog.Request.Adapters);
                Assert.Null(dialog.Request.Attempt);
                Assert.Contains("several minutes", dialog.HintText);
                dialog.SearchPort.SelectedIndex = 2;
                Assert.Equal(_adapters, dialog.Request.Adapters);
            }
        });

        [WindowFact]
        public void FollowsAdaptersThatArePluggedInAndOut() => WindowThread.Run(async () =>
        {
            _adapters = new AdapterInfo[0];
            using (var dialog = Create())
            {
                Assert.Contains("no serial port", dialog.HintText);
                Assert.Null(dialog.Request);

                _adapters = new[] { Other };
                await Change();
                // The only one needs no choice.
                Assert.Same(Other, dialog.Request.Attempt.Adapter);

                _adapters = new[] { DriveFixtures.Adapter, Other };
                await Change();
                Assert.Same(Other, dialog.Request.Attempt.Adapter);

                _adapters = new[] { DriveFixtures.Adapter, Known };
                await Change();
                Assert.Null(dialog.Request);

                async Task Change()
                {
                    var before = dialog.Port.Items.Cast<string>().ToList();
                    NativeMethods.SendDeviceChange(dialog);
                    for (var i = 0; i < 500 && dialog.Port.Items.Cast<string>().SequenceEqual(before); i++)
                        await Task.Delay(10);
                    Assert.Equal(_adapters.Count, dialog.Port.Items.Count);
                }
            }
        });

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
