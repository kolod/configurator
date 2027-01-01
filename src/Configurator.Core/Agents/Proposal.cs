using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Text;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;

namespace Configurator.Core.Agents
{
    public enum ProposalKind { DeviceChanges, FileValues, FileDescription }

    /// <summary>"Proposal" in data-model.md of specs/008-mcp-server. Nothing leads back from the states after <see cref="Confirmed"/>.</summary>
    public enum ProposalState
    {
        /// <summary>The person has not looked at it, or not decided.</summary>
        Open,
        Shown,

        /// <summary>By the person; it is being carried out.</summary>
        Confirmed,

        /// <summary>Writing began. How it ended is told by the results alone.</summary>
        Done,

        /// <summary>It was confirmed, but nothing was written.</summary>
        Failed,
        Refused,
        Withdrawn,
        Expired,

        /// <summary>The device, the permission or the session is not there any more.</summary>
        Cancelled
    }

    /// <summary>Why a proposal ended without a write, or is shown again.</summary>
    public enum ProposalCause
    {
        None,

        /// <summary>The device is not connected any more, or another one is.</summary>
        Connection,

        /// <summary>The window has another file or changes that are not saved, somebody has changed the file, or a device was connected.</summary>
        File,
        Permission,

        /// <summary>The agent has gone, or the access has ended.</summary>
        Session,

        /// <summary>The log cannot be written, and nothing is changed without it.</summary>
        Log,

        /// <summary>The present values could not be saved.</summary>
        Backup,

        /// <summary>The present values are not those that were shown.</summary>
        ValuesChanged,

        /// <summary>Something else that the report tells, for example that the equipment runs.</summary>
        Execution
    }

    /// <summary>What happened to one change.</summary>
    public enum ChangeOutcome
    {
        Written,
        NotWritten,

        /// <summary>The device holds another value than the new one.</summary>
        Different,

        /// <summary>The device accepted the value, which cannot be read back.</summary>
        NotVerified,

        /// <summary>The device may have the new value.</summary>
        Unknown
    }

    public sealed class ProposalResult
    {
        internal ProposalResult(Item item, ChangeOutcome outcome, RawValue present, string cause) => (Item, Outcome, Present, Cause) = (item, outcome, present, cause);

        public Item Item { get; }
        public ChangeOutcome Outcome { get; }

        /// <summary>The value that the device holds as far as it is known; otherwise null.</summary>
        public RawValue Present { get; }

        /// <summary>In English, for the agent; null if it was written.</summary>
        public string Cause { get; }
    }

    /// <summary>What an agent wants to change. A person decides. Used on the thread of the window.</summary>
    public sealed class Proposal
    {
        internal const int MaxChanges = 200;
        internal const int MaxReason = 2000;

        internal Proposal(int number, McpSession session, ToolCatalog log, IReadOnlyDictionary<ItemKey, RawValue> values, IReadOnlyList<Item> marked, string reason,
            DateTimeOffset arrived)
        {
            Number = number;
            Session = session;
            Log = log;
            Values = values;
            ChangeCount = values.Count;
            Marked = marked;
            Reason = reason;
            Arrived = arrived;
        }

        /// <summary>For the open file; it is complete already.</summary>
        internal Proposal(int number, McpSession session, ToolCatalog log, FileChangePlan plan, string reason, DateTimeOffset arrived)
            : this(number, session, log, plan.Values.ToDictionary(v => v.Item.Key, v => v.After), new Item[0], reason, arrived)
        {
            (Kind, FilePlan, FilePath) = (plan.Kind == FileChangeKind.Values ? ProposalKind.FileValues : ProposalKind.FileDescription, plan, plan.Path);
            ChangeCount = plan.Kind == FileChangeKind.Values ? plan.Values.Count : plan.Lines.Count(l => l.Change != LineChange.None);
        }

        /// <summary>Counts up while the program runs.</summary>
        public int Number { get; }

        public ProposalKind Kind { get; }

        /// <summary>The file to change; null for a device.</summary>
        public string FilePath { get; }

        /// <summary>What the agent calls itself, or null. Not proven.</summary>
        public string Agent => Session.AgentName;

        /// <summary>By the agent. It has to be shown as plain text.</summary>
        public string Reason { get; }

        /// <summary>Of values, or of lines of a description.</summary>
        public int ChangeCount { get; }

        /// <summary>The changes that the person has to choose, each by itself.</summary>
        public IReadOnlyList<Item> Marked { get; }

