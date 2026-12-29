using System;
using System.Collections.Generic;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Descriptions
{
    public enum Access { Read, ReadWrite, Write }

    [Flags]
    public enum ItemFlags
    {
        None = 0,
        Dangerous = 1,
        Communication = 2,
        DeviceSpecific = 4,
        Secret = 8,
        Volatile = 16
    }

    public sealed class Group
    {
        internal Group(string id, LocalizedText name)
        {
            Id = id;
            Name = name;
        }

        public string Id { get; }
        public LocalizedText Name { get; }
    }

    /// <summary>One numbered entry of the description, a row of the parameter table.</summary>
    public sealed class Parameter
    {
        internal Parameter(string number, LocalizedText name, LocalizedText description, Group group)
        {
            Number = number;
            Name = name;
            Description = description;
            Group = group;
        }

        public string Number { get; }
        public LocalizedText Name { get; }
        public LocalizedText Description { get; }

        /// <summary>Null when the parameter has no group.</summary>
        public Group Group { get; }

        /// <summary>
        /// The parameter has subparameters: it has no value itself, and its items are the rows of a nested table.
        /// </summary>
        public bool IsContainer { get; internal set; }

        /// <summary>The subparameters in display order, or the parameter itself as the only item.</summary>
        public IReadOnlyList<Item> Items { get; internal set; }
    }

    /// <summary>Something with an address and a value, with all inherited properties applied.</summary>
    public sealed class Item
    {
        internal Item(ItemKey key, Parameter parameter, ItemProperties p, Representation representation)
        {
            Key = key;
            Parameter = parameter;
            Name = p.Name;
            Description = p.Description;
            Addresses = p.Address;
            AccessOrNull = p.Access;
            WriteIf = p.WriteIf;
            VisibleIf = p.VisibleIf;
            Flags = p.Flags ?? ItemFlags.None;
            Order = p.Order ?? 0;
            PauseAfterMs = p.PauseAfterMs ?? 0;
            Representation = representation;
        }

        public ItemKey Key { get; }
        public Parameter Parameter { get; }
        public LocalizedText Name { get; }
        public LocalizedText Description { get; }
        public Access Access => AccessOrNull.GetValueOrDefault();
        public Condition WriteIf { get; }
        public Condition VisibleIf { get; }
        public ItemFlags Flags { get; }

        /// <summary>
        /// A value for diagnosis and not a setting: it can only be read, or it is measured. It is saved, but never written.
        /// </summary>
        public bool IsDiagnostic => Access == Access.Read || Flags.HasFlag(ItemFlags.Volatile);

        /// <summary>Write order in a restore; equal numbers keep the file order.</summary>
        public int Order { get; }

        public int PauseAfterMs { get; }

        public Representation Representation { get; }

        internal Access? AccessOrNull { get; }
        internal AddressMap Addresses { get; }

        /// <summary>The address on an interface, or null when the item is not reachable there.</summary>
        public DeviceAddress GetAddress(InterfaceDefinition definition) => Addresses.Get(definition);

        public override string ToString() => Key.ToString();
    }
}
