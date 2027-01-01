using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;

namespace Configurator.Core.Agents
{
    internal sealed class ProposalTimes
    {
        /// <summary>From the arrival to the confirmation (FR-027).</summary>
        public TimeSpan Open { get; set; } = TimeSpan.FromMinutes(10);

        /// <summary>At least so much is left when the list has to be shown again (research R-7).</summary>
        public TimeSpan Again { get; set; } = TimeSpan.FromMinutes(2);

        /// <summary>How often the time is looked at.</summary>
        public TimeSpan Check { get; set; } = TimeSpan.FromSeconds(1);
    }

    /// <summary>
    /// The proposals of agents and their states (data-model.md, "Proposal"). One in the whole program waits for a decision. Used on the thread of the window
    /// only. It hands a confirmation of the person on and cannot make one.
    /// </summary>
    internal sealed class Proposals
    {
        /// <summary>In the folder for the files of agents.</summary>
        internal const string BackupFolder = "backups";

        private readonly Workspace _workspace;
        private readonly WindowThread _window;
        private readonly IClock _clock;
        private readonly ProposalTimes _times;
        private readonly Func<string> _getFolder;
        private readonly Action _tell;
        private int _count;
        private Timer _timer;
        private int _minutes;

        /// <summary>That which is open, shown or confirmed, or null.</summary>
        private Proposal _current;

        /// <param name="getFolder">For new files with a backup.</param>
        /// <param name="tell">After every change.</param>
        public Proposals(Workspace workspace, WindowThread window, IClock clock, ProposalTimes times, Func<string> getFolder, Action tell)
        {
            (_workspace, _window, _clock, _times, _getFolder, _tell) = (workspace, window, clock, times, getFolder, tell);
            workspace.Changed += (sender, e) => Check();
        }

        public Proposal Current
        {
            get
            {
                Check();
                return _current;
            }
        }

        /// <summary>Ends when nothing is being written for an agent any more.</summary>
        public Task WhenWritten => _current?.State == ProposalState.Confirmed ? (Task)_current.Ended.Task : Task.CompletedTask;

        public TimeSpan GetTimeLeft(Proposal proposal) => proposal.Deadline > _clock.Elapsed ? proposal.Deadline - _clock.Elapsed : TimeSpan.Zero;

        /// <summary>The changes have been checked, and no other proposal is open.</summary>
        /// <exception cref="ToolException">The log cannot be written, or the session has ended.</exception>
        public Proposal Add(ToolCall call, ToolCatalog log, IReadOnlyDictionary<ItemKey, RawValue> values, IReadOnlyList<Item> marked, string reason) =>
            Add(call, new Proposal(_count + 1, call.Session, log, values, marked, reason, _clock.Now) { Device = _workspace.Session });

        /// <summary>The same for a change of the open file.</summary>
        public Proposal Add(ToolCall call, ToolCatalog log, FileChangePlan plan, string reason) => Add(call, new Proposal(_count + 1, call.Session, log, plan, reason, _clock.Now));

        private Proposal Add(ToolCall call, Proposal proposal)
        {
            if (Current != null)
                throw new InvalidOperationException("Another proposal is open.");
            (proposal.Request, proposal.Deadline, proposal.Expires) = (call.Request, _clock.Elapsed + _times.Open, _clock.Now + _times.Open);
            if (!Note(proposal, ProposalState.Open, ProposalCause.None))
                throw ToolCatalog.CreateNoLog();
            _count++;
            _current = proposal;
            _minutes = GetMinutes(proposal);
            _timer = new Timer(state => _window.Post(Check), null, _times.Check, _times.Check);
            // The session can end at any moment, on another thread.
            if (!proposal.Session.TryAdd(proposal, () => _window.Post(() => Cancel(proposal, ProposalCause.Session))))
                Cancel(proposal, ProposalCause.Session);
            _tell();
            return proposal;
        }

