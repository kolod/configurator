using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Communication
{
    public enum FindEnd
    {
        /// <summary>A device answers. Whether it is the right one is told by <see cref="DeviceSession.Compare"/>.</summary>
        Found,
        NotFound,
        Cancelled,

        /// <summary>There is no adapter, or none of them can be used.</summary>
        NoPort,

        /// <summary>The description names nothing that may be read during a search.</summary>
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

    public sealed class FindResult
    {
        internal FindResult(FindEnd end, DeviceSession session, int attemptCount, IReadOnlyList<UnusablePort> unusablePorts, FrameRecord frames)
        {
            End = end;
            Session = session;
            AttemptCount = attemptCount;
            UnusablePorts = unusablePorts;
            Frames = frames;
        }

        public FindEnd End { get; }

        /// <summary>The connected device; null unless one was found.</summary>
        public DeviceSession Session { get; }

        /// <summary>With how many settings a device was asked.</summary>
        public int AttemptCount { get; }

        public IReadOnlyList<UnusablePort> UnusablePorts { get; }

        /// <summary>The newest frames of the search; the session continues this record.</summary>
        public FrameRecord Frames { get; }
    }

    /// <summary>Finds a device whose connection settings are not known. Nothing here can write.</summary>
    public static class DeviceFinder
    {
        /// <summary>
        /// Tries the saved connection and then those of the description, until something answers. Each attempt is one
        /// reading of an item that the description names for identification; a refusal is an answer too.
        /// </summary>
        /// <param name="saved">The connection of a version, or null.</param>
        /// <param name="adapters">The adapters that may be used; other devices on them receive the requests too.</param>
        /// <param name="options">For the session; the search uses its timeout. Null for the defaults.</param>
        /// <param name="progress">Told before each attempt.</param>
        public static FindResult Find(DeviceDescription description, ConnectionData saved, IReadOnlyList<AdapterInfo> adapters,
            SessionOptions options = null, IProgress<OperationProgress> progress = null, CancellationToken token = default(CancellationToken)) =>
            Find(description, saved, adapters, options, progress, token, Win32SerialPort.Open, SystemClock.Instance);

        internal static FindResult Find(DeviceDescription description, ConnectionData saved, IReadOnlyList<AdapterInfo> adapters,
            SessionOptions options, IProgress<OperationProgress> progress, CancellationToken token,
            Func<string, ModbusRtuConnection, IByteChannel> openPort, IClock clock)
        {
            var attempts = ConnectionPlanner.GetCandidates(description, saved, adapters)
                .Where(a => a.Settings is ModbusRtuConnection && FindProbe(description, a.Interface) != null);
            using (var search = new Search(description, options ?? SessionOptions.Default, openPort, clock, token))
                return search.Run(attempts, progress, adapters.Count > 0);
        }

        /// <summary>The item to ask for: the probe, or the first one of the identification that function 03 can read.</summary>
        private static Item FindProbe(DeviceDescription description, InterfaceDefinition definition)
        {
            var rules = description.Identification;
            var maxRegisters = (definition.Settings as ModbusRtuSettings)?.MaxRegisters ?? 0;
            return new[] { rules.Probe }.Concat(rules.Match.Select(m => m.Item)).Where(r => r != null)
                .Select(r => description.Find(r.Key))
                .FirstOrDefault(i => (i.GetAddress(definition) as ModbusAddress)?.Area == ModbusArea.Holding &&
                                     RegisterCodec.CountRegisters(i.Representation) <= maxRegisters);
        }

        private sealed class Search : IDisposable
        {
            private readonly DeviceDescription _description;
            private readonly SessionOptions _options;
            private readonly Func<string, ModbusRtuConnection, IByteChannel> _openPort;
            private readonly IClock _clock;
            private readonly CancellationToken _token;
            private readonly FrameRecord _frames = new FrameRecord();
            private readonly List<UnusablePort> _unusable = new List<UnusablePort>();
            private readonly HashSet<string> _skippedPorts = new HashSet<string>();
            private readonly HashSet<(string, int, SerialFrame)> _refusedSettings = new HashSet<(string, int, SerialFrame)>();

            private IByteChannel _channel;
            private string _port;
            private ModbusRtuConnection _settings;

            public Search(DeviceDescription description, SessionOptions options, Func<string, ModbusRtuConnection, IByteChannel> openPort,
                IClock clock, CancellationToken token)
            {
                _description = description;
                _options = options;
                _openPort = openPort;
                _clock = clock;
                _token = token;
            }

            public FindResult Run(IEnumerable<ConnectionAttempt> attempts, IProgress<OperationProgress> progress, bool hasAdapters)
            {
                var total = attempts.Count();
                var (index, asked) = (0, 0);
                foreach (var attempt in attempts)
                {
                    if (_token.IsCancellationRequested)
                        return Finish(FindEnd.Cancelled, asked);
                    index++;
                    if (!IsUsable(attempt))
                        continue;
                    progress?.Report(new OperationProgress(index - 1, total, null, attempt));
                    if (!Connect(attempt))
                        continue;

                    var result = Ask(attempt);
                    if (result.Kind == ExchangeKind.Cancelled)
                        return Finish(FindEnd.Cancelled, asked);
                    asked++;
                    if (result.Kind == ExchangeKind.PortError)
                        Skip(attempt, result.PortFailure);
                    if (!result.IsAnswered)
                        continue;

                    var opened = DeviceSession.Open(_description, attempt, _options, _token, _channel, _clock, _frames);
                    _channel = null; // it belongs to the session, or is closed
                    if (opened.Session != null)
                        return Finish(FindEnd.Found, asked, opened.Session);
                    if (opened.Failure.Kind == ExchangeKind.Cancelled)
                        return Finish(FindEnd.Cancelled, asked);
                    if (opened.Failure.Kind == ExchangeKind.PortError)
                        Skip(attempt, opened.Failure.PortFailure);
                }

                return Finish(total == 0 && hasAdapters ? FindEnd.NotSearchable : asked == 0 ? FindEnd.NoPort : FindEnd.NotFound, asked);
            }

            public void Dispose() => _channel?.Dispose();

            private FindResult Finish(FindEnd end, int asked, DeviceSession session = null) =>
                new FindResult(end, session, asked, _unusable, _frames);

            private bool IsUsable(ConnectionAttempt attempt) =>
                !_skippedPorts.Contains(attempt.Adapter.Port) && !_refusedSettings.Contains(GetLine(attempt));

            private static (string, int, SerialFrame) GetLine(ConnectionAttempt attempt)
            {
                var settings = (ModbusRtuConnection)attempt.Settings;
                return (attempt.Adapter.Port, settings.BaudRate, settings.Frame);
            }

            /// <summary>Opens the port, or changes the settings of the open one.</summary>
            private bool Connect(ConnectionAttempt attempt)
            {
                var settings = (ModbusRtuConnection)attempt.Settings;
                try
                {
                    if (_channel != null && _port != attempt.Adapter.Port)
                        Close();
                    if (_channel == null)
                        _channel = _openPort(attempt.Adapter.Port, settings);
                    else if (settings.BaudRate != _settings.BaudRate || !settings.Frame.Equals(_settings.Frame))
                        _channel.Configure(settings);
                    _port = attempt.Adapter.Port;
                    _settings = settings;
                    return true;
                }
                catch (PortException e)
                {
                    Close();
                    if (e.Failure.Kind == PortFailureKind.Other) // the adapter may accept another speed
                    {
                        _refusedSettings.Add(GetLine(attempt));
                        Report(attempt, e.Failure);
                    }
                    else
                    {
                        Skip(attempt, e.Failure);
                    }

                    return false;
                }
            }

            private ExchangeResult Ask(ConnectionAttempt attempt)
            {
                var item = FindProbe(_description, attempt.Interface);
                var master = new ModbusMaster(_channel, _clock, _frames, (ModbusRtuConnection)attempt.Settings,
                    (ModbusRtuSettings)attempt.Interface.Settings, new SessionOptions(_options.TimeoutMs, 0));
                return master.Read(((ModbusAddress)item.GetAddress(attempt.Interface)).Register,
                    RegisterCodec.CountRegisters(item.Representation), item.Flags.HasFlag(ItemFlags.Secret), _token);
            }

            private void Skip(ConnectionAttempt attempt, PortFailure failure)
            {
                Close();
                _skippedPorts.Add(attempt.Adapter.Port);
                Report(attempt, failure);
            }

            private void Report(ConnectionAttempt attempt, PortFailure failure)
            {
                if (_unusable.All(u => u.Adapter.Port != attempt.Adapter.Port || u.Failure.Kind != failure.Kind))
                    _unusable.Add(new UnusablePort(attempt.Adapter, failure));
            }

            private void Close()
            {
                _channel?.Dispose();
                _channel = null;
            }
        }
    }
}
