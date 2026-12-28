using System.Collections.Generic;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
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

        /// <summary>The device stopped answering before the first write.</summary>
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
        CommunicationChanged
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
            End = end;
            Results = results;
            StoppedAt = stoppedAt;
            Condition = condition;
            PortFailure = portFailure;
            Reconnection = reconnection;
        }

        public ChangePlan Plan { get; }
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
    }
}
