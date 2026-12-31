using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Values;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>What happens to one answer.</summary>
    internal sealed class Fault
    {
        public static readonly Fault Silent = new Fault { IsSilent = true };

        public bool IsSilent { get; set; }
        public int DelayMs { get; set; }

        /// <summary>Bytes on the line before the answer.</summary>
        public byte[] Before { get; set; } = new byte[0];

        /// <summary>Changes the bytes of the answer.</summary>
        public Func<byte[], byte[]> Change { get; set; } = a => a;
    }

    /// <summary>One request as the device received it.</summary>
    internal class ReceivedRequest
    {
        public ReceivedRequest(byte[] frame, TimeSpan time)
        {
            Frame = frame;
            Time = time;
        }

        public byte[] Frame { get; }
        public TimeSpan Time { get; }
        public int Function => Frame[1];
        public int Register => (Frame[2] << 8) | Frame[3];
        public int Value => (Frame[4] << 8) | Frame[5];
        public virtual bool IsWrite => Function > 4;
        public override string ToString() => BitConverter.ToString(Frame).Replace('-', ' ');
    }

    /// <summary>
    /// A Modbus device behind a serial adapter with registers and programmable faults (FR-037). It builds its answers
    /// itself, so that a mistake in the code under test cannot hide.
    /// </summary>
    internal class SimulatedDevice
    {
        private readonly List<KeyValuePair<TimeSpan, byte>> _line = new List<KeyValuePair<TimeSpan, byte>>();

        public SimulatedDevice(SerialConnection connection, VirtualClock clock = null)
        {
            Connection = connection;
            Clock = clock ?? new VirtualClock();
        }

        public VirtualClock Clock { get; }

        /// <summary>Only the adapter is there.</summary>
        public bool IsAbsent { get; set; }

        /// <summary>The adapter cannot be used with this speed.</summary>
        public int? RefusedBaudRate { get; set; }

        /// <summary>Called for every request on the line, also for other addresses and settings, with its number.</summary>
        public Action<int> OnRequest { get; set; } = number => { };

        public SerialConnection Connection { get; set; }

        /// <summary>A register that is not here is refused with exception 2.</summary>
        public Dictionary<int, ushort> Registers { get; } = new Dictionary<int, ushort>();

        /// <summary>The input registers (function 04).</summary>
        public Dictionary<int, ushort> Inputs { get; } = new Dictionary<int, ushort>();

        /// <summary>The coils (function 01).</summary>
        public Dictionary<int, bool> Coils { get; } = new Dictionary<int, bool>();

        public List<ReceivedRequest> Requests { get; } = new List<ReceivedRequest>();
        public IEnumerable<ReceivedRequest> Writes => Requests.Where(r => r.IsWrite);

        public double AnswerMs { get; set; } = 5;
        public bool HasEcho { get; set; }
        public int MaxRegisters { get; set; } = 125;
        public bool RefusesJointReads { get; set; }
        public bool IgnoresJointReads { get; set; }
        public HashSet<int> IgnoredRegisters { get; } = new HashSet<int>();

        /// <summary>Refuse by an answer with function 06 and this register instead of an exception.</summary>
        public int? ErrorRegister { get; set; }

        public int ErrorCode { get; set; } = 6;

        /// <summary>Changes, refuses (null) or watches a write.</summary>
        public Func<int, ushort, ushort?> OnWrite { get; set; } = (register, value) => value;

        /// <summary>By the number of the request, from 1.</summary>
        public Func<int, ReceivedRequest, Fault> GetFault { get; set; } = (number, request) => null;

        /// <summary>Called before the answer to each request, with its number.</summary>
        public Action<int> BeforeAnswer { get; set; } = number => { };

        /// <summary>The adapter is unplugged when this many requests have been sent.</summary>
        public int? RemovedAfter { get; set; }

        public PortFailure OpenFailure { get; set; }
        public int OpenPorts { get; private set; }
        public int OpenedPorts { get; private set; }

        /// <summary>For the parts that open a line by its adapter.</summary>
        public ILine OpenLine(AdapterInfo adapter, SerialConnection settings) => new SerialLine(Open(adapter.Port, settings), Clock, settings);

        public IByteChannel Open(string port, SerialConnection settings)
        {
            if (OpenFailure != null)
                throw new PortException(OpenFailure);
            CheckSettings(settings);
            OpenPorts++;
            OpenedPorts++;
            return new Channel(this, settings);
        }

        private void CheckSettings(SerialConnection settings)
        {
            if (settings.BaudRate == RefusedBaudRate)
                throw new PortException(PortFailure.FromOpening(87));
        }

        private double ByteMs => (9 + (Connection.Frame.Parity == 'N' ? 0 : 1) + Connection.Frame.StopBits) * 1000.0 / Connection.BaudRate;

        private void Receive(byte[] frame, SerialConnection settings)
        {
            var end = Clock.Elapsed + Milliseconds.ToTime(frame.Length * ByteMs);
            if (HasEcho)
                Send(frame, Clock.Elapsed);
            var request = Understand(frame, Clock.Elapsed);
            Requests.Add(request);
            OnRequest(Requests.Count);
            if (RemovedAfter <= Requests.Count)
                return;
            if (IsAbsent || settings.BaudRate != Connection.BaudRate || !settings.Frame.Equals(Connection.Frame) || !IsAsked(request))
                return;
            BeforeAnswer(Requests.Count);
            var fault = GetFault(Requests.Count, request) ?? new Fault();
            var answer = Answer(request);
            if (answer == null || fault.IsSilent)
                return;
            Send(fault.Before.Concat(fault.Change(answer)).ToArray(), end + Milliseconds.ToTime(AnswerMs + fault.DelayMs));
        }

        protected virtual ReceivedRequest Understand(byte[] frame, TimeSpan time) => new ReceivedRequest(frame, time);

        /// <summary>The request has an address of this device.</summary>
        protected virtual bool IsAsked(ReceivedRequest request) => request.Frame[0] == Connection.Address;

        /// <summary>The device receives requests that are sent with these settings.</summary>
        public virtual bool Has(SerialConnection settings) => Connection.Equals(settings);

        protected virtual byte[] Answer(ReceivedRequest request)
        {
            var address = request.Frame[0];
            if (request.Function == 6)
            {
                var stored = Registers.ContainsKey(request.Register) ? OnWrite(request.Register, (ushort)request.Value) : null;
                if (stored == null)
                    return Refuse(address, 6, 2);
                Registers[request.Register] = stored.Value;
                return request.Frame.ToArray();
            }

            var registers = Enumerable.Range(request.Register, request.Value).ToList();
            if (IgnoresJointReads && registers.Count > 1 || registers.Any(IgnoredRegisters.Contains))
                return null;
            if (registers.Count > MaxRegisters || RefusesJointReads && registers.Count > 1)
                return Refuse(address, request.Function, 2);
            if (request.Function == 1 && registers.All(Coils.ContainsKey))
            {
                var bytes = new byte[(registers.Count - 1) / 8 + 1];
                for (var i = 0; i < registers.Count; i++)
                    if (Coils[registers[i]])
                        bytes[i / 8] += (byte)Math.Pow(2, i % 8);
                return Seal(new[] { address, (byte)1, (byte)bytes.Length }.Concat(bytes));
            }

            var area = request.Function == 3 ? Registers : request.Function == 4 ? Inputs : new Dictionary<int, ushort>();
            if (!registers.All(area.ContainsKey))
                return Refuse(address, request.Function, 2);
            return Seal(new[] { address, (byte)request.Function, (byte)(2 * registers.Count) }
                .Concat(registers.SelectMany(r => new[] { (byte)(area[r] >> 8), (byte)area[r] })));
        }

        private byte[] Refuse(byte address, int function, int exception) => ErrorRegister == null
            ? Seal(new[] { address, (byte)(function | 0x80), (byte)exception })
            : Seal(new[] { address, (byte)6, (byte)(ErrorRegister >> 8), (byte)ErrorRegister, (byte)(ErrorCode >> 8), (byte)ErrorCode });

        /// <summary>Appends the checksum, calculated in another way than in the code under test.</summary>
        public static byte[] Seal(IEnumerable<byte> content)
        {
            var bytes = content.ToList();
            uint crc = 0xFFFF;
            foreach (var value in bytes)
            {
                var part = (crc ^ value) & 0xFF;
                for (var i = 0; i < 8; i++)
                    part = part % 2 == 1 ? part / 2 ^ 0xA001 : part / 2;
                crc = crc / 256 ^ part;
            }

            bytes.Add((byte)(crc % 256));
            bytes.Add((byte)(crc / 256));
            return bytes.ToArray();
        }

        private void Send(byte[] bytes, TimeSpan start)
        {
            for (var i = 0; i < bytes.Length; i++)
                _line.Add(new KeyValuePair<TimeSpan, byte>(start + Milliseconds.ToTime((i + 1) * ByteMs), bytes[i]));
            // Stable, unlike List.Sort.
            var sorted = _line.OrderBy(b => b.Key).ToList();
            _line.Clear();
            _line.AddRange(sorted);
        }

        private sealed class Channel : IByteChannel
        {
            private readonly SimulatedDevice _device;
            private SerialConnection _settings;
            private bool _isClosed;

            public Channel(SimulatedDevice device, SerialConnection settings)
            {
                _device = device;
                _settings = settings;
            }

            public void Write(byte[] data)
            {
                Check();
                _device.Receive(data, _settings);
            }

            public int Read(byte[] buffer)
            {
                Check();
                var clock = _device.Clock;
                var line = _device._line;
                var limit = clock.Elapsed + Milliseconds.ToTime(50);
                clock.WaitUntil(line.Count > 0 && line[0].Key < limit ? line[0].Key : limit);
                var count = Math.Min(buffer.Length, line.TakeWhile(b => b.Key <= clock.Elapsed).Count());
                for (var i = 0; i < count; i++)
                    buffer[i] = line[i].Value;
                line.RemoveRange(0, count);
                return count;
            }

            public void Configure(SerialConnection settings)
            {
                Check();
                _device.CheckSettings(settings);
                _settings = settings;
                _device._line.Clear();
            }

            public void DiscardInput()
            {
                Check();
                _device._line.RemoveAll(b => b.Key <= _device.Clock.Elapsed);
            }

            public void Dispose()
            {
                if (!_isClosed)
                    _device.OpenPorts--;
                _isClosed = true;
            }

            private void Check()
            {
                if (_isClosed)
                    throw new ObjectDisposedException(nameof(Channel));
                if (_device.RemovedAfter <= _device.Requests.Count)
                    throw new PortException(PortFailure.FromUse(22));
            }
        }
    }
}
