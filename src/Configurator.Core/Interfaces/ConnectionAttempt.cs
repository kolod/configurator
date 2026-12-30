using System;
using Configurator.Core.Archives;
using Configurator.Core.Routing;

namespace Configurator.Core.Interfaces
{
    /// <summary>A serial adapter that is present now, in this computer or at the other end of a route.</summary>
    public sealed class AdapterInfo
    {
        /// <param name="port">The name to open, for example "COM7"; empty for a converter.</param>
        /// <param name="serial">
        /// The serial number that the adapter itself reports, or null. An identifier that Windows makes up from the
        /// USB port must not be given here: it changes with the port.
        /// </param>
        /// <param name="route">Where the adapter is, or null for this computer.</param>
        public AdapterInfo(string port, string serial, string vid, string pid, string name = null, Route route = null)
        {
            Port = port ?? throw new ArgumentNullException(nameof(port));
            Serial = serial;
            Vid = vid;
            Pid = pid;
            Name = name;
            Route = route;
        }

        public string Port { get; }
        public string Serial { get; }
        public string Vid { get; }
        public string Pid { get; }

        /// <summary>The name for the user, or null.</summary>
        public string Name { get; }

        /// <summary>The way to the router or converter with this adapter; null for a port of this computer.</summary>
        public Route Route { get; }

        /// <summary>
        /// The line of a converter of another manufacturer. It has no name and tells nothing about its adapter, and speed and frame are set
        /// in the converter.
        /// </summary>
        public bool IsConverter => Route?.IsConverter == true;

        /// <summary>What to save in a version; null for a converter.</summary>
        public AdapterIdentity ToIdentity() => IsConverter ? null : new AdapterIdentity(Serial, Vid, Pid, Port);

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
            if (!definition.Accepts(settings))
                throw new ArgumentException("The settings do not suit the interface.", nameof(settings));
            if (!definition.Accepts(adapter))
                throw new ArgumentException("An adapter is needed for a serial interface only, and not every protocol can use a route.", nameof(adapter));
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
