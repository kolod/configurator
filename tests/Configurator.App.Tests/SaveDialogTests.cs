using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.App.Tests
{
    /// <summary>The questions before saving and before a loss (FR-003, FR-004, FR-006, FR-024, FR-025).</summary>
    [Collection(nameof(WindowTests))]
    public class SaveDialogTests : TemporaryFolder
    {
        /// <summary>An incomplete reading; the last version of the file holds a secret.</summary>
        internal static SaveOffer CreateOffer(string folder, bool withFile = true, ValueOrigin origin = ValueOrigin.Device, bool isMeasuredMissing = false) => Task.Run(async () =>
        {
            var path = Path.Combine(folder, "offer.dpar");
            var device = DriveFixtures.Create();
            using (var workspace = OnlineFixtures.Create(device))
            {
                if (withFile)
                {
                    File.Delete(path);
                    using (var session = DriveFixtures.Open(device))
                    {
                        var read = DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1.0").Version;
                        var version = new ValueVersion(DriveFixtures.Drive, read.Created, origin, read.Program, read.Values, read.Unread, device: read.Device);
                        Assert.True(ParameterArchive.Create(path, Encoding.UTF8.GetBytes(OnlineFixtures.DriveYaml), version, true).Succeeded);
                    }

                    Assert.True((await workspace.Open(path)).Succeeded);
                }

                await OnlineFixtures.Connect(workspace, withFile ? OnlineFixtures.Direct(workspace.GetProposal(null).Description) : null);
                device.Registers.Remove(DriveFixtures.Address(DriveFixtures.Drive.Find("F1.00")).Register);
                if (isMeasuredMissing)
                    device.Registers.Remove(DriveFixtures.Address(DriveFixtures.Drive.Find("U0.01")).Register);
                var loading = workspace.Load("1.0");
                OnlineFixtures.Run(workspace);
                await loading;
                return workspace.GetSaveOffer();
            }
        }).GetAwaiter().GetResult();

        private static T Show<T>(T form) where T : Form
        {
            AppText.SetLanguage("en");
            AppFixtures.Place(form).Show();
            return form;
        }

        [WindowFact]
        public void ANewVersionIsPreselectedAndNothingIsRisky() => WindowThread.Run(() =>
        {
            var offer = CreateOffer(Folder);
            using (var dialog = Show(new SaveDialog(offer, null)))
            {
                Assert.Equal(new[] { SaveTarget.NewVersion, SaveTarget.UpdateLast, SaveTarget.NewFile }, dialog.Targets.Keys);
                Assert.Equal(SaveTarget.NewVersion, dialog.Choice.Target);
                Assert.True(dialog.Secrets.Visible);
                Assert.False(dialog.Choice.IncludesSecrets);
                Assert.Equal("Secret values are left out.", dialog.HintText);

                dialog.Targets[SaveTarget.UpdateLast].Checked = true;
                Assert.Equal(SaveTarget.UpdateLast, dialog.Choice.Target);
                Assert.Equal("The last version holds secret values that will be lost.", dialog.HintText);
                dialog.Secrets.Checked = true;
                Assert.Equal("", dialog.HintText);
                Assert.True(dialog.Choice.IncludesSecrets);
                dialog.Comment.Text = "after repair";
                Assert.Equal("after repair", dialog.Choice.Comment);
            }
        });

        [WindowFact]
        public void TheNumberOfMissingMeasuredValuesIsTold() => WindowThread.Run(() =>
        {
            using (var dialog = Show(new SaveDialog(CreateOffer(Folder, isMeasuredMissing: true), null)))
            {
                Assert.Equal(new[] { "Secret values are left out.", "Missing measured values: 1" }, dialog.HintText.Split(new[] { Environment.NewLine }, StringSplitOptions.None));
                dialog.Secrets.Checked = true;
                Assert.Equal("Missing measured values: 1", dialog.HintText);
            }
        });

        /// <summary>They do not make a version incomplete, so they are named only if the reading did not finish.</summary>
        [WindowFact]
        public void MissingMeasuredValuesAreListedLastAfterAnInterruption() => WindowThread.Run(() =>
        {
            var offer = CreateOffer(Folder, isMeasuredMissing: true);
            using (var dialog = Show(new IncompleteReadingDialog(offer, ReadEnd.Finished)))
                Assert.DoesNotContain("U0.01", dialog.DetailsText);
            using (var dialog = Show(new IncompleteReadingDialog(offer, ReadEnd.Cancelled)))
            {
                Assert.Contains($"{offer.Missing.Count + 1} values are missing, {offer.Version.Values.Count} were read. Save an incomplete version?", dialog.QuestionText);
                Assert.StartsWith("U0.01 ", dialog.DetailsText.Split(new[] { Environment.NewLine }, StringSplitOptions.None).Last());
            }
        });

        /// <summary>Only measured values are missing, so the version is complete all the same.</summary>
        internal static SaveOffer CreateMeasuredOffer() => Task.Run(async () =>
        {
            var device = DriveFixtures.Create();
            var yaml = DriveFixtures.AddMeasured(device, 2);
            device.Registers.Remove(DriveFixtures.MeasuredRegister);
            using (var workspace = OnlineFixtures.Create(device))
            {
                await OnlineFixtures.Connect(workspace, OnlineFixtures.Direct(OnlineFixtures.Describe(yaml)));
                var loading = workspace.Load("1.0");
                OnlineFixtures.Run(workspace);
                await loading;
                return workspace.GetSaveOffer();
            }
        }).GetAwaiter().GetResult();

        [WindowFact]
        public void WithAllSettingsTheVersionIsNotCalledIncomplete() => WindowThread.Run(() =>
        {
            using (var dialog = Show(new IncompleteReadingDialog(CreateMeasuredOffer(), ReadEnd.Cancelled)))
            {
                AssertCancelIsPreselected(dialog);
                Assert.Contains("Only measured values are missing: 1. The version is complete without them. Save it?", dialog.QuestionText);
                Assert.Equal("Save", dialog.Accept.Text);
                Assert.StartsWith("U9.00 ", dialog.DetailsText);
            }
        });

        [WindowFact]
        public void WithoutAFileOnlyANewOneIsOffered() => WindowThread.Run(() =>
        {
            var offer = CreateOffer(Folder, false);
            using (var dialog = Show(new SaveDialog(offer, new SaveChoice(SaveTarget.NewFile, @"C:\a\pump & fan.dpar", "text"))))
            {
                Assert.Equal("New file “pump & fan.dpar”", Assert.Single(dialog.Targets).Value.Text);
                Assert.Equal((SaveTarget.NewFile, @"C:\a\pump & fan.dpar", "text"), (dialog.Choice.Target, dialog.Choice.Path, dialog.Choice.Comment));
            }
        });

        [WindowTheory]
        [InlineData(ValueOrigin.Device, "This backup will be lost.")]
        [InlineData(ValueOrigin.Manual, "These changes will be lost.")]
        [InlineData(ValueOrigin.BeforeRestore, "The state of the device before writing will be lost.")]
        public void TheConfirmationOfAnUpdateNamesWhatIsLost(ValueOrigin origin, string loss) => WindowThread.Run(() =>
        {
            var offer = CreateOffer(Folder, origin: origin);
            using (var dialog = Show(new UpdateLastDialog(offer, false)))
            {
                AssertCancelIsPreselected(dialog);
                Assert.StartsWith("Version 1 of " + offer.LastVersion.Created.LocalDateTime.ToString("g"), dialog.QuestionText);
                Assert.Contains(loss, dialog.QuestionText);
                Assert.Contains("These secret values will be lost: F0.21 ", dialog.QuestionText);
            }

            using (var dialog = Show(new UpdateLastDialog(offer, true)))
                Assert.DoesNotContain("F0.21", dialog.QuestionText);
        });

        [WindowFact]
        public void TheMissingParametersAreListedWithTheReasons() => WindowThread.Run(() =>
        {
            var offer = CreateOffer(Folder);
            using (var dialog = Show(new IncompleteReadingDialog(offer, ReadEnd.Finished)))
            {
                AssertCancelIsPreselected(dialog);
                Assert.StartsWith($"{offer.Missing.Count} values are missing, {offer.Version.Values.Count} were read.", dialog.QuestionText);
                var lines = dialog.DetailsText.Split(new[] { Environment.NewLine }, StringSplitOptions.None);
                Assert.Equal(offer.Missing.Count, lines.Length);
                Assert.EndsWith(DeviceText.Get(UnreadReason.Rejected, "en"), lines.Single(l => l.StartsWith("F1.00 ")));
            }

            using (var dialog = Show(new IncompleteReadingDialog(offer, ReadEnd.DeviceLost)))
                Assert.StartsWith(DeviceText.Get(ReadEnd.DeviceLost, "en"), dialog.QuestionText);
        });

        [WindowFact]
        public void ALossHasThreeAnswers() => WindowThread.Run(() =>
        {
            using (var dialog = Show(new UnsavedDialog(PendingLoss.LoadedValues)))
            {
                AssertCancelIsPreselected(dialog);
                Assert.Equal(new[] { "Cancel", "Do not save", "Save" }, GetButtons(dialog).Select(b => b.Text));
                Assert.Equal(new[] { DialogResult.Cancel, DialogResult.No, DialogResult.OK }, GetButtons(dialog).Select(b => b.DialogResult));
            }
        });

        private static Button[] GetButtons(Form dialog) => dialog.Controls.Cast<Control>().SelectMany(c => c.Controls.Cast<Control>())
            .SelectMany(c => c.Controls.OfType<Button>()).Where(b => b.Visible).ToArray();

        private static void AssertCancelIsPreselected(QuestionDialog dialog)
        {
            Assert.Equal(DialogResult.Cancel, ((Button)dialog.AcceptButton).DialogResult);
            Assert.Same(dialog.AcceptButton, dialog.CancelButton);
        }
    }
}
