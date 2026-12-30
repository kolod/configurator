using System.Collections.Generic;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;

namespace Configurator.Core.Communication
{
    /// <summary>What only the user can decide.</summary>
    public enum Decision
    {
        /// <summary>The device could not be identified; the user has checked its model.</summary>
        ModelConfirmed,

        /// <summary>The version is of a device with another serial number or firmware.</summary>
        OtherDeviceAccepted,

        /// <summary>It is not known whether some items may be written now, e.g. whether the equipment is stopped.</summary>
        UnknownConditionsAccepted,
        IncompleteCopyAccepted,

        /// <summary>Never needed by a plan: it replaces the archive for the copy.</summary>
        CopyDeclined,
        Passwords,

        /// <summary>Once in each connection: a converter of another manufacturer may answer from its memory.</summary>
        ConverterAccepted
    }

    /// <summary>The decisions of the user; <see cref="ChangePlan.NeededDecisions"/> tells which are needed.</summary>
    public sealed class Decisions
    {
        public bool ModelConfirmed { get; set; }
        public bool OtherDeviceAccepted { get; set; }

        /// <summary>The items that may be written although their condition is unknown.</summary>
        public IEnumerable<ItemKey> UnknownConditionsAccepted { get; set; } = new ItemKey[0];

        public bool IncompleteCopyAccepted { get; set; }
        public bool CopyDeclined { get; set; }
        public bool ConverterAccepted { get; set; }

        /// <summary>One for each unlocking step that asks, in their order. Never saved.</summary>
        public IReadOnlyList<RawValue> Passwords { get; set; } = new RawValue[0];
    }
}