        /// <summary>Reads all values for the list. Every reading of an agent gives way to it.</summary>
        /// <returns>Null if the proposal has ended.</returns>
        public async Task<ChangePlan> Show(Proposal proposal)
        {
            RequireKind(proposal, false);
            if (!IsUndecided(proposal))
                return null;
            if (proposal.State == ProposalState.Open)
                Change(proposal, ProposalState.Shown);
            try
            {
                await _workspace.YieldToPerson();
                return IsUndecided(proposal) ? await Plan(proposal) : null;
            }
            catch
            {
                Close(proposal);
                throw;
            }
        }

        /// <summary>The change of the open file, if that is still the one that it was made for.</summary>
        /// <returns>Null if the proposal has ended.</returns>
        public async Task<FileChangePlan> ShowFile(Proposal proposal)
        {
            RequireKind(proposal, true);
            if (!IsUndecided(proposal))
                return null;
            if (proposal.State == ProposalState.Open)
                Change(proposal, ProposalState.Shown);
            var isSame = await Task.Run(() => proposal.FilePlan.IsFileUnchanged());
            if (!isSame)
                Cancel(proposal, ProposalCause.File);
            return IsUndecided(proposal) ? proposal.FilePlan : null;
        }

        /// <summary>The person has closed the list without a decision.</summary>
        public void Close(Proposal proposal)
        {
            if (IsUndecided(proposal) && proposal.State == ProposalState.Shown)
                Change(proposal, ProposalState.Open);
        }

        public void Refuse(Proposal proposal)
        {
            if (IsUndecided(proposal))
                Change(proposal, ProposalState.Refused);
        }

        /// <summary>By the agent. After the confirmation it has no effect.</summary>
        public void Withdraw(Proposal proposal)
        {
            if (IsUndecided(proposal))
                Change(proposal, ProposalState.Withdrawn);
        }

        /// <summary>Whichever is open. What the person has confirmed goes on.</summary>
        public void Cancel(ProposalCause cause)
        {
            if (_current != null)
                Cancel(_current, cause);
        }

        /// <summary>Carries out what the person has confirmed, once.</summary>
        /// <param name="confirmation">Of the list that was shown last.</param>
        public async Task<ProposalOutcome> Confirm(Proposal proposal, Confirmation confirmation)
        {
            if (confirmation == null)
                throw new ArgumentNullException(nameof(confirmation));
            RequireKind(proposal, false);
            if (!IsUndecided(proposal))
                return new ProposalOutcome(null);
            // The choice of marked items makes another plan of the same values.
            if (proposal.State != ProposalState.Shown || proposal.Plan == null || confirmation.Plan.Copy != proposal.Plan.Copy)
                throw new ArgumentException("This list was not shown for the proposal.", nameof(confirmation));
            await _workspace.YieldToPerson();
            if (proposal.Session.IsOver)
                Cancel(proposal, ProposalCause.Session);
            if (!IsUndecided(proposal))
                return new ProposalOutcome(null);

            // The time does not matter any more, but without this line on the disk nothing is written (FR-043).
            if (!Note(proposal, ProposalState.Confirmed, ProposalCause.None, true))
            {
                Set(proposal, ProposalState.Failed, ProposalCause.Log);
                return new ProposalOutcome(null);
            }

            Set(proposal, ProposalState.Confirmed, ProposalCause.None);
            var isLogLost = false;
            ChangeReport report = null;
            try
            {
                report = await _workspace.Execute(confirmation, proposal.Target.With((archive, problems, error) =>
                {
                    // On the thread of the device, before the first write.
                    if (NoteBackup(proposal, archive, problems, error) || archive == null)
                        return;
                    isLogLost = true;
                    throw new IOException("The log cannot be written.");
                }));
            }
            finally
            {
                if (report == null)
                    Change(proposal, ProposalState.Failed, ProposalCause.Connection);
            }

            if (report == null)
                return new ProposalOutcome(null);
            proposal.BackupPath = report.Archive?.Path;
            proposal.BackupVersion = report.CopyNumber;
            proposal.SetResults(report);
            if (report.Results.Any(r => r.State != WriteState.NotAttempted))
            {
                NoteWrites(proposal, report);
                Change(proposal, ProposalState.Done);
                return new ProposalOutcome(report);
            }

            if (report.End != ChangeEnd.ValuesChanged)
            {
                Change(proposal, ProposalState.Failed, isLogLost ? ProposalCause.Log : report.End == ChangeEnd.CopyFailed ? ProposalCause.Backup :
                    report.End == ChangeEnd.PortError || report.End == ChangeEnd.DeviceLost || report.End == ChangeEnd.DeviceChanged ? ProposalCause.Connection : ProposalCause.Execution);
                return new ProposalOutcome(isLogLost ? null : report);
            }

            proposal.Results = new ProposalResult[0];
            if (GetTimeLeft(proposal) < _times.Again)
                (proposal.Deadline, proposal.Expires) = (_clock.Elapsed + _times.Again, _clock.Now + _times.Again);
            Change(proposal, ProposalState.Shown, ProposalCause.ValuesChanged);
            if (proposal.Session.IsOver)
                Cancel(proposal, ProposalCause.Session);
            return new ProposalOutcome(report, IsUndecided(proposal) ? await Plan(proposal) : null);
        }

