using System;
using System.Collections.Generic;
using Configurator.Core.Archives;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Routing;
using Configurator.Core.Values;

namespace Configurator.Core.Communication
{
    /// <summary>What happened to one planned change (research R-11).</summary>
    public enum WriteState
    {
        /// <summary>No request to write it was sent.</summary>
        NotAttempted,

        /// <summary>The device holds the new value.</summary>
        Written,

        /// <summary>The device refused; <see cref="WriteResult.Answer"/> has the code.</summary>
        Refused,

        /// <summary>The device holds another value than the new one.</summary>
        Different,

        /// <summary>The device accepted the value, which cannot be read back.</summary>
        NotVerified,

        /// <summary>The value may have been written or not.</summary>
        Unknown
    }

    public sealed class WriteResult
    {
        internal WriteResult(PlannedWrite write, WriteState state, ExchangeResult answer = null, RawValue readBack = null)
        {
            Write = write;
            State = state;
            Answer = answer;
            ReadBack = readBack;
        }

        public PlannedWrite Write { get; }
        public WriteState State { get; }

        /// <summary>
        /// It is <see cref="WriteState.Written"/> by what a translating converter told, which was perhaps not read from the device (FR-021c of feature 004).
        /// </summary>
        public bool IsConfirmedByConverter { get; internal set; }

        /// <summary>The answer to the write; null when it was not attempted.</summary>
        public ExchangeResult Answer { get; }

        /// <summary>The value that the device holds after the write, or null when it was not read.</summary>
        public RawValue ReadBack { get; }
    }

    /// <summary>How the execution of a plan ended. Only the first one means that everything was attempted.</summary>
    public enum ChangeEnd
    {
        Finished,
        Cancelled,

        /// <summary>The device stopped answering a reading.</summary>
        DeviceLost,
        PortError,

        /// <summary>Another device answers than when the plan was made. Nothing was written.</summary>
        DeviceChanged,

        /// <summary>A value is not the one that was shown in the plan, or cannot be read any more. Nothing was written.</summary>
        ValuesChanged,

        /// <summary>The condition of an item is false just before its write, e.g. the equipment was started.</summary>
        ConditionFalse,

        /// <summary>The condition cannot be evaluated any more and the user has not accepted this.</summary>
        ConditionUnknown,

        /// <summary>A write failed or has an unknown result; see the result of the item.</summary>
        WriteFailed,

        /// <summary>The device does not answer any more after a change of a communication setting.</summary>
        CommunicationChanged,

        /// <summary>The present values could not be saved. Nothing was written.</summary>
        CopyFailed,

        /// <summary>The device was not unlocked. No value was written.</summary>
        UnlockFailed,

        /// <summary>The values were written, but the step that makes the device keep them failed or has an unknown result.</summary>
        CommitFailed,

        /// <summary>After all writes some values are not those of the version; see <see cref="ChangeReport.Differences"/>.</summary>
        DifferencesFound
    }

    /// <summary>What happened to the unlocking or commit steps of the description.</summary>
    public enum StepsState
    {
        /// <summary>The plan has no such steps.</summary>
        NotNeeded,
        NotSent,

        /// <summary>The device accepted all of them.</summary>
        Done,
        Refused,

        /// <summary>A step was sent, but not all are known to be accepted.</summary>
        Unknown,

        /// <summary>Carried out after the ordinary values, but not again after the communication settings.</summary>
        OnlyBeforeCommunication
    }

    /// <summary>What a change of communication settings means for the connection.</summary>
    public enum Reconnection
    {
        NotNeeded,

        /// <summary>The device does not answer with the settings in use.</summary>
        Now,

        /// <summary>The device still answers with the settings in use; the new ones take effect later.</summary>
        Later
    }

    /// <summary>What was written and what not; complete after every kind of end.</summary>
    public sealed class ChangeReport
    {
        internal ChangeReport(ChangePlan plan, ChangeEnd end, IReadOnlyList<WriteResult> results, Item stoppedAt,
            LocalizedText condition, PortFailure portFailure, Reconnection reconnection)
        {
            Plan = plan;
            IsThroughMemory = plan.Attempt.Adapter.Route?.Kind == RouteKind.Translating;
            foreach (var result in results)
                result.IsConfirmedByConverter = IsThroughMemory && result.State == WriteState.Written;
            End = end;
            Results = results;
            StoppedAt = stoppedAt;
            Condition = condition;
            PortFailure = portFailure;
            Reconnection = reconnection;
        }

        public ChangePlan Plan { get; }

        /// <summary>What was read back came through a translating converter, perhaps from its memory.</summary>
        public bool IsThroughMemory { get; }

        public ChangeEnd End { get; }

        /// <summary>One for every planned write, in the order of writing.</summary>
        public IReadOnlyList<WriteResult> Results { get; }

        /// <summary>The item that caused the end, or null.</summary>
        public Item StoppedAt { get; }

        /// <summary>The explanation of the condition that caused the end, or null.</summary>
        public LocalizedText Condition { get; }

        /// <summary>Only for <see cref="ChangeEnd.PortError"/>.</summary>
        public PortFailure PortFailure { get; }

        public Reconnection Reconnection { get; }

        public StepsState Unlock { get; internal set; }
        public StepsState Commit { get; internal set; }

        /// <summary>The answer to the unlocking or commit step that failed, or null.</summary>
        public ExchangeResult StepAnswer { get; internal set; }

        /// <summary>The archive with the copy of the values from before the restore or the changes of an agent; null when none was saved.</summary>
        public ParameterArchive Archive { get; internal set; }

        /// <summary>The number of the version to which one can return; null when no copy was saved.</summary>
        public int? CopyNumber { get; internal set; }

        /// <summary>Why the copy could not be saved, when its content was the reason.</summary>
        public IReadOnlyList<Problem> CopyProblems { get; internal set; }

        /// <summary>Why the copy could not be saved, when the file was the reason; otherwise null.</summary>
        public Exception CopyError { get; internal set; }

        /// <summary>Everything was read once more after writing the ordinary values, and compared with the version.</summary>
        public bool IsCompared { get; internal set; }

        /// <summary>
        /// What the last reading found: the first value is that of the version, the second that of the device.
        /// </summary>
        public IReadOnlyList<VersionDifference> Differences { get; internal set; }

        /// <summary>The description requires a restart of the device after a restore. It is told for the changes of an agent too.</summary>
        public bool IsRestartNeeded { get; internal set; }
    }
}
