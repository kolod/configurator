using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;

namespace Configurator.Core.Communication
{
    /// <summary>Finds devices whose connection settings are not known. Nothing here can write.</summary>
    public static class DeviceFinder
    {
        /// <summary>
        /// Tries the settings in the order of <see cref="SearchPlan"/>. Each attempt is one reading of an item that is
        /// harmless to read; a refusal is an answer too. A device that answers is asked who it is.
        /// </summary>
        /// <param name="found">Told about each device at once.</param>
        /// <param name="progress">Told before each attempt.</param>
        public static SearchResult Find(SearchRequest request, Action<FoundDevice> found, IProgress<OperationProgress> progress = null,
            CancellationToken token = default(CancellationToken)) =>
            Find(request, found, progress, token, SerialLine.Open, SystemClock.Instance);

        internal static SearchResult Find(SearchRequest request, Action<FoundDevice> found, IProgress<OperationProgress> progress,
            CancellationToken token, Func<AdapterInfo, ModbusRtuConnection, ILine> openLine, IClock clock)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            if (found == null)
                throw new ArgumentNullException(nameof(found));
            using (var search = new Search(request, openLine, clock, token))
                return search.Run(found, progress);
        }

        /// <summary>
        /// The item to ask for: the probe, or the first one of the rules, or else of all parameters, that function 03 can
        /// read. The answer to a secret one would be of no use, because it is hidden everywhere.
        /// </summary>
        private static Item FindProbe(DeviceDescription description, InterfaceDefinition definition)
        {
            var rules = description.Identification;
            var maxRegisters = ((ModbusRtuSettings)definition.Settings).MaxRegisters;
            return new[] { rules.Probe }.Concat(rules.Match.Select(m => m.Item)).Where(r => r != null)
                .Select(r => description.Find(r.Key)).Concat(description.Items)
                .FirstOrDefault(i => i.Access != Access.Write && !i.Flags.HasFlag(ItemFlags.Secret) &&
                                     (i.GetAddress(definition) as ModbusAddress)?.Area == ModbusArea.Holding &&
                                     RegisterCodec.CountRegisters(i.Representation) <= maxRegisters);
        }

        /// <summary>See the table in research R-18.</summary>
        internal static DeviceKind GetKind(DeviceDescription description, IReadOnlyList<IdentityCheck> checks, bool isPrevious) =>
            checks.Any(c => c.State == IdentityState.Mismatch) ? DeviceKind.OtherType :
            isPrevious ? DeviceKind.Previous :
            description.Identification.IsIdentifiable && checks.All(c => c.State == IdentityState.Match) ? DeviceKind.Identified : DeviceKind.NotIdentified;

        private sealed class Search : IDisposable
        {
            /// <summary>The end of a timeout is noticed up to this much later, see <see cref="IByteChannel.Read"/>.</summary>
            private const int SliceMs = 50;

            /// <summary>For the network and a converter.</summary>
            private static readonly double ConverterMs = RouteTimes.Default.Network.TotalMilliseconds;

            private readonly SearchRequest _request;
            private readonly DeviceDescription _description;
            private readonly SessionOptions _once;
            private readonly Func<AdapterInfo, ModbusRtuConnection, ILine> _openLine;
            private readonly IClock _clock;
            private readonly CancellationToken _token;
            private readonly FrameRecord _frames = new FrameRecord();
            private readonly List<UnusablePort> _unusable = new List<UnusablePort>();
            private readonly SearchPlan _plan;
            private readonly Item _probe;

            private ILine _line;
            private AdapterInfo _adapter;
            private ModbusRtuConnection _settings;

            public Search(SearchRequest request, Func<AdapterInfo, ModbusRtuConnection, ILine> openLine, IClock clock, CancellationToken token)
            {
                _request = request;
                _description = request.Description.Description;
                _once = new SessionOptions(request.Options.TimeoutMs, 0);
                _openLine = openLine;
                _clock = clock;
                _token = token;
                _probe = FindProbe(_description, request.Interface);
                _plan = new SearchPlan(_description, request.Interface, request.Adapters, request.Saved, request.BaudRate, request.Frame, request.Address);
            }

