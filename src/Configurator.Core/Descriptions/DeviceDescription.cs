using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Descriptions
{
    public sealed class DescriptionChange
    {
        internal DescriptionChange(int revision, LocalizedText text)
        {
            Revision = revision;
            Text = text;
        }

        public int Revision { get; }
        public LocalizedText Text { get; }
    }

    /// <summary>The "device" section.</summary>
    public sealed class DeviceInfo
    {
        public string Id { get; internal set; }
        public int Revision { get; internal set; }
        public LocalizedText Name { get; internal set; }
        public string Manufacturer { get; internal set; }
        public string Category { get; internal set; }
        public string Author { get; internal set; }
        public string License { get; internal set; }

        /// <summary>The manual and its revision.</summary>
        public string Source { get; internal set; }

        /// <summary>Checked on real hardware.</summary>
        public bool IsVerified { get; internal set; }

        /// <summary>Made or changed by an agent, whose work nobody has checked on real hardware.</summary>
        public bool IsFromAgent { get; internal set; }

        public string FirmwareMin { get; internal set; }
        public string FirmwareMax { get; internal set; }
        public IReadOnlyList<DescriptionChange> Changes { get; internal set; }
    }

    /// <summary>A checked description of one device model. Read-only after reading.</summary>
    public sealed class DeviceDescription
    {
        public const int FormatVersion = 1;

        private readonly Dictionary<ItemKey, Item> _items;

        internal DeviceDescription(DeviceInfo device, IReadOnlyList<InterfaceDefinition> interfaces,
            IReadOnlyList<Group> groups, IReadOnlyDictionary<string, Condition> conditions, Condition running,
            Identification identification, RestoreRules restore, IReadOnlyList<Parameter> parameters)
        {
            Device = device;
            Interfaces = interfaces;
            Groups = groups;
            Conditions = conditions;
            Running = running;
            Identification = identification;
            Restore = restore;
            Parameters = parameters;
            Items = parameters.SelectMany(p => p.Items).ToList();
            _items = Items.ToDictionary(i => i.Key);
        }

        public DeviceInfo Device { get; }
        public IReadOnlyList<InterfaceDefinition> Interfaces { get; }
        public IReadOnlyList<Group> Groups { get; }
        public IReadOnlyDictionary<string, Condition> Conditions { get; }

        /// <summary>True while the equipment is running; null when the description does not define it.</summary>
        public Condition Running { get; }

        public Identification Identification { get; }
        public RestoreRules Restore { get; }

        /// <summary>Rows of the parameter table, in display order; a container has a nested table of its items.</summary>
        public IReadOnlyList<Parameter> Parameters { get; }

        /// <summary>Everything with an address and a value, in display order.</summary>
        public IReadOnlyList<Item> Items { get; }

        /// <summary>The item, or null; a container is not an item.</summary>
        public Item Find(ItemKey key) => _items.TryGetValue(key, out var item) ? item : null;

        public Item Find(string key) => ItemKey.TryParse(key, out var parsed) ? Find(parsed) : null;

        /// <summary>The explanation of a condition: its own, or that of the shared condition it names.</summary>
        public LocalizedText GetText(Condition condition)
        {
            // Named conditions cannot form a circle: ReferenceChecker refuses such a description.
            while (condition is NamedCondition named)
                condition = named.Name == NamedCondition.Running ? Running : Conditions[named.Name];
            return condition?.Text;
        }
    }
}
