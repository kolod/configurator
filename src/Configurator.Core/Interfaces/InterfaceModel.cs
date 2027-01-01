using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Routing;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Interfaces
{
    /// <summary>An address in the form of one address family. Compared by value.</summary>
    public abstract class DeviceAddress
    {
        /// <summary>What a value of this type occupies in the device. Two values overlap if they share a bit of a place.</summary>
        internal abstract IEnumerable<DevicePlace> GetPlaces(DataType type, int length);
    }

    /// <summary>Some bits of a register, or a whole named parameter.</summary>
    internal struct DevicePlace
    {
        public DevicePlace(string key, int mask) => (Key, Mask) = (key, mask);

        public string Key { get; }
        public int Mask { get; }
    }

    /// <summary>Type-specific settings of an interface in a description.</summary>
    public abstract class InterfaceSettings
    {
    }

    /// <summary>Concrete settings of one connection. Compared by value.</summary>
    public abstract class ConnectionSettings
    {
    }

    /// <summary>One way to connect to the device.</summary>
    public sealed class InterfaceDefinition
    {
        internal InterfaceDefinition(string id, string typeName, LocalizedText name, IInterfaceType type,
            InterfaceSettings settings)
        {
            Id = id;
            TypeName = typeName;
            Name = name;
            Type = type;
            Settings = settings;
        }

        public string Id { get; }
        public string TypeName { get; }
        public LocalizedText Name { get; }

        /// <summary>False for a type that this program does not know; it has no settings then.</summary>
        public bool IsSupported => Type != null;

        /// <summary>Whether the device can also be reached through a router or converter of this kind.</summary>
        public bool CanUseRoute(RouteKind kind) => IsSupported && Type.CanUseRoute(kind);

        public InterfaceSettings Settings { get; }
        internal IInterfaceType Type { get; }

        /// <summary>Whether settings can be used with this interface; they may lie outside the search ranges.</summary>
        public bool Accepts(ConnectionSettings settings) => IsSupported && Type.Accepts(Settings, settings);

        /// <summary>Whether the device can be reached through the adapter; null is a network connection.</summary>
        public bool Accepts(AdapterInfo adapter) =>
            IsSupported && Type.UsesAdapter == (adapter != null) && (adapter?.Route == null || Type.CanUseRoute(adapter.Route.Kind));
    }

    /// <summary>Everything the core must know about one interface type. Adding a type means adding one class.</summary>
    internal interface IInterfaceType
    {
        string Name { get; }

        /// <summary>Types with the same family share the addresses of the parameters.</summary>
        string AddressFamily { get; }

        /// <summary>The device is reached through a serial adapter and not through the network.</summary>
        bool UsesAdapter { get; }

        /// <summary>Whether the frames can go through a router or converter of this kind.</summary>
        bool CanUseRoute(RouteKind kind);

        InterfaceSettings ReadSettings(NodeFields fields);

        /// <summary>Null when the address has problems, which are reported.</summary>
        DeviceAddress ReadAddress(TextNode node, NodeFields owner);

        /// <summary>The address moved on by a number of registers or the like; <see cref="CheckAddress"/> checks its range.</summary>
        DeviceAddress MoveAddress(DeviceAddress address, int offset);

        /// <summary>Checks the address together with the type, length and access of the item.</summary>
        void CheckAddress(DeviceAddress address, DataType type, int length, Access access,
            Action<ProblemCode, object[]> report);

        /// <summary>The settings of a saved connection; null when they have problems, which are reported.</summary>
        ConnectionSettings ReadConnection(NodeFields fields);

        void WriteConnection(ConnectionSettings settings, JsonWriter json);

        /// <summary>Whether settings entered by the user can be used at all; they may lie outside the search ranges.</summary>
        /// <param name="definition">The settings in the description.</param>
        bool Accepts(InterfaceSettings definition, ConnectionSettings settings);

        /// <summary>Checks that the address belongs to the device and not to its neighbour.</summary>
        void CheckInDevice(InterfaceSettings settings, DeviceAddress address, Action<ProblemCode, object[]> report);

        /// <summary>The device uses the address for another purpose, so nothing may be written there.</summary>
        bool IsReserved(InterfaceSettings settings, DeviceAddress address);
    }

    internal static class InterfaceTypes
    {
        public static IReadOnlyDictionary<string, IInterfaceType> All { get; } =
            new IInterfaceType[] { new ModbusRtuInterface(), new ModbusTcpInterface(), new OvenInterface() }.ToDictionary(t => t.Name);

        public static bool IsFamily(string name) => All.Values.Any(t => t.AddressFamily == name);
    }

    /// <summary>The addresses of one item by address family or interface id.</summary>
    internal sealed class AddressMap
    {
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);

        public AddressMap(SourcePosition position) => Position = position;

        public SourcePosition Position { get; }

        /// <summary>Some address has a reported problem, so a missing address must not be reported again.</summary>
        public bool IsBroken { get; set; }

        public IEnumerable<Entry> Entries => _entries.Values;

        public void Add(string key, DeviceAddress address, IInterfaceType type, SourcePosition position) =>
            _entries.Add(key, new Entry(address, type, position));

        /// <summary>The same addresses moved on for a further subparameter.</summary>
        public AddressMap Move(int offset)
        {
            var result = new AddressMap(Position) { IsBroken = IsBroken };
            foreach (var entry in _entries)
                result.Add(entry.Key, entry.Value.Type.MoveAddress(entry.Value.Address, offset), entry.Value.Type, entry.Value.Position);
            return result;
        }

        public DeviceAddress Get(InterfaceDefinition definition) => Find(definition)?.Address;

        public Entry Find(InterfaceDefinition definition)
        {
            if (!definition.IsSupported)
                return null;
            return (definition.Id != null && _entries.TryGetValue(definition.Id, out var entry)) ||
                   _entries.TryGetValue(definition.Type.AddressFamily, out entry)
                ? entry
                : null;
        }

        internal sealed class Entry
        {
            public Entry(DeviceAddress address, IInterfaceType type, SourcePosition position)
            {
                Address = address;
                Type = type;
                Position = position;
            }

            public DeviceAddress Address { get; }
            public IInterfaceType Type { get; }
            public SourcePosition Position { get; }
        }
    }
}
