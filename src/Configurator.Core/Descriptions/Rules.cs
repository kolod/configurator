using System.Collections.Generic;
using Configurator.Core.Interfaces;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Descriptions
{
    /// <summary>How to find out whether the connected device is the described one (FR-007).</summary>
    public sealed class Identification
    {
        internal static readonly Identification None =
            new Identification(new ComparisonCondition[0], null, null, null, null);

        internal Identification(IReadOnlyList<ComparisonCondition> match, ItemReference probe, ItemReference model,
            ItemReference firmware, ItemReference serial)
        {
            Match = match;
            Probe = probe;
            Model = model;
            Firmware = firmware;
            Serial = serial;
        }

        /// <summary>All must be true for the described device.</summary>
        public IReadOnlyList<ComparisonCondition> Match { get; }

        /// <summary>An item that is harmless to read and only shows that a device is present.</summary>
        public ItemReference Probe { get; }

        public ItemReference Model { get; }
        public ItemReference Firmware { get; }
        public ItemReference Serial { get; }

        /// <summary>There are rules that confirm the type of a device.</summary>
        public bool IsIdentifiable => Match.Count > 0;
    }

    /// <summary>One write of a raw value during unlocking or permanent storing.</summary>
    public sealed class WriteStep
    {
        internal WriteStep(ItemReference item, AddressMap address, DataType? type, int length, ByteOrder byteOrder, RawValue value,
            LocalizedText ask, int pauseAfterMs, TextNode rawNode)
        {
            Item = item;
            Address = address;
            Type = type;
            Length = length;
            ByteOrder = byteOrder;
            Value = value;
            Ask = ask;
            PauseAfterMs = pauseAfterMs;
            RawNode = ValueNode = rawNode;
        }

        /// <summary>The item to write, or null when the step has its own address and type.</summary>
        public ItemReference Item { get; }

        public DataType? Type { get; }
        public int Length { get; }

        /// <summary>Of a step with its own address; an item has its own.</summary>
        internal ByteOrder ByteOrder { get; }

        /// <summary>The raw value; null when the user must be asked.</summary>
        public RawValue Value { get; internal set; }

        /// <summary>The question for the user, whose answer is never saved.</summary>
        public LocalizedText Ask { get; }

        public int PauseAfterMs { get; }

        public DeviceAddress GetAddress(InterfaceDefinition definition) => Address?.Get(definition);

        internal AddressMap Address { get; }

        /// <summary>The value text until the type of the referenced item is known.</summary>
        internal TextNode RawNode { get; set; }

        /// <summary>Where the value for an item stands; null if the user is asked or the step has its own address.</summary>
        internal TextNode ValueNode { get; }
    }

    public sealed class RestoreRules
    {
        internal static readonly RestoreRules None = new RestoreRules(new WriteStep[0], new WriteStep[0], false);

        internal RestoreRules(IReadOnlyList<WriteStep> unlock, IReadOnlyList<WriteStep> commit, bool restart)
        {
            Unlock = unlock;
            Commit = commit;
            Restart = restart;
        }

        public IReadOnlyList<WriteStep> Unlock { get; }
        public IReadOnlyList<WriteStep> Commit { get; }

        /// <summary>The user must restart the device after a restore.</summary>
        public bool Restart { get; }
    }
}
