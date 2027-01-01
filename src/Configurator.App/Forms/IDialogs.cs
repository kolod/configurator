using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Localization;
using Configurator.Core.Agents;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Workspaces;
using OpenResult = Configurator.Core.Workspaces.OpenResult;

namespace Configurator.App.Forms
{
    /// <summary>The questions and messages of the main window; tests give the answers themselves.</summary>
    internal interface IDialogs
    {
        /// <summary>The path of the file to open, or null.</summary>
        string ChooseFile(IWin32Window owner, string folder);

        void ShowMessage(IWin32Window owner, string text);

        /// <param name="keptFile">The name of the file that is still open after a failure, or null.</param>
        void ShowProblems(IWin32Window owner, OpenResult result, string keptFile);

        void ShowAbout(IWin32Window owner);

        /// <summary>The device to connect without a file, or null.</summary>
        DescriptionEntry ChooseDescription(IWin32Window owner, IReadOnlyList<DescriptionEntry> entries);

        /// <summary>Looks for devices and gives the one that the user chose, or null. No search is running afterwards.</summary>
        /// <param name="settings">What was entered for the search, for the case that the dialog has to come again; null at first.</param>
        /// <param name="lost">To connect again as soon as the router has called, without another decision; otherwise null.</param>
        ConnectionRequest AskConnection(IWin32Window owner, Workspace workspace, ConnectionProposal proposal, ref ConnectionEntry entry, ConnectionRequest lost);

        /// <summary>What differs or is not known about the connected device.</summary>
        void ShowDevice(IWin32Window owner, DeviceDescription description, IdentityResult result);

        /// <summary>Whether to disconnect, because the file has another description.</summary>
        bool AskOtherDescription(IWin32Window owner, string file);

        /// <summary>A path for saving, or null. Nothing is replaced: an existing file gets a further version, or is refused.</summary>
        /// <param name="canExist">Values will be added to an existing file.</param>
        string ChooseSaveFile(IWin32Window owner, string folder, string name, bool canExist);

        /// <summary>Where to save, or null.</summary>
        /// <param name="start">What was chosen before, or null.</param>
        SaveChoice AskSave(IWin32Window owner, SaveOffer offer, SaveChoice start);

        /// <summary>Whether the last version may be deleted.</summary>
        bool AskUpdateLast(IWin32Window owner, SaveOffer offer, bool includesSecrets);

        /// <summary>Whether to save although values are missing.</summary>
        bool AskIncomplete(IWin32Window owner, SaveOffer offer, ReadEnd end);

        /// <summary>What to compare, or null.</summary>
        /// <param name="openOther">Lets the user choose a second file and gives it, or null.</param>
        (ComparisonSource First, ComparisonSource Second)? AskComparison(IWin32Window owner, ComparisonOffer offer, Func<IWin32Window, Task<ParameterArchive>> openOther);

        /// <summary>The permission to write exactly what is shown, or null.</summary>
        /// <param name="plan">Without any marked parameter.</param>
        Confirmation AskWrite(IWin32Window owner, ChangePlan plan);

        void ShowReport(IWin32Window owner, ChangeReport report);

        /// <summary>What the person decides about the changes that an agent has proposed.</summary>
        /// <param name="confirmation">Only with the answer OK.</param>
        /// <returns>OK: write; No: refuse; Cancel: the proposal stays as it is.</returns>
        DialogResult AskProposal(IWin32Window owner, AgentServer server, Proposal proposal, ChangePlan plan, out Confirmation confirmation);

        /// <summary>The same for the changes of the open file.</summary>
        /// <param name="folder">Where the file from before is kept.</param>
        /// <param name="confirmation">Only with the answer OK.</param>
        DialogResult AskFileProposal(IWin32Window owner, AgentServer server, Proposal proposal, FileChangePlan plan, string folder, out FileConfirmation confirmation);

        /// <summary>What a description from an agent does not protect, although a known one of the same device does.</summary>
        void ShowMissingProtections(IWin32Window owner, string file, IReadOnlyList<ProtectionLoss> losses);

