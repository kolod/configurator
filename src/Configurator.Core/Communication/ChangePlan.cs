using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Values;

namespace Configurator.Core.Communication
{
    public enum ChangeKind
    {
        /// <summary>Values chosen by the user.</summary>
        Change,

        /// <summary>The values of a saved version.</summary>
        Restore
    }

    /// <summary>Why a plan cannot be confirmed.</summary>
    public enum BlockReason
    {
        IdentityMismatch,

        /// <summary>Reading the present values ended early.</summary>
        ReadingInterrupted,
        NothingToWrite,
        UnlockNotPossible,

        /// <summary>The version belongs to another description.</summary>
        OtherDescription,

        /// <summary>
        /// The device has not answered anything yet. Until then an echo of the adapter cannot be told from an accepted write.
        /// </summary>
        EchoModeUnknown
    }

    /// <summary>
    /// What is going to be written, for showing to the user. Nothing is written before it is confirmed, and it can
    /// be carried out only in the session it was made in. Immutable.
    /// </summary>
    public sealed class ChangePlan
    {
        internal ChangePlan(ChangeKind kind, DeviceSession session, IdentityResult identity, IReadOnlyList<PlannedWrite> writes,
            IReadOnlyList<Exclusion> exclusions, int equalCount, ItemValues present)
        {
            Kind = kind;
            Session = session;
            Device = session.Identity;
            Identity = identity;
            Writes = writes;
            Exclusions = exclusions;
            EqualCount = equalCount;
            ReadEnd = present.End;
            PortFailure = present.PortFailure;
            PresentValues = present;
            PlannedValues = Overlay(present);
            Blocks = GetBlocks().ToList();
            NeededDecisions = GetNeededDecisions().ToList();
        }

        public ChangeKind Kind { get; }
        public DeviceDescription Description => Session.Description;

        /// <summary>The interface with its settings, such as port and address.</summary>
        public ConnectionAttempt Attempt => Session.Attempt;

        /// <summary>What the device told about itself when the plan was made.</summary>
        public DeviceIdentity Device { get; }

        public IdentityResult Identity { get; }

        /// <summary>In the order of writing.</summary>
        public IReadOnlyList<PlannedWrite> Writes { get; }

        public IReadOnlyList<Exclusion> Exclusions { get; }

        /// <summary>How many values the device already has.</summary>
        public int EqualCount { get; }

        /// <summary>How reading the present values ended.</summary>
        public ReadEnd ReadEnd { get; }

        /// <summary>Only when <see cref="ReadEnd"/> is a port error.</summary>
        public PortFailure PortFailure { get; }

        /// <summary>For showing the present values.</summary>
        public IValueLookup PresentValues { get; }

        /// <summary>For showing the new values: a planned value may be the scale or the limit of another one.</summary>
        public IValueLookup PlannedValues { get; }

        /// <summary>If there is any, the plan cannot be confirmed.</summary>
        public IReadOnlyList<BlockReason> Blocks { get; }

        public IReadOnlyList<Decision> NeededDecisions { get; }

        internal DeviceSession Session { get; }

        /// <param name="decisions">Null when nothing was decided.</param>
        /// <exception cref="InvalidOperationException">The plan is blocked.</exception>
        public ConfirmResult Confirm(Decisions decisions)
        {
            if (Blocks.Count > 0)
                throw new InvalidOperationException("The plan is blocked: " + string.Join(", ", Blocks) + ".");
            decisions = decisions ?? new Decisions();
            var unknown = GetUnknownConditions().ToList();
            var accepted = unknown.Intersect(decisions.UnknownConditionsAccepted ?? new ItemKey[0]).ToList();
            var missing = NeededDecisions.Where(d => !IsMade(d)).ToList();
            return new ConfirmResult(missing.Count > 0 ? null : new Confirmation(this, accepted), missing);

            bool IsMade(Decision decision)
            {
                switch (decision)
                {
                    case Decision.ModelConfirmed:
                        return decisions.ModelConfirmed;
                    case Decision.UnknownConditionsAccepted:
                        return accepted.Count == unknown.Count;
                    default:
                        return false;
                }
            }
        }

        /// <summary>The planned values laid over others.</summary>
        internal IValueLookup Overlay(IValueLookup values) =>
            new OverlaidValues(values, Writes.ToDictionary(w => w.Item.Key, w => w.New));

        private IEnumerable<ItemKey> GetUnknownConditions() =>
            Writes.Where(w => w.Condition == PlannedCondition.Unknown).Select(w => w.Item.Key);

        private IEnumerable<BlockReason> GetBlocks()
        {
            if (Identity.Checks.Any(c => c.State == IdentityState.Mismatch && IsAboutModel(c)))
                yield return BlockReason.IdentityMismatch;
            if (ReadEnd != ReadEnd.Finished)
                yield return BlockReason.ReadingInterrupted;
            else if (Writes.Count == 0)
                yield return BlockReason.NothingToWrite;
            else if (!Session.IsEchoKnown)
                yield return BlockReason.EchoModeUnknown;
        }

        private IEnumerable<Decision> GetNeededDecisions()
        {
            var checks = Identity.Checks.Where(IsAboutModel).ToList();
            // The firmware range alone does not tell what device it is.
            if (checks.Any(c => c.State == IdentityState.Unknown) ||
                !checks.Any(c => c.State == IdentityState.Match && c.Property != IdentityProperty.FirmwareRange))
                yield return Decision.ModelConfirmed;
            if (GetUnknownConditions().Any())
                yield return Decision.UnknownConditionsAccepted;
        }

        private static bool IsAboutModel(IdentityCheck check) =>
            check.Property == IdentityProperty.Rule || check.Property == IdentityProperty.FirmwareRange || check.Property == IdentityProperty.Model;
    }
}
