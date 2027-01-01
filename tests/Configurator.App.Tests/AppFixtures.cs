using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Agents;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Workspaces;
using OpenResult = Configurator.Core.Workspaces.OpenResult;

namespace Configurator.App.Tests
{
    /// <summary>Answers instead of the user and keeps what was shown.</summary>
    internal sealed class TestDialogs : IDialogs
    {
        public string FileToOpen { get; set; }
        public string AskedFolder { get; private set; }
        public List<string> Messages { get; } = new List<string>();
        public List<(OpenResult Result, string KeptFile)> Problems { get; } = new List<(OpenResult, string)>();

        /// <summary>Null gives up.</summary>
        public Func<IReadOnlyList<DescriptionEntry>, DescriptionEntry> OnChoose { get; set; } = entries => null;

        /// <summary>Null gives up.</summary>
        public Func<ConnectionProposal, ConnectionRequest> OnConnect { get; set; } = proposal => null;

        /// <summary>If it is set, the real dialog is shown, and this acts for the user.</summary>
        public Action<ConnectionDialog> OnSearch { get; set; }

        public List<IdentityResult> Devices { get; } = new List<IdentityResult>();
        public bool Disconnects { get; set; }
        public List<string> OtherDescriptions { get; } = new List<string>();

        public DescriptionEntry ChooseDescription(IWin32Window owner, IReadOnlyList<DescriptionEntry> entries) => OnChoose(entries);
        public ConnectionRequest AskConnection(IWin32Window owner, Workspace workspace, ConnectionProposal proposal, ref ConnectionEntry entry, ConnectionRequest lost)
        {
            if (OnSearch == null && lost == null)
                return OnConnect(proposal);
            using (var dialog = AppFixtures.Place(new ConnectionDialog(workspace, proposal, entry, lost)))
            {
                dialog.Shown += (sender, e) => OnSearch?.Invoke(dialog);
                var request = dialog.ShowDialog() == DialogResult.OK ? dialog.Request : null;
                entry = dialog.Entry;
                return request;
            }
        }
        public void ShowDevice(IWin32Window owner, DeviceDescription description, IdentityResult result) => Devices.Add(result);

        public bool AskOtherDescription(IWin32Window owner, string file)
        {
            OtherDescriptions.Add(file);
            return Disconnects;
        }

        public string SaveFile { get; set; }
        public List<(string Name, bool CanExist)> SaveFiles { get; } = new List<(string, bool)>();

        /// <summary>Null gives up.</summary>
        public Func<SaveOffer, SaveChoice, SaveChoice> OnSave { get; set; } = (offer, start) => null;

        public bool Updates { get; set; }
        public bool SavesIncomplete { get; set; } = true;
        public List<ReadEnd> Incomplete { get; } = new List<ReadEnd>();
        public DialogResult Unsaved { get; set; } = DialogResult.Cancel;
        public int UnsavedCount { get; private set; }

        public string ChooseSaveFile(IWin32Window owner, string folder, string name, bool canExist)
        {
            SaveFiles.Add((name, canExist));
            return SaveFile;
        }

        public SaveChoice AskSave(IWin32Window owner, SaveOffer offer, SaveChoice start) => OnSave(offer, start);
        public bool AskUpdateLast(IWin32Window owner, SaveOffer offer, bool includesSecrets) => Updates;

        public bool AskIncomplete(IWin32Window owner, SaveOffer offer, ReadEnd end)
        {
            Incomplete.Add(end);
            return SavesIncomplete;
        }

        /// <summary>Null gives up.</summary>
        public Func<ComparisonOffer, Func<Task<ParameterArchive>>, (ComparisonSource, ComparisonSource)?> OnCompare { get; set; } = (offer, open) => null;

        public (ComparisonSource First, ComparisonSource Second)? AskComparison(IWin32Window owner, ComparisonOffer offer, Func<IWin32Window, Task<ParameterArchive>> openOther) =>
            OnCompare(offer, () => openOther(owner));

        /// <summary>Null gives up.</summary>
        public Func<ChangePlan, Confirmation> OnWrite { get; set; } = plan => null;

        public List<ChangeReport> Reports { get; } = new List<ChangeReport>();

        /// <summary>Called while the report is shown.</summary>
        public Action OnReport { get; set; } = () => { };

        public Confirmation AskWrite(IWin32Window owner, ChangePlan plan) => OnWrite(plan);

        public void ShowReport(IWin32Window owner, ChangeReport report)
        {
            Reports.Add(report);
            OnReport();
        }

        /// <summary>Null gives up.</summary>
        public Func<ChangePlan, Confirmation> OnChange { get; set; } = plan => null;

        public List<ChangePlan> Changes { get; } = new List<ChangePlan>();

        public Confirmation AskChange(IWin32Window owner, ChangePlan plan)
        {
            Changes.Add(plan);
            return OnChange(plan);
        }

