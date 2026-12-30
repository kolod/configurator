using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Routing;

namespace Configurator.Core.Interfaces
{
    /// <summary>
    /// The order in which devices are searched on a serial interface (FR-015a, research R-17). It knows neither ports nor
    /// time, only which attempts were answered. For one enumeration.
    /// </summary>
    internal sealed class SearchPlan
    {
        private readonly InterfaceDefinition _definition;
        private readonly AdapterInfo _known;
        private readonly ModbusRtuConnection _saved;

        /// <summary>The saved and the factory settings, once on every port.</summary>
        private readonly IReadOnlyList<ModbusRtuConnection> _first;

        private readonly IReadOnlyList<Port> _ports;

        /// <summary>The ports are the two kinds that one converter can have.</summary>
        private readonly bool _isConverter;

        /// <summary>The converter calls, so that every change of the kind takes long.</summary>
        private readonly bool _isCalled;

        /// <param name="definition">A Modbus RTU interface of the description.</param>
        /// <param name="saved">The previous session, or null; not used if it had another interface.</param>
        /// <param name="baudRate">Only this one, also instead of the saved one; null for those of the description.</param>
        public SearchPlan(DeviceDescription description, InterfaceDefinition definition, IReadOnlyList<AdapterInfo> adapters, ConnectionData saved,
            int? baudRate = null, SerialFrame? frame = null, int? address = null)
        {
            _definition = definition;
            _isConverter = adapters.Any(a => a.IsConverter);
            _isCalled = _isConverter && adapters.Any(a => a.Route.Direction == RouteDirection.Waits);
            var settings = (ModbusRtuSettings)definition.Settings;
            if (_isConverter)
            {
                // Both are set in the converter. The lowest speed only tells how long an answer can take at most (research R-10 of feature 004).
                baudRate = settings.BaudRates.Min();
                frame = settings.Factory.Frame;
            }

            if (saved?.InterfaceId == definition.Id && saved.Settings is ModbusRtuConnection former)
            {
                _saved = Replace(former);
                _known = ConnectionPlanner.FindSaved(description, saved, adapters)?.Adapter;
            }

            _first = new[] { _saved, Replace(settings.Factory) }.Where(s => s != null).Distinct().ToList();
            var lines = (from b in baudRate == null ? settings.BaudRates.OrderByDescending(b => b) : new[] { baudRate.Value }.AsEnumerable()
                         from f in frame == null ? settings.Frames : new[] { frame.Value }
                         select new Line(b, f)).ToList();
            var (min, max) = (address ?? settings.AddressMin, address ?? settings.AddressMax);
            var lastPort = _saved == null ? null : saved.Adapter?.LastPort;
            _ports = adapters.OrderBy(a => a == _known ? 0 : a.Port == lastPort ? 1 : 2).Select(a => new Port(a, _first, lines, min, max)).ToList();

            ModbusRtuConnection Replace(ModbusRtuConnection s) =>
                new ModbusRtuConnection(baudRate ?? s.BaudRate, frame ?? s.Frame, address ?? s.Address);
        }

        /// <summary>The present attempt has the saved or the factory settings, so it is worth a repetition.</summary>
        public bool IsFirst { get; private set; }

        /// <summary>The largest number of attempts that may follow; an answer makes it smaller.</summary>
        public int Left => _ports.Sum(p => p.Left);

        /// <summary>How many of them have the saved or the factory settings.</summary>
        public int FirstLeft => _ports.Sum(p => p.FirstLeft);

        /// <summary>Each attempt depends on what was told about those before it.</summary>
        public IEnumerable<ConnectionAttempt> GetAttempts()
        {
            IsFirst = true;
            // A converter needs a new network connection for each change of the kind.
            foreach (var (settings, port) in _isConverter
                ? from port in _ports from settings in _first select (settings, port)
                : from settings in _first from port in _ports select (settings, port))
            {
                if (port.TakeFirst(settings))
                    yield return new ConnectionAttempt(_definition, settings, port.Adapter, port.Adapter == _known && settings.Equals(_saved));
            }

            IsFirst = false;
            // The order is made here, when it is known which ports have answered.
            foreach (var port in (_isCalled ? _ports.Reverse() : _ports).OrderBy(p => p.IsAnswered ? 0 : 1))
            {
                for (var settings = port.TakeNext(); settings != null; settings = port.TakeNext())
                    yield return new ConnectionAttempt(_definition, settings, port.Adapter, false);
            }
        }