        /// <summary>Changes the open file as the person has confirmed it, once.</summary>
        /// <returns>Null if nothing was tried; the state and the cause of the proposal tell why.</returns>
        public async Task<FileChangeResult> Confirm(Proposal proposal, FileConfirmation confirmation)
        {
            if (confirmation == null)
                throw new ArgumentNullException(nameof(confirmation));
            RequireKind(proposal, true);
            if (!IsUndecided(proposal))
                return null;
            if (proposal.State != ProposalState.Shown || confirmation.Plan != proposal.FilePlan)
                throw new ArgumentException("This change was not shown for the proposal.", nameof(confirmation));
            await _workspace.YieldToPerson();
            if (proposal.Session.IsOver)
                Cancel(proposal, ProposalCause.Session);
            if (!IsUndecided(proposal))
                return null;
            if (!Note(proposal, ProposalState.Confirmed, ProposalCause.None, true))
            {
                Set(proposal, ProposalState.Failed, ProposalCause.Log);
                return null;
            }

            Set(proposal, ProposalState.Confirmed, ProposalCause.None);
            var isLogLost = false;
            FileChangeResult result = null;
            try
            {
                result = await _workspace.Apply(confirmation, Path.Combine(_getFolder(), BackupFolder), (path, error) =>
                {
                    // On another thread, before the file is changed.
                    if (NoteBackup(proposal, path ?? proposal.FilePath, null, path != null, error == null ? null : DeviceText.Get(error, "en")) || path == null)
                        return;
                    isLogLost = true;
                    throw new IOException("The log cannot be written.");
                });
            }
            finally
            {
                if (result == null)
                    Change(proposal, ProposalState.Failed, ProposalCause.Execution);
            }

            (proposal.BackupPath, proposal.NewVersion) = (result.BackupPath, result.Version);
            if (result.End == FileChangeEnd.Saved)
                Change(proposal, ProposalState.Done);
            else
                Change(proposal, ProposalState.Failed, isLogLost ? ProposalCause.Log : result.End == FileChangeEnd.Changed ? ProposalCause.File :
                    result.End == FileChangeEnd.BackupFailed ? ProposalCause.Backup : ProposalCause.Execution);
            return isLogLost ? null : result;
        }

        private static void RequireKind(Proposal proposal, bool isFile)
        {
            if (proposal != null && proposal.Kind != ProposalKind.DeviceChanges != isFile)
                throw new ArgumentException("This proposal is of another kind.", nameof(proposal));
        }

        /// <returns>Null if the proposal has ended meanwhile.</returns>
        private async Task<ChangePlan> Plan(Proposal proposal)
        {
            var plan = await _workspace.PlanProposal(proposal.Values, proposal.Agent);
            if (plan == null)
                Cancel(proposal, ProposalCause.Connection);
            if (!IsUndecided(proposal))
                return null;
            proposal.Target = _workspace.CreateCopyTarget(_getFolder());
            return proposal.Plan = plan;
        }