            public SearchResult Run(Action<FoundDevice> found, IProgress<OperationProgress> progress)
            {
                var (tried, asked, count) = (0, 0, 0);
                if (_probe == null)
                    return Finish(SearchEnd.NotSearchable);
                foreach (var attempt in _plan.GetAttempts())
                {
                    if (_token.IsCancellationRequested)
                        return Finish(SearchEnd.Cancelled);
                    progress?.Report(new OperationProgress(tried++, tried + _plan.Left, null, attempt, GetLongestRest()));
                    if (!Connect(attempt))
                        continue;

                    var result = Ask(attempt);
                    if (result.Kind == ExchangeKind.Cancelled)
                        return Finish(SearchEnd.Cancelled);
                    asked++;
                    // It may have told that no device has answered, which only one kind can.
                    if ((_line as ConverterLine)?.IsConfirmed == true)
                        _plan.Choose(attempt);
                    if (result.Kind == ExchangeKind.PortError)
                        Skip(attempt, result.PortFailure);
                    if (!result.IsAnswered)
                        continue;

                    _plan.Answer(attempt);
                    var opened = DeviceSession.Identify(_description, attempt, _request.Options, _token, _line, _clock, _frames);
                    if (opened.Failure?.Kind == ExchangeKind.Cancelled)
                        return Finish(SearchEnd.Cancelled);
                    if (opened.Failure?.Kind == ExchangeKind.PortError)
                    {
                        Skip(attempt, opened.Failure.PortFailure);
                        continue;
                    }

                    count++;
                    found(Describe(attempt, opened.Session));
                }

                if (_token.IsCancellationRequested)
                    return Finish(SearchEnd.Cancelled);
                return Finish(asked == 0 ? SearchEnd.NoPort : SearchEnd.Finished);

                SearchResult Finish(SearchEnd end) => new SearchResult(end, count, asked, _unusable, _frames);
            }

            public void Dispose() => Close();

            /// <summary>If no further device answers, with the present attempt.</summary>
            private TimeSpan GetLongestRest()
            {
                var settings = (ModbusRtuSettings)_request.Interface.Settings;
                var repeated = _plan.FirstLeft + (_plan.IsFirst ? 1 : 0);
                return Milliseconds.ToTime((1.0 + _plan.Left + (double)repeated * _request.Options.Repetitions) *
                                           ((_request.Options.TimeoutMs ?? settings.TimeoutMs) + settings.PauseMs + SliceMs + (_request.Adapters.Any(a => a.IsConverter) ? ConverterMs : 0)));
            }

            /// <param name="session">Null if the device did not say anything about itself.</param>
            private FoundDevice Describe(ConnectionAttempt attempt, DeviceSession session)
            {
                var identity = session?.Identity ?? new DeviceIdentity(null, null, null);
                var checks = (session?.Compare(null) ?? IdentityComparer.Compare(_description, null, ValueLookup.Empty)).Checks;
                var isPrevious = IdentityComparer.IsSame(_request.SavedDevice, _request.Saved?.Settings, identity, attempt.Settings);
                return new FoundDevice(attempt, identity, GetKind(_description, checks, isPrevious), checks);
            }

            /// <summary>Opens the port, or changes the settings of the open one.</summary>
            private bool Connect(ConnectionAttempt attempt)
            {
                var settings = (ModbusRtuConnection)attempt.Settings;
                try
                {
                    if (_line != null && _adapter != attempt.Adapter)
                        Close();
                    if (_line == null)
                        _line = _openLine(attempt.Adapter, settings);
                    else if (settings.BaudRate != _settings.BaudRate || !settings.Frame.Equals(_settings.Frame))
                        _line.Configure(settings);
                    _adapter = attempt.Adapter;
                    _settings = settings;
                    return true;
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
                catch (PortException e)
                {
                    if (e.Failure.Kind == PortFailureKind.Other) // the adapter may accept another speed
                    {
                        Close();
                        _plan.LeaveOut(attempt);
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
                var master = new ModbusMaster(_line, _clock, _frames, (ModbusRtuConnection)attempt.Settings,
                    (ModbusRtuSettings)attempt.Interface.Settings, _plan.IsFirst ? _request.Options : _once);
                return master.Read(((ModbusAddress)_probe.GetAddress(attempt.Interface)).Register,
                    RegisterCodec.CountRegisters(_probe.Representation), false, _token);
            }

            private void Skip(ConnectionAttempt attempt, PortFailure failure)
            {
                Close();
                _plan.Skip(attempt);
                Report(attempt, failure);
            }

            private void Report(ConnectionAttempt attempt, PortFailure failure)
            {
                if (_unusable.All(u => u.Adapter != attempt.Adapter || u.Failure.Kind != failure.Kind))
                    _unusable.Add(new UnusablePort(attempt.Adapter, failure));
            }

            private void Close()
            {
                _line?.Dispose();
                _line = null;
            }
        }
    }
}
