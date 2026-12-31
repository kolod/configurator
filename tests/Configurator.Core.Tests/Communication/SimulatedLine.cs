using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>One request on a line, whoever it was for.</summary>
    internal sealed class LineRequest
    {
        public LineRequest(string port, SerialConnection settings, byte[] frame)
        {
            Port = port;
            // By the frame: a router opens a port without knowing the protocol.
            var request = IsOven(frame) ? new OvenRequest(frame, TimeSpan.Zero) : null;
            Settings = request != null ? new OvenConnection(settings.BaudRate, settings.Frame, request.Address)
                : (SerialConnection)new ModbusRtuConnection(settings.BaudRate, settings.Frame, frame[0]);
            Request = request ?? new ReceivedRequest(frame, TimeSpan.Zero);
        }

        public string Port { get; }

        /// <summary>Those of the port, with the address that was asked.</summary>
        public SerialConnection Settings { get; }

        public ReceivedRequest Request { get; }
        public override string ToString() => $"{Port} {Settings}";

        private static bool IsOven(byte[] frame) => frame[0] == '#' && frame.Last() == '\r' && frame.Skip(1).Take(frame.Length - 2).All(b => b >= 'G' && b <= 'V');
    }

    /// <summary>A serial adapter with any number of devices, which may differ in address, speed and frame.</summary>
    internal sealed class SimulatedLine
    {
        public SimulatedLine(AdapterInfo adapter) => Adapter = adapter;

        public AdapterInfo Adapter { get; }
        public List<SimulatedDevice> Devices { get; } = new List<SimulatedDevice>();

        /// <summary>Why the port cannot be opened, or null.</summary>
        public PortFailure Failure { get; set; }

        /// <summary>The adapter cannot be used with this speed.</summary>
        public int? RefusedBaudRate { get; set; }

        /// <summary>The adapter is unplugged at this request on its line, counted from 1.</summary>
        public int? RemovedAt { get; set; }

        /// <summary>Another program uses the port.</summary>
        public void SetInUse(bool isInUse = true) => Failure = isInUse ? PortFailure.FromOpening(5) : null;

        public int RequestCount { get; set; }
        public int OpenedCount { get; set; }
        public bool IsOpen { get; set; }
        public bool IsRemoved => RemovedAt <= RequestCount;
    }

    /// <summary>All serial ports of a computer.</summary>
    internal sealed class SimulatedLines
    {
        private readonly List<SimulatedLine> _lines = new List<SimulatedLine>();

        public VirtualClock Clock { get; } = new VirtualClock();
        public IReadOnlyList<AdapterInfo> Adapters => _lines.Select(l => l.Adapter).ToList();

        /// <summary>In the order in which they were sent.</summary>
        public List<LineRequest> Requests { get; } = new List<LineRequest>();

        public IEnumerable<LineRequest> Writes => Requests.Where(r => r.Request.IsWrite);

        /// <summary>Called for every request, with its number.</summary>
        public Action<int> OnRequest { get; set; } = number => { };

        public int OpenPorts => _lines.Count(l => l.IsOpen);

        public SimulatedLine Add(AdapterInfo adapter)
        {
            var line = new SimulatedLine(adapter);
            _lines.Add(line);
            return line;
        }

        public SimulatedLine Add(string port) => Add(new AdapterInfo(port, null, "1A86", "7523"));

        /// <summary>A drive on the line, which tells this serial number.</summary>
        public SimulatedDevice AddDrive(SimulatedLine line, SerialConnection settings, string serial = "SN-0042")
        {
            var device = DriveFixtures.Create(settings, Clock);
            DriveFixtures.SetText(device, "F0.02", serial);
            line.Devices.Add(device);
            return device;
        }

        /// <summary>For the parts that open a line by its adapter.</summary>
        public ILine OpenLine(AdapterInfo adapter, SerialConnection settings) => new SerialLine(Open(adapter.Port, settings), Clock, settings);

        public IByteChannel Open(string port, SerialConnection settings)
        {
            var line = _lines.FirstOrDefault(l => l.Adapter.Port == port) ?? throw new PortException(PortFailure.FromOpening(2));
            if (line.Failure != null)
                throw new PortException(line.Failure);
            if (line.IsOpen)
                throw new PortException(PortFailure.FromOpening(5));
            var channel = new Channel(this, line, settings);
            line.IsOpen = true;
            line.OpenedCount++;
            return channel;
        }

        private sealed class Channel : IByteChannel
        {
            private readonly SimulatedLines _owner;
            private readonly SimulatedLine _line;
            private readonly SimulatedDevice _silence;
            private SerialConnection _settings;

            /// <summary>What the asked device sends; only one is asked at a time.</summary>
            private IByteChannel _answer;

            private bool _isClosed;

            public Channel(SimulatedLines owner, SimulatedLine line, SerialConnection settings)
            {
                _owner = owner;
                _line = line;
                _silence = new SimulatedDevice(settings, owner.Clock) { IsAbsent = true };
                Configure(settings);
            }

            public void Configure(SerialConnection settings)
            {
                Check();
                if (settings.BaudRate == _line.RefusedBaudRate)
                    throw new PortException(PortFailure.FromOpening(87));
                _settings = settings;
                SetAnswer(_silence);
            }

            public void Write(byte[] data)
            {
                Check();
                _owner.Requests.Add(new LineRequest(_line.Adapter.Port, _settings, data));
                _line.RequestCount++;
                _owner.OnRequest(_owner.Requests.Count);
                if (_line.IsRemoved)
                    return;
                SetAnswer(_line.Devices.FirstOrDefault(d => d.Has(_owner.Requests.Last().Settings)) ?? _silence);
                _answer.Write(data);
            }

            public int Read(byte[] buffer)
            {
                Check();
                return _answer.Read(buffer);
            }

            public void DiscardInput()
            {
                Check();
                _answer.DiscardInput();
            }

            public void Dispose()
            {
                if (_isClosed)
                    return;
                _isClosed = true;
                _answer?.Dispose();
                _line.IsOpen = false;
            }

            private void SetAnswer(SimulatedDevice device)
            {
                _answer?.Dispose();
                _answer = device.Open(_line.Adapter.Port, _settings);
            }

            private void Check()
            {
                if (_isClosed)
                    throw new ObjectDisposedException(nameof(Channel));
                if (_line.IsRemoved)
                    throw new PortException(PortFailure.FromUse(22));
            }
        }
    }
}