        /// <summary>The permission to write one value, or null.</summary>
        Confirmation AskChange(IWin32Window owner, ChangePlan plan);

        /// <summary>Yes: save first; No: lose the values; Cancel: stay.</summary>
        /// <param name="loss">Loaded values, offline changes, or both.</param>
        DialogResult AskUnsaved(IWin32Window owner, PendingLoss loss);

        /// <summary>What to do about values that only the device has.</summary>
        /// <returns>
        /// OK: load them, or save what is known; but <see cref="GoingOfflineReason.Lost"/>: connect again.
        /// No: go on without them; but <see cref="GoingOfflineReason.Lost"/>: save what is known. Cancel: do nothing.
        /// </returns>
        DialogResult AskGoingOffline(IWin32Window owner, IReadOnlyList<ChangedValue> changed, GoingOfflineReason reason);

        /// <summary>What agents may do and how they connect. Everything takes effect at once.</summary>
        void ShowAgentAccess(IWin32Window owner, AgentServer server, AgentAccessSettings settings);

        /// <summary>What agents have asked and were answered.</summary>
        void ShowAgentLog(IWin32Window owner, string path);
    }

    internal sealed class Dialogs : IDialogs
    {
        public string ChooseFile(IWin32Window owner, string folder)
        {
            using (var dialog = new OpenFileDialog())
            {
                const string pattern = "*" + ParameterArchive.FileExtension;
                dialog.Filter = AppText.Get("FileType_Parameters") + $" ({pattern})|{pattern}|" + AppText.Get("FileType_All") + " (*.*)|*.*";
                dialog.InitialDirectory = Directory.Exists(folder) ? folder : "";
                return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
            }
        }

        public void ShowMessage(IWin32Window owner, string text) =>
            MessageBox.Show(owner, text, AppText.Get("AppName"), MessageBoxButtons.OK, MessageBoxIcon.Information);

        public void ShowProblems(IWin32Window owner, OpenResult result, string keptFile)
        {
            using (var dialog = new ProblemsDialog(result, keptFile))
                dialog.ShowDialog(owner);
        }

        public void ShowAbout(IWin32Window owner)
        {
            using (var dialog = new AboutDialog())
                dialog.ShowDialog(owner);
        }

        public DescriptionEntry ChooseDescription(IWin32Window owner, IReadOnlyList<DescriptionEntry> entries)
        {
            using (var dialog = new ChooseDescriptionDialog(entries, ChooseDescriptionFile))
                return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Chosen : null;
        }

        public ConnectionRequest AskConnection(IWin32Window owner, Workspace workspace, ConnectionProposal proposal, ref ConnectionEntry entry, ConnectionRequest lost)
        {
            using (var dialog = new ConnectionDialog(workspace, proposal, entry, lost))
            {
                var request = dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Request : null;
                entry = dialog.Entry;
                return request;
            }
        }

        public void ShowDevice(IWin32Window owner, DeviceDescription description, IdentityResult result)
        {
            using (var dialog = new DeviceFoundDialog(description, result))
                dialog.ShowDialog(owner);
        }

        public bool AskOtherDescription(IWin32Window owner, string file)
        {
            using (var dialog = new OtherDescriptionDialog(file))
                return dialog.ShowDialog(owner) == DialogResult.OK;
        }

        public string ChooseSaveFile(IWin32Window owner, string folder, string name, bool canExist)
        {
            using (var dialog = new SaveFileDialog())
            {
                const string pattern = "*" + ParameterArchive.FileExtension;
                dialog.Title = AppText.Get(canExist ? "SaveFile_NewOrExisting" : "SaveFile_New");
                dialog.Filter = AppText.Get("FileType_Parameters") + $" ({pattern})|{pattern}";
                dialog.DefaultExt = ParameterArchive.FileExtension.Substring(1);
                dialog.InitialDirectory = Directory.Exists(folder) ? folder : "";
                dialog.FileName = name;
                // The question of Windows would be wrong: files are never replaced.
                dialog.OverwritePrompt = false;
                return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
            }
        }

        public SaveChoice AskSave(IWin32Window owner, SaveOffer offer, SaveChoice start)
        {
            using (var dialog = new SaveDialog(offer, start))
                return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Choice : null;
        }

