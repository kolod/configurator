using System;
using Configurator.Core.Archives;

namespace Configurator.Core.Interfaces
{
    /// <summary>A serial adapter that is present in the computer now.</summary>
    public sealed class AdapterInfo
    {
        /// <param name="port">The name to open, for example "COM7".</param>
        /// <param name="serial">
        /// The serial number that the adapter itself reports, or null. An identifier that Windows makes up from the
        /// USB port must not be given here: it changes with the port.
        /// </param>
        public AdapterInfo(string port, string serial, string vid, string pid, string name = null)
        {
            Port = port ?? throw new ArgumentNullException(nameof(port));
            Serial = serial;
            Vid = vid;
            Pid = pid;
            Name = name;
        }

        public string Port { get; }
        public string Serial { get; }
        public string Vid { get; }
        public string Pid { get; }

        /// <summary>The name for the user, or null.</summary>
        public string Name { get; }

        /// <summary>What to save in a version.</summary>
        public AdapterIdentity ToIdentity() => new AdapterIdentity(Serial, Vid, Pid, Port);

        /// <summary>False unless all three properties are known and equal, because many adapters have no serial number.</summary>
        public bool IsSameAs(AdapterIdentity saved) =>
            saved != null && AreEqual(Serial, saved.Serial) && AreEqual(Vid, saved.Vid) && AreEqual(Pid, saved.Pid);

        // Windows writes the identifiers in upper or lower case, depending on where they are read.
        private static bool AreEqual(string first, string second) =>
            !string.IsNullOrWhiteSpace(first) && !string.IsNullOrWhiteSpace(second) &&
            string.Equals(first.Trim(), second.Trim(), StringComparison.OrdinalIgnoreCase);

        public override string ToString() => Name == null ? Port : $"{Port} ({Name})";
    }

    /// <summary>One way to try to reach the device.</summary>
    public sealed class ConnectionAttempt
    {
        internal ConnectionAttempt(InterfaceDefinition definition, ConnectionSettings settings, AdapterInfo adapter, bool isSaved)
        {
            Interface = definition;
            Settings = settings;
            Adapter = adapter;
            IsSaved = isSaved;
        }

        /// <summary>
        /// An attempt with settings entered by the user. They may lie outside the search ranges of the description.
        /// </summary>
        /// <exception cref="ArgumentException">The settings or the adapter do not suit the interface.</exception>
        public static ConnectionAttempt Manual(InterfaceDefinition definition, ConnectionSettings settings, AdapterInfo adapter)
        {
            if (definition == null)
                throw new ArgumentNullException(nameof(definition));
            if (!definition.IsSupported)
                throw new ArgumentException("The interface type is not supported.", nameof(definition));
            if (!definition.Type.Accepts(settings))
                throw new ArgumentException("The settings do not suit the interface.", nameof(settings));
            if (definition.Type.UsesAdapter != (adapter != null))
                throw new ArgumentException("An adapter is needed for a serial interface only.", nameof(adapter));
            return new ConnectionAttempt(definition, settings, adapter, false);
        }

        public InterfaceDefinition Interface { get; }

        /// <summary>For a network without saved data the host is missing and must be asked from the user.</summary>
        public ConnectionSettings Settings { get; }

        /// <summary>Null for a network connection.</summary>
        public AdapterInfo Adapter { get; }

        /// <summary>The connection of the saved version, not a part of the search.</summary>
        public bool IsSaved { get; }

        public override string ToString() => $"{Interface.Id} {Adapter?.Port} {Settings}";
    }
}
