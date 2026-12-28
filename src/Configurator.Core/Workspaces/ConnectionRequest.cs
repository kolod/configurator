using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Workspaces
{
    /// <summary>What the user chose for connecting: one connection, or a search on some adapters.</summary>
    public sealed class ConnectionRequest
    {
        private ConnectionRequest(DescriptionEntry description, SessionOptions options)
        {
            Description = description?.Description == null ? throw new ArgumentException("A description is needed.", nameof(description)) : description;
            Options = options ?? SessionOptions.Default;
        }

        public DescriptionEntry Description { get; }

        /// <summary>Null for a search.</summary>
        public ConnectionAttempt Attempt { get; private set; }

        /// <summary>For a search: tried first if it is recognised; may be null.</summary>
        public ConnectionData Saved { get; private set; }

        /// <summary>For a search.</summary>
        public IReadOnlyList<AdapterInfo> Adapters { get; private set; }

        public SessionOptions Options { get; }

        public static ConnectionRequest Direct(DescriptionEntry description, ConnectionAttempt attempt, SessionOptions options = null) =>
            new ConnectionRequest(description, options) { Attempt = attempt ?? throw new ArgumentNullException(nameof(attempt)) };

        public static ConnectionRequest Search(DescriptionEntry description, ConnectionData saved, IReadOnlyList<AdapterInfo> adapters, SessionOptions options = null) =>
            new ConnectionRequest(description, options) { Saved = saved, Adapters = adapters ?? throw new ArgumentNullException(nameof(adapters)) };
    }

    /// <summary>How connecting ended.</summary>
    public sealed class ConnectResult
    {
        internal ConnectResult(Communication.OpenResult opened)
        {
            Failure = opened.Failure;
            Frames = opened.Frames;
        }

        internal ConnectResult(FindResult found)
        {
            SearchEnd = found.End;
            UnusablePorts = found.UnusablePorts;
            Frames = found.Frames;
        }

        public bool Succeeded => Failure == null && (SearchEnd ?? FindEnd.Found) == FindEnd.Found;
        public bool IsCancelled => Failure?.Kind == ExchangeKind.Cancelled || SearchEnd == FindEnd.Cancelled;

        /// <summary>Why one connection failed; null otherwise.</summary>
        public ExchangeResult Failure { get; }

        /// <summary>Null when only one connection was tried.</summary>
        public FindEnd? SearchEnd { get; }

        /// <summary>Ports that were left out of a search.</summary>
        public IReadOnlyList<UnusablePort> UnusablePorts { get; } = new UnusablePort[0];

        internal FrameRecord Frames { get; }

        /// <summary>Why there is no connection, in one or more lines; empty after success.</summary>
        public string GetText(string language)
        {
            var lines = new List<string>();
            if (Failure != null)
                lines.Add(DeviceText.Get(Failure, null, language));
            else if (!Succeeded)
                lines.Add(DeviceText.Get(SearchEnd.Value, language));
            if (!Succeeded)
                lines.AddRange(UnusablePorts.Select(p => p.Adapter.Port + ": " + DeviceText.Get(p.Failure, language)));
            return string.Join(Environment.NewLine, lines);
        }
    }

    /// <summary>What the dialog for connecting starts with.</summary>
    public sealed class ConnectionProposal
    {
        internal ConnectionProposal(DescriptionEntry description, ConnectionData saved, ConnectionRequest last, ProgramSettings settings)
        {
            Description = description;
            Interfaces = description.Description.Interfaces.Where(i => i.Settings is ModbusRtuSettings).ToList();
            var savedSettings = saved?.Settings as ModbusRtuConnection;
            Saved = savedSettings != null && Interfaces.Any(i => i.Id == saved.InterfaceId) ? saved : null;

            if (last?.Description.HasSameBytes(description) != true)
                last = null;
            var attempt = last?.Attempt;
            // The attempt may belong to another object made from the same bytes.
            Interface = Interfaces.FirstOrDefault(i => i.Id == (attempt?.Interface.Id ?? Saved?.InterfaceId)) ?? Interfaces.FirstOrDefault();
            Settings = attempt?.Settings as ModbusRtuConnection ?? (Saved == null ? null : savedSettings) ?? settings?.Connection ??
                       (Interface?.Settings as ModbusRtuSettings)?.Factory;
            Port = attempt?.Adapter.Port ?? (Saved == null ? settings?.Port : null);
            Options = last?.Options ?? SessionOptions.Default;
            IsRepeated = attempt != null;
        }

        public DescriptionEntry Description { get; }

        /// <summary>Those that the program can use; only Modbus RTU so far.</summary>
        public IReadOnlyList<InterfaceDefinition> Interfaces { get; }

        /// <summary>The connection of the file, or null.</summary>
        public ConnectionData Saved { get; }

        /// <summary>For entry by hand.</summary>
        public InterfaceDefinition Interface { get; }

        /// <summary>For entry by hand.</summary>
        public ModbusRtuConnection Settings { get; }

        /// <summary>
        /// For entry by hand; it may be missing now. Null when nothing is known, and also for a saved connection:
        /// Windows may have given its port to another adapter, so the user has to choose.
        /// </summary>
        public string Port { get; }

        public SessionOptions Options { get; }

        /// <summary>The settings are those of an earlier attempt, so they come before the saved ones.</summary>
        public bool IsRepeated { get; }

        /// <summary>The saved connection, or null when its adapter is not recognised with certainty.</summary>
        public ConnectionAttempt FindSaved(IReadOnlyList<AdapterInfo> adapters)
        {
            var first = Saved == null ? null : ConnectionPlanner.GetCandidates(Description.Description, Saved, adapters).FirstOrDefault();
            return first?.IsSaved == true ? first : null;
        }
    }
}