        private bool IsUndecided(Proposal proposal)
        {
            Check();
            return proposal != null && proposal == _current && proposal.IsOpen;
        }

        /// <summary>Whether the time is over, and whether the device is still there.</summary>
        private void Check()
        {
            var proposal = _current;
            if (proposal?.IsOpen != true)
                return;
            if (GetTimeLeft(proposal) == TimeSpan.Zero)
                Change(proposal, ProposalState.Expired);
            else if (proposal.FilePlan != null && !_workspace.CanStillChange(proposal.FilePlan))
                Cancel(proposal, ProposalCause.File);
            else if (proposal.FilePlan == null && (_workspace.Session != proposal.Device || _workspace.Connection != ConnectionState.Online))
                Cancel(proposal, ProposalCause.Connection);
            else if (GetMinutes(proposal) != _minutes)
            {
                _minutes = GetMinutes(proposal);
                _tell();
            }
        }

        private int GetMinutes(Proposal proposal) => (int)Math.Ceiling(GetTimeLeft(proposal).TotalMinutes);

        private void Cancel(Proposal proposal, ProposalCause cause)
        {
            if (proposal == _current && proposal.IsOpen)
                Change(proposal, ProposalState.Cancelled, cause);
        }

        private void Change(Proposal proposal, ProposalState state, ProposalCause cause = ProposalCause.None)
        {
            Note(proposal, state, cause);
            Set(proposal, state, cause);
        }

        private void Set(Proposal proposal, ProposalState state, ProposalCause cause)
        {
            (proposal.State, proposal.Cause) = (state, cause);
            if (state > ProposalState.Confirmed)
            {
                _current = null;
                _timer?.Dispose();
                _timer = null;
                proposal.Session.HasOpenProposal = false;
                proposal.Ended.TrySetResult(true);
            }

            _tell();
        }

        private static bool Note(Proposal proposal, ProposalState state, ProposalCause cause, bool isSafe = false)
        {
            var fields = new JsonTree { { "proposal", proposal.Number }, { "request", proposal.Request }, { "state", AgentValues.GetName(state) } };
            if (cause != ProposalCause.None)
                fields.Add("cause", AgentValues.GetName(cause));
            return proposal.Log.Write("proposal", fields, isSafe);
        }

        private static bool NoteBackup(Proposal proposal, ParameterArchive archive, IReadOnlyList<Problem> problems, Exception error) =>
            NoteBackup(proposal, archive?.Path ?? proposal.Target.Path, archive?.Versions.Last().Number, archive != null, archive != null ? null : error != null ? DeviceText.Get(error, "en") :
                string.Join(" ", problems.Where(p => p.Severity == Severity.Error).Select(p => ProblemText.Format(p, "en"))));

        /// <param name="version">Null for a copy of a whole file.</param>
        private static bool NoteBackup(Proposal proposal, string path, int? version, bool isOk, string cause)
        {
            var fields = new JsonTree { { "proposal", proposal.Number }, { "file", path } };
            if (version != null)
                fields.Add("version", version.Value);
            fields.Add("ok", isOk);
            if (cause != null)
                fields.Add("cause", cause);
            return proposal.Log.Write("backup", fields, true);
        }

        private static void NoteWrites(Proposal proposal, ChangeReport report)
        {
            var values = new AgentValues(report.Plan.Description);
            var results = proposal.Results.ToDictionary(r => r.Item);
            foreach (var write in report.Results.Select(r => r.Write))
            {
                var result = results[write.Item];
                var fields = new JsonTree
                {
                    { "proposal", proposal.Number }, { "number", write.Item.Key.ToString() }, { "before", values.CreateState(write.Item, write.Present, report.Plan.PresentValues) },
                    { "new", values.CreateState(write.Item, write.New, report.Plan.PlannedValues) }
                };
                if (result.Present != null)
                    fields.Add("present", values.CreateState(write.Item, result.Present, report.Plan.PlannedValues));
                fields.Add("result", AgentValues.GetName(result.Outcome));
                proposal.Log.Write("write", fields);
            }
        }
    }
}