        public bool AskUpdateLast(IWin32Window owner, SaveOffer offer, bool includesSecrets)
        {
            using (var dialog = new UpdateLastDialog(offer, includesSecrets))
                return dialog.ShowDialog(owner) == DialogResult.OK;
        }

        public bool AskIncomplete(IWin32Window owner, SaveOffer offer, ReadEnd end)
        {
            using (var dialog = new IncompleteReadingDialog(offer, end))
                return dialog.ShowDialog(owner) == DialogResult.OK;
        }

        public (ComparisonSource First, ComparisonSource Second)? AskComparison(IWin32Window owner, ComparisonOffer offer, Func<IWin32Window, Task<ParameterArchive>> openOther)
        {
            using (var dialog = new CompareDialog(offer, openOther))
                return dialog.ShowDialog(owner) == DialogResult.OK ? (dialog.First, dialog.Second) : ((ComparisonSource, ComparisonSource)?)null;
        }

        public Confirmation AskWrite(IWin32Window owner, ChangePlan plan)
        {
            using (var dialog = new WritePlanDialog(plan))
                return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Confirmation : null;
        }

        public void ShowReport(IWin32Window owner, ChangeReport report)
        {
            using (var dialog = new WriteReportDialog(report))
                dialog.ShowDialog(owner);
        }

        public DialogResult AskProposal(IWin32Window owner, AgentServer server, Proposal proposal, ChangePlan plan, out Confirmation confirmation)
        {
            using (var dialog = new ProposalDialog(server, proposal, plan))
            {
                var answer = dialog.ShowDialog(owner);
                confirmation = answer == DialogResult.OK ? dialog.Confirmation : null;
                return answer;
            }
        }

        public DialogResult AskFileProposal(IWin32Window owner, AgentServer server, Proposal proposal, FileChangePlan plan, string folder, out FileConfirmation confirmation)
        {
            using (var dialog = new FileProposalDialog(server, proposal, plan, folder))
            {
                var answer = dialog.ShowDialog(owner);
                confirmation = answer == DialogResult.OK ? dialog.Confirmation : null;
                return answer;
            }
        }

        public void ShowMissingProtections(IWin32Window owner, string file, IReadOnlyList<ProtectionLoss> losses)
        {
            using (var dialog = new MissingProtectionDialog(file, losses))
                dialog.ShowDialog(owner);
        }

        public Confirmation AskChange(IWin32Window owner, ChangePlan plan)
        {
            using (var dialog = new ChangeValueDialog(plan))
                return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Confirmation : null;
        }

        public void ShowAgentAccess(IWin32Window owner, AgentServer server, AgentAccessSettings settings)
        {
            using (var dialog = new AgentAccessDialog(server, settings, AgentAccessSettings.GetAddresses))
                dialog.ShowDialog(owner);
        }

        public void ShowAgentLog(IWin32Window owner, string path)
        {
            using (var dialog = new AgentLogDialog(path))
                dialog.ShowDialog(owner);
        }

        public DialogResult AskGoingOffline(IWin32Window owner, IReadOnlyList<ChangedValue> changed, GoingOfflineReason reason)
        {
            using (var dialog = new GoingOfflineDialog(changed, reason))
                return dialog.ShowDialog(owner);
        }

        public DialogResult AskUnsaved(IWin32Window owner, PendingLoss loss)
        {
            using (var dialog = new UnsavedDialog(loss))
            {
                var answer = dialog.ShowDialog(owner);
                return answer == DialogResult.OK ? DialogResult.Yes : answer == DialogResult.No ? DialogResult.No : DialogResult.Cancel;
            }
        }

        private static string ChooseDescriptionFile(IWin32Window owner)
        {
            using (var dialog = new OpenFileDialog())
            {
                const string pattern = "*" + DescriptionCatalog.FileExtension;
                dialog.Filter = AppText.Get("FileType_Descriptions") + $" ({pattern})|{pattern}|" + AppText.Get("FileType_All") + " (*.*)|*.*";
                return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
            }
        }
    }
}