        public DateTimeOffset Arrived { get; }
        public DateTimeOffset Expires { get; internal set; }
        public ProposalState State { get; internal set; }
        public ProposalCause Cause { get; internal set; }

        /// <summary>A decision is still possible.</summary>
        public bool IsOpen => State == ProposalState.Open || State == ProposalState.Shown;

        /// <summary>Where the present values are going to be saved; known after it was shown.</summary>
        public ArchiveTarget Target { get; internal set; }

        /// <summary>The file with the values from before, or null.</summary>
        public string BackupPath { get; internal set; }

        public int? BackupVersion { get; internal set; }

        /// <summary>The new version in the open file, or null.</summary>
        public int? NewVersion { get; internal set; }

        /// <summary>One for each change; empty before the end of a confirmed proposal.</summary>
        public IReadOnlyList<ProposalResult> Results { get; internal set; } = new ProposalResult[0];

        public bool IsRestartNeeded { get; internal set; }

        internal McpSession Session { get; }

        /// <summary>Of the access in which it came.</summary>
        internal ToolCatalog Log { get; }

        internal IReadOnlyDictionary<ItemKey, RawValue> Values { get; }

        /// <summary>The connection for which it was checked.</summary>
        internal DeviceSession Device { get; set; }

        /// <summary>The number of the request in the log.</summary>
        internal long Request { get; set; }

        /// <summary>By the clock that never goes back.</summary>
        internal TimeSpan Deadline { get; set; }

        /// <summary>The list that was shown last.</summary>
        internal ChangePlan Plan { get; set; }

        /// <summary>What is to be done with the open file; null for a device.</summary>
        internal FileChangePlan FilePlan { get; }

        /// <summary>The function that the person has to permit for it.</summary>
        internal AgentFunctions Needs => Kind == ProposalKind.DeviceChanges ? AgentFunctions.Write : AgentFunctions.ChangeFiles;

        /// <summary>Ends with the proposal.</summary>
        internal TaskCompletionSource<bool> Ended { get; } = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>For each change that was asked for, also for those that were not in the list.</summary>
        internal void SetResults(ChangeReport report)
        {
            var plan = report.Plan;
            var (results, exclusions) = (report.Results.ToDictionary(r => r.Write.Item), plan.Exclusions.Where(e => e.Item != null).ToDictionary(e => e.Item));
            Results = plan.Description.Items.Where(i => Values.ContainsKey(i.Key)).Select(item =>
            {
                var present = plan.PresentValues.Find(item.Key);
                if (exclusions.TryGetValue(item, out var exclusion))
                    return new ProposalResult(item, ChangeOutcome.NotWritten, present, exclusion.Reason == ChangePlanner.GetMark(item)
                        ? "The person has not chosen this parameter." : DeviceText.Get(exclusion, "en"));
                if (!results.TryGetValue(item, out var result))
                    return new ProposalResult(item, ChangeOutcome.NotWritten, present, "The device already had this value.");
                switch (result.State)
                {
                    case WriteState.Written:
                        return new ProposalResult(item, ChangeOutcome.Written, result.ReadBack, null);
                    case WriteState.NotAttempted:
                        return new ProposalResult(item, ChangeOutcome.NotWritten, present, DeviceText.Get(report, "en"));
                    case WriteState.Refused:
                        return new ProposalResult(item, ChangeOutcome.NotWritten, present, DeviceText.Get(result, plan.Attempt.Interface, "en"));
                    default:
                        return new ProposalResult(item, result.State == WriteState.Different ? ChangeOutcome.Different : result.State == WriteState.NotVerified ? ChangeOutcome.NotVerified : ChangeOutcome.Unknown,
                            result.ReadBack, DeviceText.Get(result, plan.Attempt.Interface, "en"));
                }
            }).ToList();
            IsRestartNeeded = report.IsRestartNeeded;
        }
    }

    /// <summary>What followed from a confirmation. Without both the proposal ended before; its state and cause tell why.</summary>
    public sealed class ProposalOutcome
    {
        internal ProposalOutcome(ChangeReport report, ChangePlan again = null) => (Report, Again) = (report, again);

        /// <summary>What was written and what not; null if nothing was tried.</summary>
        public ChangeReport Report { get; }

        /// <summary>The list with other present values, which needs another confirmation; otherwise null.</summary>
        public ChangePlan Again { get; }
    }
}