        /// <summary>A device answered: on this port only other addresses are worth trying.</summary>
        public void Answer(ConnectionAttempt attempt)
        {
            Find(attempt).Answer(new Line(attempt));
            if (_isConverter)
                Choose(attempt);
        }

        /// <summary>The converter has this kind, so the other one is left out.</summary>
        public void Choose(ConnectionAttempt attempt)
        {
            foreach (var port in _ports.Where(p => p.Adapter != attempt.Adapter))
                port.Skip();
        }

        /// <summary>The adapter refuses this speed or frame.</summary>
        public void LeaveOut(ConnectionAttempt attempt) => Find(attempt).LeaveOut(new Line(attempt));

        /// <summary>The port cannot be used any more.</summary>
        public void Skip(ConnectionAttempt attempt) => Find(attempt).Skip();

        private Port Find(ConnectionAttempt attempt) => _ports.First(p => p.Adapter == attempt.Adapter);

        /// <summary>What all devices on one line have in common.</summary>
        private struct Line
        {
            private readonly int _baudRate;
            private readonly SerialFrame _frame;

            public Line(int baudRate, SerialFrame frame)
            {
                _baudRate = baudRate;
                _frame = frame;
            }

            public Line(ConnectionAttempt attempt) : this(((ModbusRtuConnection)attempt.Settings).BaudRate, ((ModbusRtuConnection)attempt.Settings).Frame)
            {
            }

            public bool Has(ModbusRtuConnection settings) => settings.BaudRate == _baudRate && settings.Frame.Equals(_frame);
            public ModbusRtuConnection With(int address) => new ModbusRtuConnection(_baudRate, _frame, address);
        }

        private sealed class Port
        {
            private readonly int _min;
            private readonly int _max;
            private readonly HashSet<ModbusRtuConnection> _asked = new HashSet<ModbusRtuConnection>();
            private readonly List<ModbusRtuConnection> _first;

            /// <summary>The first one is the present one.</summary>
            private readonly List<Line> _lines;

            /// <summary>The next address on the present line.</summary>
            private int _next;

            public Port(AdapterInfo adapter, IEnumerable<ModbusRtuConnection> first, IEnumerable<Line> lines, int min, int max)
            {
                Adapter = adapter;
                _first = first.ToList();
                _lines = lines.ToList();
                _next = _min = min;
                _max = max;
            }

            public AdapterInfo Adapter { get; }
            public bool IsAnswered { get; private set; }
            public int FirstLeft => _first.Count;

            public int Left => _first.Count + _lines.Count * (_max - _min + 1) - (_next - _min) - _asked.Concat(_first).Count(WouldFollow);

            /// <summary>The settings are among those that <see cref="TakeNext"/> goes through from now on.</summary>
            private bool WouldFollow(ModbusRtuConnection settings)
            {
                var index = _lines.FindIndex(l => l.Has(settings));
                return index >= 0 && settings.Address >= (index == 0 ? _next : _min) && settings.Address <= _max;
            }

            public bool TakeFirst(ModbusRtuConnection settings) => _first.Remove(settings) && _asked.Add(settings);

            public ModbusRtuConnection TakeNext()
            {
                while (_lines.Count > 0)
                {
                    while (_next <= _max)
                    {
                        var settings = _lines[0].With(_next++);
                        if (!_asked.Contains(settings))
                            return settings;
                    }

                    _lines.RemoveAt(0);
                    _next = _min;
                }

                return null;
            }

            public void Answer(Line line)
            {
                if (IsAnswered)
                    return;
                IsAnswered = true;
                _first.Clear();
                if (_lines.Count == 0 || !_lines[0].Equals(line))
                    _next = _min;
                _lines.Clear();
                _lines.Add(line);
            }

            public void LeaveOut(Line line)
            {
                _first.RemoveAll(line.Has);
                var index = _lines.IndexOf(line);
                if (index < 0)
                    return;
                _lines.RemoveAt(index);
                if (index == 0)
                    _next = _min;
            }

            public void Skip()
            {
                _first.Clear();
                _lines.Clear();
                _next = _min;
            }
        }
    }
}