        public Func<GoingOfflineReason, DialogResult> OnGoingOffline { get; set; } = reason => DialogResult.Cancel;

        /// <summary>For each question the reason and the changed values.</summary>
        public List<string> GoingOffline { get; } = new List<string>();

        public DialogResult AskGoingOffline(IWin32Window owner, IReadOnlyList<ChangedValue> changed, GoingOfflineReason reason)
        {
            GoingOffline.Add(reason + ": " + string.Join(", ", changed.Select(c => c.Item.Key + "=" + c.Text)));
            return OnGoingOffline(reason);
        }

        public PendingLoss LastLoss { get; private set; }

        public DialogResult AskUnsaved(IWin32Window owner, PendingLoss loss)
        {
            UnsavedCount++;
            LastLoss = loss;
            return Unsaved;
        }

        public string ChooseFile(IWin32Window owner, string folder)
        {
            AskedFolder = folder;
            return FileToOpen;
        }

        public void ShowMessage(IWin32Window owner, string text) => Messages.Add(text);
        public void ShowProblems(IWin32Window owner, OpenResult result, string keptFile) => Problems.Add((result, keptFile));
        public void ShowAbout(IWin32Window owner) => Messages.Add("About");

        /// <summary>The real dialog is shown, and this acts for the user.</summary>
        public Func<AgentAccessDialog, Task> OnAgentAccess { get; set; }

        /// <summary>The real dialog is shown, and this acts for the user.</summary>
        public Func<ProposalDialog, Task> OnProposal { get; set; } = dialog => Task.CompletedTask;

        /// <summary>How often it was shown.</summary>
        public int ProposalCount { get; private set; }

        public DialogResult AskProposal(IWin32Window owner, AgentServer server, Proposal proposal, ChangePlan plan, out Confirmation confirmation)
        {
            ProposalCount++;
            using (var dialog = AppFixtures.Place(new ProposalDialog(server, proposal, plan)))
            {
                var answer = Show(dialog, () => OnProposal(dialog));
                confirmation = answer == DialogResult.OK ? dialog.Confirmation : null;
                return answer;
            }
        }

        private static DialogResult Show(Form dialog, Func<Task> act)
        {
            Exception error = null;
            dialog.Shown += async (sender, e) =>
            {
                try
                {
                    await act();
                }
                catch (Exception failure)
                {
                    error = failure;
                }

                dialog.Close();
            };
            var answer = dialog.ShowDialog();
            if (error != null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
            return answer;
        }

        /// <summary>The real dialog is shown, and this acts for the user.</summary>
        public Func<FileProposalDialog, Task> OnFileProposal { get; set; } = dialog => Task.CompletedTask;

        public int FileProposalCount { get; private set; }

        public DialogResult AskFileProposal(IWin32Window owner, AgentServer server, Proposal proposal, FileChangePlan plan, string folder, out FileConfirmation confirmation)
        {
            FileProposalCount++;
            using (var dialog = AppFixtures.Place(new FileProposalDialog(server, proposal, plan, folder)))
            {
                var answer = Show(dialog, () => OnFileProposal(dialog));
                confirmation = answer == DialogResult.OK ? dialog.Confirmation : null;
                return answer;
            }
        }

        public List<(string File, IReadOnlyList<ProtectionLoss> Losses)> MissingProtections { get; } = new List<(string, IReadOnlyList<ProtectionLoss>)>();
        public void ShowMissingProtections(IWin32Window owner, string file, IReadOnlyList<ProtectionLoss> losses) => MissingProtections.Add((file, losses));

        public string ShownLog { get; private set; }

        public void ShowAgentAccess(IWin32Window owner, AgentServer server, AgentAccessSettings settings)
        {
            using (var dialog = AppFixtures.Place(new AgentAccessDialog(server, settings, () => new[] { AgentAccessSettings.ThisComputer })))
            {
                dialog.ShowQuestion = question => DialogResult.OK;
                dialog.Shown += async (sender, e) =>
                {
                    await OnAgentAccess(dialog);
                    dialog.Close();
                };
                dialog.ShowDialog();
            }
        }

        public void ShowAgentLog(IWin32Window owner, string path) => ShownLog = path;
    }

    internal static class AppFixtures
    {
        /// <summary>The main window outside the screen, in English.</summary>
        public static MainForm CreateMain(string folder, IDialogs dialogs = null, string startFile = null, Workspace workspace = null)
        {
            AppText.SetLanguage("en");
            return Place(new MainForm(ProgramSettings.Load(Path.Combine(folder, ProgramSettings.FileName)), dialogs ?? new TestDialogs(), startFile, workspace));
        }

        public static T Place<T>(T form) where T : Form
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-10000, -10000);
            form.ShowInTaskbar = false;
            return form;
        }
    }
}
