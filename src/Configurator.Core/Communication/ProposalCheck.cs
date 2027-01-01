using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Communication
{
    /// <summary>
    /// Whether a person may be asked about the changes that an agent proposes (research R-7 of feature 008). It is not a plan and cannot be confirmed.
    /// </summary>
    public sealed class ProposalCheck
    {
        /// <param name="plan">With all marked items, so that their values are checked too. It must not leave this class.</param>
        internal ProposalCheck(ChangePlan plan)
        {
            Exclusions = plan.Exclusions;
            Marked = plan.Writes.Select(w => w.Item).Where(i => ChangePlanner.GetMark(i) != null).ToList();
            // With other reasons it is only their consequence.
            Blocks = plan.Blocks.Where(b => b != BlockReason.NothingToWrite || Exclusions.Count == 0).ToList();
            Identity = plan.Identity;
            WriteCount = plan.Writes.Count;
            ReadEnd = plan.ReadEnd;
            PortFailure = plan.PortFailure;
        }

        /// <summary>The person may be asked. A single wrong change refuses all of them.</summary>
        public bool IsAcceptable => Exclusions.Count == 0 && Blocks.Count == 0;

        /// <summary>Why the changes are refused.</summary>
        public IReadOnlyList<Exclusion> Exclusions { get; }

        public IReadOnlyList<BlockReason> Blocks { get; }

        /// <summary>
        /// The changes of dangerous, device-specific and communication items. The person has to choose each of them; that the agent has named them does not
        /// count as this choice.
        /// </summary>
        public IReadOnlyList<Item> Marked { get; }

        /// <summary>How many values the device does not have yet.</summary>
        public int WriteCount { get; }

        public IdentityResult Identity { get; }
        public ReadEnd ReadEnd { get; }

        /// <summary>Only when <see cref="ReadEnd"/> is a port error.</summary>
        public PortFailure PortFailure { get; }
    }
}
