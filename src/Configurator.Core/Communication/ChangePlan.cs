using System;
using System.Collections.Generic;
using System.Globalization;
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
        Restore,

        /// <summary>
        /// Values proposed by an agent. The present values are always saved first, and the person chooses marked items; otherwise like single changes.
        /// </summary>
        Proposal
    }

    /// <summary>Why a plan cannot be confirmed.</summary>
    public enum BlockReason
    {
        IdentityMismatch,

        /// <summary>Reading the present values ended early.</summary>
        ReadingInterrupted,
        NothingToWrite,

        /// <summary>Function 06 cannot send an unlocking step.</summary>
        UnlockNotPossible,

        /// <summary>Function 06 cannot send the step that makes the device keep the values.</summary>
        CommitNotPossible,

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
            IReadOnlyList<Exclusion> exclusions, IReadOnlyList<Item> equal, int equalCount, ItemValues present, ValueVersion version, ValueVersion copy,
            IReadOnlyDictionary<ItemKey, RawValue> requested = null)
        {
            var isRestore = kind == ChangeKind.Restore;
            Version = version;
            Copy = copy;
            Unlock = isRestore ? session.Description.Restore.Unlock : new WriteStep[0];
            Commit = isRestore ? session.Description.Restore.Commit : new WriteStep[0];
            Compared = isRestore
                ? equal.Concat(writes.Select(w => w.Item).Where(i => i.Access != Access.Write && !i.Flags.HasFlag(ItemFlags.Communication))).ToList()
                : new List<Item>();
            Kind = kind;
            Session = session;
            Device = session.Identity;
            Identity = identity;
            Writes = writes;
            Exclusions = exclusions;
            EqualCount = equalCount;
            ReadEnd = present.End;
            PortFailure = present.PortFailure;
            Present = present;
            PlannedValues = Overlay(present);
            Requested = requested;
            RequestedValues = version ?? (requested == null ? PlannedValues : new OverlaidValues(present, requested));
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

        /// <summary>The version to restore; null for other changes.</summary>
        public ValueVersion Version { get; }

        /// <summary>The present values, to be saved before a restore or the changes of an agent; null for single changes.</summary>
        public ValueVersion Copy { get; }

        /// <summary>Sent before the first write of a restore.</summary>
        public IReadOnlyList<WriteStep> Unlock { get; }

        /// <summary>Sent after the last write of a restore, so that the device keeps the values.</summary>
        public IReadOnlyList<WriteStep> Commit { get; }

        /// <summary>How reading the present values ended.</summary>
        public ReadEnd ReadEnd { get; }

        /// <summary>Only when <see cref="ReadEnd"/> is a port error.</summary>
        public PortFailure PortFailure { get; }

        /// <summary>For showing the present values.</summary>
        public IValueLookup PresentValues => Present;

        /// <summary>For showing the new values: a planned value may be the scale or the limit of another one.</summary>
        public IValueLookup PlannedValues { get; }

        /// <summary>For showing the values that were asked for, also those that are not going to be written.</summary>
        public IValueLookup RequestedValues { get; }

        /// <summary>If there is any, the plan cannot be confirmed.</summary>
        public IReadOnlyList<BlockReason> Blocks { get; }

        public IReadOnlyList<Decision> NeededDecisions { get; }

        internal DeviceSession Session { get; }

        /// <summary>All changes that an agent proposes; null for other plans.</summary>
        internal IReadOnlyDictionary<ItemKey, RawValue> Requested { get; }

        /// <summary>What was read for the plan.</summary>
        internal ItemValues Present { get; }

        /// <summary>
        /// Read once more after a restore: everything that was written and what already was equal, because writing one
        /// item can change others.
        /// </summary>
        internal IReadOnlyList<Item> Compared { get; }

        /// <param name="decisions">Null when nothing was decided.</param>
        /// <exception cref="InvalidOperationException">The plan is blocked.</exception>
        public ConfirmResult Confirm(Decisions decisions)
        {
            if (Blocks.Count > 0)
                throw new InvalidOperationException("The plan is blocked: " + string.Join(", ", Blocks) + ".");
            decisions = decisions ?? new Decisions();
            // The copy before the changes of an agent is always made (FR-032 of feature 008).
            var isCopyDeclined = decisions.CopyDeclined && Kind != ChangeKind.Proposal;
            var unknown = GetUnknownConditions().ToList();
            var accepted = unknown.Intersect(decisions.UnknownConditionsAccepted ?? new ItemKey[0]).ToList();
            var missing = NeededDecisions.Where(d => !IsMade(d)).ToList();
            return new ConfirmResult(missing.Count > 0 ? null : new Confirmation(this, accepted, isCopyDeclined, decisions.Passwords?.ToList()), missing);

            bool IsMade(Decision decision)
            {
                switch (decision)
                {
                    case Decision.ModelConfirmed:
                        return decisions.ModelConfirmed;
                    case Decision.UnknownConditionsAccepted:
                        return accepted.Count == unknown.Count;
                    case Decision.OtherDeviceAccepted:
                        return decisions.OtherDeviceAccepted;
                    case Decision.IncompleteCopyAccepted:
                        return decisions.IncompleteCopyAccepted || isCopyDeclined;
                    case Decision.ConverterAccepted:
                        return decisions.ConverterAccepted;
                    case Decision.Passwords:
                        var steps = Unlock.Where(s => s.Ask != null).ToList();
                        return decisions.Passwords?.Count == steps.Count && steps.Zip(decisions.Passwords, Session.Fits).All(fits => fits);
                    default:
                        return false; // the executor asks for an archive or this decision
                }
            }
        }

        /// <summary>What the user entered for an unlocking step that asks; null if it cannot be sent.</summary>
        public RawValue ReadPassword(WriteStep step, string text)
        {
            if (step == null)
                throw new ArgumentNullException(nameof(step));
            var type = step.Item == null ? step.Type : Description.Find(step.Item.Key).Representation.Type;
            RawValue value;
            if (type == DataType.Text)
                value = string.IsNullOrEmpty(text) ? null : RawValue.FromText(text);
            else
                value = long.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
                    CultureInfo.InvariantCulture, out var number) ? RawValue.FromInteger(number) : null;
            return Session.Fits(step, value) ? value : null;
        }

        /// <summary>The planned values laid over others.</summary>
        internal IValueLookup Overlay(IValueLookup values) =>
            new OverlaidValues(values, Writes.ToDictionary(w => w.Item.Key, w => w.New));

        private IEnumerable<ItemKey> GetUnknownConditions() =>
            Writes.Where(w => w.Condition == PlannedCondition.Unknown).Select(w => w.Item.Key);

        private IEnumerable<BlockReason> GetBlocks()
        {
            if (Version != null && Version.DescriptionId != Description.Device.Id)
            {
                yield return BlockReason.OtherDescription;
                yield break;
            }

            if (Identity.Checks.Any(c => c.State == IdentityState.Mismatch && IsAboutModel(c)))
                yield return BlockReason.IdentityMismatch;
            if (ReadEnd != ReadEnd.Finished)
                yield return BlockReason.ReadingInterrupted;
            else if (Writes.Count == 0)
                yield return BlockReason.NothingToWrite;
            else if (!Session.IsEchoKnown)
                yield return BlockReason.EchoModeUnknown;
            if (!Unlock.All(Session.CanWrite))
                yield return BlockReason.UnlockNotPossible;
            if (!Commit.All(Session.CanWrite))
                yield return BlockReason.CommitNotPossible;
        }

        private IEnumerable<Decision> GetNeededDecisions()
        {
            var checks = Identity.Checks.Where(IsAboutModel).ToList();
            // The firmware range alone does not tell what device it is.
            if (checks.Any(c => c.State == IdentityState.Unknown) ||
                !checks.Any(c => c.State == IdentityState.Match && c.Property != IdentityProperty.FirmwareRange))
                yield return Decision.ModelConfirmed;
            if (Identity.Checks.Any(c => c.State == IdentityState.Mismatch && !IsAboutModel(c)))
                yield return Decision.OtherDeviceAccepted;
            if (GetUnknownConditions().Any())
                yield return Decision.UnknownConditionsAccepted;
            if (Copy?.IsComplete == false)
                yield return Decision.IncompleteCopyAccepted;
            if (!Session.IsConverterAccepted)
                yield return Decision.ConverterAccepted;
            if (Unlock.Any(s => s.Ask != null))
                yield return Decision.Passwords;
        }

        private static bool IsAboutModel(IdentityCheck check) =>
            check.Property == IdentityProperty.Rule || check.Property == IdentityProperty.FirmwareRange || check.Property == IdentityProperty.Model;
    }
}
