using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Values;

namespace Configurator.Core.Archives
{
    /// <summary>Where the values of a version come from.</summary>
    public enum ValueOrigin
    {
        /// <summary>Read from a device.</summary>
        Device,

        /// <summary>Edited by hand.</summary>
        Manual,

        /// <summary>Saved automatically before a restore.</summary>
        BeforeRestore
    }

    /// <summary>Why an item has no value in a version.</summary>
    public enum UnreadReason
    {
        Timeout,
        Rejected,
        InvalidResponse,
        Cancelled,
        WriteOnly,
        Secret,

        /// <summary>The program cannot reach the item through the interface that was used.</summary>
        Unsupported
    }

    /// <summary>What a device told about itself, as displayed texts; null where it is not known.</summary>
    public sealed class DeviceIdentity
    {
        public DeviceIdentity(string model, string firmware, string serial)
        {
            Model = model;
            Firmware = firmware;
            Serial = serial;
        }

        public string Model { get; }
        public string Firmware { get; }
        public string Serial { get; }
    }

    /// <summary>The adapter that was used; null where a property is not known.</summary>
    public sealed class AdapterIdentity
    {
        public AdapterIdentity(string serial, string vid, string pid, string lastPort)
        {
            Serial = serial;
            Vid = vid;
            Pid = pid;
            LastPort = lastPort;
        }

        public string Serial { get; }
        public string Vid { get; }
        public string Pid { get; }

        /// <summary>Only a hint for the user: Windows may give the adapter another port.</summary>
        public string LastPort { get; }
    }

    /// <summary>How the device was connected, for a quick reconnection.</summary>
    public sealed class ConnectionData
    {
        /// <param name="route">The way to the router with the adapter; null for an adapter of this computer.</param>
        public ConnectionData(InterfaceDefinition definition, ConnectionSettings settings, AdapterIdentity adapter = null, Route route = null)
            : this(definition.Id, definition.TypeName, settings ?? throw new ArgumentNullException(nameof(settings)), adapter, route)
        {
            if (!definition.IsSupported)
                throw new ArgumentException("The interface type is not supported.", nameof(definition));
        }

        internal ConnectionData(string interfaceId, string typeName, ConnectionSettings settings, AdapterIdentity adapter, Route route = null)
        {
            InterfaceId = interfaceId;
            TypeName = typeName;
            Settings = settings;
            Adapter = adapter;
            Route = route;
        }

        public string InterfaceId { get; }
        public string TypeName { get; }

        /// <summary>Null when the file names an interface type that this program does not know, or a route that is not possible.</summary>
        public ConnectionSettings Settings { get; }

        /// <summary>Null for a network connection.</summary>
        public AdapterIdentity Adapter { get; }

        /// <summary>The way to the line behind a network; null for a direct connection.</summary>
        public Route Route { get; }
    }

    /// <summary>All values of one device at one moment. Read-only; a stored version is never changed.</summary>
    public sealed class ValueVersion : IValueLookup
    {
        /// <summary>A draft that is not stored yet.</summary>
        /// <param name="description">The description by which the values were read or edited.</param>
        /// <param name="created">Kept with a precision of one second.</param>
        /// <param name="program">Version of the program.</param>
        /// <param name="unread">Items without a value; an item must not be in both collections.</param>
        /// <param name="agent">What the agent calls itself, if one was the reason for this version.</param>
        public ValueVersion(DeviceDescription description, DateTimeOffset created, ValueOrigin origin, string program,
            IReadOnlyDictionary<ItemKey, RawValue> values, IReadOnlyDictionary<ItemKey, UnreadReason> unread = null,
            string comment = null, string author = null, DeviceIdentity device = null, ConnectionData connection = null, string agent = null)
            : this(0, description.Device.Id, description.Device.Revision, created, origin,
                program ?? throw new ArgumentNullException(nameof(program)), comment, author, device, connection,
                values.ToDictionary(v => v.Key, v => v.Value),
                unread?.ToDictionary(u => u.Key, u => u.Value) ?? new Dictionary<ItemKey, UnreadReason>(), false, agent)
        {
            if (Unread.Keys.Any(Values.ContainsKey))
                throw new ArgumentException("An item cannot be both read and unread.", nameof(unread));
            IsComplete = HasEverything(description, Values, Unread);
        }

        internal ValueVersion(int number, string descriptionId, int descriptionRevision, DateTimeOffset created,
            ValueOrigin origin, string program, string comment, string author, DeviceIdentity device,
            ConnectionData connection, IReadOnlyDictionary<ItemKey, RawValue> values,
            IReadOnlyDictionary<ItemKey, UnreadReason> unread, bool isComplete, string agent = null)
        {
            Agent = RouteIdentity.Clean(agent);
            Number = number;
            DescriptionId = descriptionId;
            DescriptionRevision = descriptionRevision;
            Created = created;
            Origin = origin;
            Program = program;
            Comment = comment;
            Author = author;
            Device = device;
            Connection = connection;
            Values = values;
            Unread = unread;
            IsComplete = isComplete;
        }

        /// <summary>The same draft with a comment of the user; an empty one is left out.</summary>
        internal ValueVersion WithComment(string comment) => new ValueVersion(Number, DescriptionId, DescriptionRevision, Created, Origin, Program,
            string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(), Author, Device, Connection, Values, Unread, IsComplete, Agent);

        /// <summary>The same draft, saved at another time.</summary>
        internal ValueVersion WithTime(DateTimeOffset created) => new ValueVersion(Number, DescriptionId, DescriptionRevision, created, Origin, Program, Comment, Author, Device, Connection, Values,
            Unread, IsComplete, Agent);

        /// <summary>Position in the history, from 1; 0 for a draft.</summary>
        public int Number { get; }

        public string DescriptionId { get; }
        public int DescriptionRevision { get; }
        public DateTimeOffset Created { get; }
        public ValueOrigin Origin { get; }
        public string Program { get; }
        public string Comment { get; }
        public string Author { get; }

        /// <summary>
        /// The name that an agent told, if this version was saved because of it; otherwise null. At most 100 characters that can be shown in one line. Nobody
        /// has checked it.
        /// </summary>
        public string Agent { get; }

        public DeviceIdentity Device { get; }
        public ConnectionData Connection { get; }
        public IReadOnlyDictionary<ItemKey, RawValue> Values { get; }
        public IReadOnlyDictionary<ItemKey, UnreadReason> Unread { get; }

        /// <summary>Every item that belongs in a backup has a value or cannot have one.</summary>
        public bool IsComplete { get; }

        public RawValue Find(ItemKey key) => Values.TryGetValue(key, out var value) ? value : null;

        /// <summary>"Completeness" in data-model.md. A value that does not fit its item counts as missing.</summary>
        internal static bool HasEverything(DeviceDescription description, IReadOnlyDictionary<ItemKey, RawValue> values,
            IReadOnlyDictionary<ItemKey, UnreadReason> unread) =>
            description.Items.Where(i => !i.Flags.HasFlag(ItemFlags.Volatile)).All(i =>
                values.TryGetValue(i.Key, out var value)
                    ? value.Fits(i.Representation.Type, i.Representation.Length)
                    : unread.TryGetValue(i.Key, out var reason) &&
                      (reason == UnreadReason.WriteOnly || reason == UnreadReason.Secret));
    }
}
