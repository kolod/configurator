using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Routing;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Interfaces
{
    /// <summary>Eight data bits with parity N, E or O and one or two stop bits.</summary>
    public struct SerialFrame : IEquatable<SerialFrame>
    {
        private static readonly Regex Pattern = new Regex("^8([NEO])([12])$", RegexOptions.CultureInvariant);

        public SerialFrame(char parity, int stopBits)
        {
            Parity = parity;
            StopBits = stopBits;
        }

        public char Parity { get; }
        public int StopBits { get; }

        public static SerialFrame? TryParse(string text)
        {
            var match = Pattern.Match(text);
            return match.Success ? new SerialFrame(match.Groups[1].Value[0], match.Groups[2].Value[0] - '0') : (SerialFrame?)null;
        }

        public bool Equals(SerialFrame other) => Parity == other.Parity && StopBits == other.StopBits;
        public override bool Equals(object obj) => obj is SerialFrame other && Equals(other);
        public override int GetHashCode() => Parity * 4 + StopBits;
        public override string ToString() => $"8{Parity}{StopBits}";
    }

    /// <summary>Settings of a connection through a serial line, whatever protocol is spoken there.</summary>
    public abstract class SerialConnection : ConnectionSettings, IEquatable<SerialConnection>
    {
        protected SerialConnection(int baudRate, SerialFrame frame, int address)
        {
            BaudRate = baudRate;
            Frame = frame;
            Address = address;
        }

        public int BaudRate { get; }
        public SerialFrame Frame { get; }
        public int Address { get; }

        /// <summary>The same protocol with other settings; null keeps the present one.</summary>
        public abstract SerialConnection With(int? baudRate = null, SerialFrame? frame = null, int? address = null);

        /// <summary>Another protocol is another connection.</summary>
        public bool Equals(SerialConnection other) =>
            other != null && GetType() == other.GetType() && BaudRate == other.BaudRate && Frame.Equals(other.Frame) && Address == other.Address;

        public override bool Equals(object obj) => Equals(obj as SerialConnection);
        public override int GetHashCode() => (((BaudRate * 397) ^ Frame.GetHashCode()) * 397) ^ Address;
        public override string ToString() => $"{BaudRate} {Frame} {Address}";
    }

    /// <summary>What a description tells about a serial interface, whatever protocol is spoken there.</summary>
    public abstract class SerialSettings : InterfaceSettings
    {
        public IReadOnlyList<int> BaudRates { get; internal set; }
        public IReadOnlyList<SerialFrame> Frames { get; internal set; }
        public int AddressMin { get; internal set; }
        public int AddressMax { get; internal set; }

        /// <summary>How many addresses one device occupies, beginning with the one at which it is connected.</summary>
        public int AddressStep { get; internal set; } = 1;

        /// <summary>The first address of the protocol at which a device can begin.</summary>
        public int LowestAddress { get; internal set; }

        /// <summary>The last address of the protocol at which a device can begin.</summary>
        public int HighestAddress { get; internal set; }

        public SerialConnection Factory { get; internal set; }
        public int TimeoutMs { get; internal set; }
        public int PauseMs { get; internal set; }

        /// <summary>
        /// A device can begin here. It may lie outside the search range, but not between the addresses of one device: its channels would be
        /// taken for one another.
        /// </summary>
        public bool IsPossible(int address) => address >= LowestAddress && address <= HighestAddress && (address - LowestAddress) % AddressStep == 0;
    }

    /// <summary>What the types of serial interfaces have in common.</summary>
    internal abstract class SerialInterface : IInterfaceType
    {
        private const int MinBaudRate = 50;
        private const int MaxBaudRate = 4000000;

        public abstract string Name { get; }
        public abstract string AddressFamily { get; }
        public abstract bool CanUseRoute(RouteKind kind);
        public bool UsesAdapter => true;

        /// <summary>The smallest address of the protocol.</summary>
        protected abstract int MinAddress { get; }

        protected abstract int MaxAddress { get; }

        /// <summary>Settings with what only this type has.</summary>
        protected abstract SerialSettings ReadOwnSettings(NodeFields fields);

        protected abstract SerialConnection Create(int baudRate, SerialFrame frame, int address);

        public abstract DeviceAddress ReadAddress(TextNode node, NodeFields owner);
        public abstract DeviceAddress MoveAddress(DeviceAddress address, int offset);
        public abstract void CheckAddress(DeviceAddress address, DataType type, int length, Access access, Action<ProblemCode, object[]> report);
        public abstract void CheckInDevice(InterfaceSettings settings, DeviceAddress address, Action<ProblemCode, object[]> report);
        public abstract bool IsReserved(InterfaceSettings settings, DeviceAddress address);

        public InterfaceSettings ReadSettings(NodeFields fields)
        {
            var bauds = fields.List("baudRates", true)
                .Select(n => (int?)fields.ReadInteger(n, "baudRates", MinBaudRate, MaxBaudRate))
                .Where(b => b != null).Select(b => b.Value).Distinct().ToList();
            var frames = fields.List("frames", true).Select(n => ReadFrame(n, "frames", fields))
                .Where(f => f != null).Select(f => f.Value).Distinct().ToList();
            var settings = ReadOwnSettings(fields);
            settings.BaudRates = bauds;
            settings.Frames = frames;
            settings.AddressMin = MinAddress;
            settings.AddressMax = MaxAddress;
            settings.TimeoutMs = fields.Integer("timeoutMs", 1, 60000) ?? 500;
            settings.PauseMs = fields.Integer("pauseMs", 0, 60000) ?? 0;

            var addresses = fields.Mapping("addresses");
            if (addresses != null)
            {
                settings.AddressStep = addresses.Integer("step", 1, MaxAddress - MinAddress + 1) ?? 1;
                // The last device needs all its addresses.
                var last = MaxAddress - settings.AddressStep + 1;
                settings.AddressMin = addresses.Integer("min", MinAddress, last, true) ?? MinAddress;
                settings.AddressMax = addresses.Integer("max", settings.AddressMin, last, true) ?? last;
                addresses.ReportUnknown();
            }

            settings.LowestAddress = MinAddress + (settings.AddressMin - MinAddress) % settings.AddressStep;
            settings.HighestAddress = MaxAddress - settings.AddressStep + 1;
            settings.HighestAddress -= (settings.HighestAddress - settings.LowestAddress) % settings.AddressStep;

            var factory = fields.Mapping("factory", true);
            if (factory != null)
                settings.Factory = ReadFactory(factory, settings);
            return settings;
        }

        private SerialConnection ReadFactory(NodeFields fields, SerialSettings settings)
        {
            var baud = fields.Integer("baudRate", MinBaudRate, MaxBaudRate, true);
            if (baud != null && settings.BaudRates.Count > 0 && !settings.BaudRates.Contains(baud.Value))
                fields.OutOfRange(fields.ValueNode("baudRate"), "baudRate", baud.ToString(), string.Join(", ", settings.BaudRates));

            var frameNode = fields.ValueNode("frame", true);
            var frame = frameNode == null ? null : ReadFrame(frameNode, "frame", fields);
            if (frame != null && settings.Frames.Count > 0 && !settings.Frames.Contains(frame.Value))
                fields.OutOfRange(frameNode, "frame", frame.ToString(), string.Join(", ", settings.Frames));

            var address = fields.Integer("address", settings.AddressMin, settings.AddressMax, true);
            if (address != null && !settings.IsPossible(address.Value))
                fields.OutOfRange(fields.ValueNode("address"), "address", address.ToString(),
                    $"{settings.AddressMin}, {settings.AddressMin + settings.AddressStep} … {settings.AddressMax}");
            fields.ReportUnknown();
            return baud == null || frame == null || address == null ? null : Create(baud.Value, frame.Value, address.Value);
        }

        private static SerialFrame? ReadFrame(TextNode node, string name, NodeFields fields)
        {
            var text = fields.ScalarText(node, name);
            if (text == null)
                return null;
            var frame = SerialFrame.TryParse(text);
            if (frame == null)
                fields.OutOfRange(node, name, text, "8N1, 8E1, 8O1, 8N2, 8E2, 8O2");
            return frame;
        }

        public ConnectionSettings ReadConnection(NodeFields fields)
        {
            var baud = fields.Integer("baudRate", MinBaudRate, MaxBaudRate, true);
            var frameNode = fields.ValueNode("frame", true);
            var frame = frameNode == null ? null : ReadFrame(frameNode, "frame", fields);
            var address = fields.Integer("address", MinAddress, MaxAddress, true);
            return baud == null || frame == null || address == null ? null : Create(baud.Value, frame.Value, address.Value);
        }

        public void WriteConnection(ConnectionSettings settings, JsonWriter json)
        {
            var s = (SerialConnection)settings;
            json.Write("baudRate", s.BaudRate);
            json.Write("frame", s.Frame.ToString());
            json.Write("address", s.Address);
        }

        public bool Accepts(InterfaceSettings definition, ConnectionSettings settings) =>
            settings is SerialConnection s && s.Equals(Create(s.BaudRate, s.Frame, s.Address)) && s.BaudRate >= MinBaudRate && s.BaudRate <= MaxBaudRate &&
            s.Address >= MinAddress && s.Address <= MaxAddress && SerialFrame.TryParse(s.Frame.ToString()) != null &&
            ((SerialSettings)definition).IsPossible(s.Address);
    }
}
