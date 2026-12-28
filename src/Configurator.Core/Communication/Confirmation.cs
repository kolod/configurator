using System.Collections.Generic;
using System.Threading;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;

namespace Configurator.Core.Communication
{
    /// <summary>
    /// The permission of the user to carry out one plan once. Only <see cref="ChangePlan.Confirm"/> makes it, and
    /// nothing is written without it (research R-8).
    /// </summary>
    public sealed class Confirmation
    {
        private readonly HashSet<ItemKey> _acceptedConditions;
        private IReadOnlyList<RawValue> _passwords;
        private int _isUsed;

        /// <param name="acceptedConditions">The items that may be written although their condition is unknown.</param>
        /// <param name="passwords">One for each unlocking step that asks.</param>
        internal Confirmation(ChangePlan plan, IEnumerable<ItemKey> acceptedConditions, bool isCopyDeclined, IReadOnlyList<RawValue> passwords)
        {
            IsCopyDeclined = isCopyDeclined;
            _passwords = passwords;
            Plan = plan;
            _acceptedConditions = new HashSet<ItemKey>(acceptedConditions);
        }

        public ChangePlan Plan { get; }

        internal bool IsCopyDeclined { get; }

        internal bool IsUnknownConditionAccepted(Item item) => _acceptedConditions.Contains(item.Key);

        /// <summary>The passwords, which are not kept here any longer.</summary>
        internal IReadOnlyList<RawValue> TakePasswords() => Interlocked.Exchange(ref _passwords, null);

        /// <summary>True for the first call only.</summary>
        internal bool TryUse() => Interlocked.Exchange(ref _isUsed, 1) == 0;
    }

    /// <summary>A confirmation, or the decisions that are missing for it.</summary>
    public sealed class ConfirmResult
    {
        internal ConfirmResult(Confirmation confirmation, IReadOnlyList<Decision> missing)
        {
            Confirmation = confirmation;
            Missing = missing;
        }

        /// <summary>Null when a decision is missing.</summary>
        public Confirmation Confirmation { get; }

        public IReadOnlyList<Decision> Missing { get; }
    }
}
