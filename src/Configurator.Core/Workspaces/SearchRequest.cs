using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Workspaces
{
    /// <summary>Where and how to look for devices of one description.</summary>
    public sealed class SearchRequest
    {
        /// <param name="proposal">Gives the description and the previous session.</param>
        /// <param name="definition">One of <see cref="ConnectionProposal.Interfaces"/>.</param>
        /// <param name="adapters">Other devices on them receive the requests too.</param>
        /// <param name="baudRate">Null for all of the description; a given one may be another.</param>
        /// <param name="frame">Null for all of the description.</param>
        /// <param name="address">Null for all of the description.</param>
        /// <param name="options">Null for the defaults.</param>
        /// <exception cref="ArgumentException">The interface is another one, a value is not possible with Modbus, or speed or frame are given for a converter.</exception>
        public SearchRequest(ConnectionProposal proposal, InterfaceDefinition definition, IReadOnlyList<AdapterInfo> adapters,
            int? baudRate = null, SerialFrame? frame = null, int? address = null, SessionOptions options = null)
        {
            if (proposal == null)
                throw new ArgumentNullException(nameof(proposal));
            if (!proposal.Interfaces.Contains(definition))
                throw new ArgumentException("The interface is not one of the proposal.", nameof(definition));
            // Both are set in a converter; the program can neither choose nor find them (FR-021b of feature 004).
            if ((baudRate != null || frame != null) && adapters?.Any(a => a.IsConverter) == true)
                throw new ArgumentException("A converter has its own speed and frame.");
            var factory = ((ModbusRtuSettings)definition.Settings).Factory;
            if (!definition.Type.Accepts(new ModbusRtuConnection(baudRate ?? factory.BaudRate, frame ?? factory.Frame, address ?? factory.Address)))
                throw new ArgumentException("The settings do not suit the interface.");
            Description = proposal.Description;
            Saved = proposal.Saved;
            SavedDevice = proposal.SavedDevice;
            Interface = definition;
            Adapters = adapters?.ToList() ?? throw new ArgumentNullException(nameof(adapters));
            BaudRate = baudRate;
            Frame = frame;
            Address = address;
            Options = options ?? SessionOptions.Default;
        }

        public DescriptionEntry Description { get; }
        public InterfaceDefinition Interface { get; }
        public IReadOnlyList<AdapterInfo> Adapters { get; }
        public int? BaudRate { get; }
        public SerialFrame? Frame { get; }
        public int? Address { get; }

        /// <summary>The connection of the previous session, or null.</summary>
        public ConnectionData Saved { get; }

        /// <summary>The device of the previous session, or null.</summary>
        public DeviceIdentity SavedDevice { get; }

        /// <summary>The repetitions are only for the saved and the factory settings and for a device that has answered.</summary>
        public SessionOptions Options { get; }
    }

    /// <summary>What is known about a device that answered (research R-18).</summary>
    public enum DeviceKind
    {
        /// <summary>The device of the previous session.</summary>
        Previous,

        /// <summary>All rules of the description are fulfilled.</summary>
        Identified,

        /// <summary>There are no rules, or they could not be checked: it may be of another type.</summary>
        NotIdentified,

        /// <summary>It contradicts the description.</summary>
        OtherType
    }

    /// <summary>A device that answered during a search.</summary>
    public sealed class FoundDevice
    {
        internal FoundDevice(ConnectionAttempt attempt, DeviceIdentity identity, DeviceKind kind, IReadOnlyList<IdentityCheck> checks)
        {
            Attempt = attempt;
            Identity = identity;
            Kind = kind;
            Checks = checks;
        }

        /// <summary>For connecting to it.</summary>
        public ConnectionAttempt Attempt { get; }

        /// <summary>What it told about itself; every part may be missing.</summary>
        public DeviceIdentity Identity { get; }

        public DeviceKind Kind { get; }

        /// <summary>The comparison with the description.</summary>
        public IReadOnlyList<IdentityCheck> Checks { get; }
    }

    public enum SearchEnd
    {
        /// <summary>Everything was tried, whether something was found or not.</summary>
        Finished,
        Cancelled,

        /// <summary>There is no adapter, or none of them can be used.</summary>
        NoPort,

        /// <summary>The description has nothing that may be read during a search.</summary>
        NotSearchable
    }

    /// <summary>A port that was left out of a search, or could not be used with some settings.</summary>
    public sealed class UnusablePort
    {
        internal UnusablePort(AdapterInfo adapter, PortFailure failure)
        {
            Adapter = adapter;
            Failure = failure;
        }

        public AdapterInfo Adapter { get; }
        public PortFailure Failure { get; }
    }

    /// <summary>How a search ended. No port is held any more.</summary>
    public sealed class SearchResult
    {
        internal SearchResult(SearchEnd end, int deviceCount, int attemptCount, IReadOnlyList<UnusablePort> unusablePorts, FrameRecord frames)
        {
            End = end;
            DeviceCount = deviceCount;
            AttemptCount = attemptCount;
            UnusablePorts = unusablePorts;
            Frames = frames;
        }

        public SearchEnd End { get; }
        public int DeviceCount { get; }

        /// <summary>With how many settings a device was asked.</summary>
        public int AttemptCount { get; }

        public IReadOnlyList<UnusablePort> UnusablePorts { get; }

        /// <summary>The newest frames of the search.</summary>
        public FrameRecord Frames { get; }
    }
}
