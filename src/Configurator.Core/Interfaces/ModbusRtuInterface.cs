using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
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

    public sealed class ModbusRtuConnection : ConnectionSettings, IEquatable<ModbusRtuConnection>
    {
        public ModbusRtuConnection(int baudRate, SerialFrame frame, int address)
        {
            BaudRate = baudRate;
            Frame = frame;
            Address = address;
        }

        public int BaudRate { get; }
        public SerialFrame Frame { get; }
        public int Address { get; }

        public bool Equals(ModbusRtuConnection other) =>
            other != null && BaudRate == other.BaudRate && Frame.Equals(other.Frame) && Address == other.Address;

        public override bool Equals(object obj) => Equals(obj as ModbusRtuConnection);
        public override int GetHashCode() => (((BaudRate * 397) ^ Frame.GetHashCode()) * 397) ^ Address;
        public override string ToString() => $"{BaudRate} {Frame} {Address}";
    }

    /// <summary>How a device reports a refusal that is not a Modbus exception: an answer with function 06.</summary>
    public sealed class ModbusErrorAnswer
    {
        internal ModbusErrorAnswer(int register, OptionList codes)
        {
            Register = register;
            _codes = codes;
        }

        private readonly OptionList _codes;

        /// <summary>The register in the answer, which tells it from the answer to a write.</summary>
        public int Register { get; }

        /// <summary>The meaning of a code, or null when the description does not explain it.</summary>
        public LocalizedText FindName(int code) => _codes.Find(RawValue.FromInteger(code))?.Name;
    }

    public sealed class ModbusRtuSettings : InterfaceSettings
    {
        public IReadOnlyList<int> BaudRates { get; internal set; }
        public IReadOnlyList<SerialFrame> Frames { get; internal set; }
        public int AddressMin { get; internal set; }
        public int AddressMax { get; internal set; }
        public ModbusRtuConnection Factory { get; internal set; }
        public int TimeoutMs { get; internal set; }
        public int PauseMs { get; internal set; }
        public int MaxRegisters { get; internal set; }

        /// <summary>Null when the device refuses only with standard exceptions.</summary>
        public ModbusErrorAnswer ErrorAnswer { get; internal set; }
    }

    internal sealed class ModbusRtuInterface : IInterfaceType
    {
        public string Name => "modbus-rtu";
        public string AddressFamily => ModbusAddress.Family;
        public bool UsesAdapter => true;

        public InterfaceSettings ReadSettings(NodeFields fields)
        {
            var bauds = fields.List("baudRates", true)
                .Select(n => (int?)fields.ReadInteger(n, "baudRates", 50, 4000000))
                .Where(b => b != null).Select(b => b.Value).Distinct().ToList();
            var frames = fields.List("frames", true).Select(n => ReadFrame(n, "frames", fields))
                .Where(f => f != null).Select(f => f.Value).Distinct().ToList();
            var settings = new ModbusRtuSettings
            {
                BaudRates = bauds,
                Frames = frames,
                AddressMin = 1,
                AddressMax = 247,
                TimeoutMs = fields.Integer("timeoutMs", 1, 60000) ?? 500,
                PauseMs = fields.Integer("pauseMs", 0, 60000) ?? 0,
                MaxRegisters = fields.Integer("maxRegisters", 1, 125) ?? 125
            };

            var addresses = fields.Mapping("addresses");
            if (addresses != null)
            {
                settings.AddressMin = addresses.Integer("min", 1, 247, true) ?? 1;
                settings.AddressMax = addresses.Integer("max", settings.AddressMin, 247, true) ?? 247;
                addresses.ReportUnknown();
            }

            var factory = fields.Mapping("factory", true);
            if (factory != null)
                settings.Factory = ReadFactory(factory, settings);

            var errorAnswer = fields.Mapping("errorAnswer");
            if (errorAnswer != null)
                settings.ErrorAnswer = ReadErrorAnswer(errorAnswer);
            return settings;
        }

        private static ModbusErrorAnswer ReadErrorAnswer(NodeFields fields)
        {
            var register = fields.Integer("register", 0, 65535, true);
            var codes = fields.Has("codes")
                ? new OptionList(null, DescriptionReader.ReadNamedValues(fields, "codes", false, 0, 65535))
                : OptionList.Empty;
            fields.ReportUnknown();
            return register == null ? null : new ModbusErrorAnswer(register.Value, codes);
        }

        private static ModbusRtuConnection ReadFactory(NodeFields fields, ModbusRtuSettings settings)
        {
            var baud = fields.Integer("baudRate", 50, 4000000, true);
            if (baud != null && settings.BaudRates.Count > 0 && !settings.BaudRates.Contains(baud.Value))
                fields.OutOfRange(fields.ValueNode("baudRate"), "baudRate", baud.ToString(), string.Join(", ", settings.BaudRates));

            var frameNode = fields.ValueNode("frame", true);
            var frame = frameNode == null ? null : ReadFrame(frameNode, "frame", fields);
            if (frame != null && settings.Frames.Count > 0 && !settings.Frames.Contains(frame.Value))
                fields.OutOfRange(frameNode, "frame", frame.ToString(), string.Join(", ", settings.Frames));

            var address = fields.Integer("address", settings.AddressMin, settings.AddressMax, true);
            fields.ReportUnknown();
            return baud == null || frame == null || address == null
                ? null
                : new ModbusRtuConnection(baud.Value, frame.Value, address.Value);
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

        public DeviceAddress ReadAddress(TextNode node, NodeFields owner) => ModbusAddress.Read(node, owner);

        public DeviceAddress MoveAddress(DeviceAddress address, int offset) => ((ModbusAddress)address).Move(offset);

        public void CheckAddress(DeviceAddress address, DataType type, int length, Access access,
            Action<ProblemCode, object[]> report) => ((ModbusAddress)address).Check(type, length, access, report);

        public ConnectionSettings ReadConnection(NodeFields fields)
        {
            var baud = fields.Integer("baudRate", 50, 4000000, true);
            var frameNode = fields.ValueNode("frame", true);
            var frame = frameNode == null ? null : ReadFrame(frameNode, "frame", fields);
            var address = fields.Integer("address", 1, 247, true);
            return baud == null || frame == null || address == null
                ? null
                : new ModbusRtuConnection(baud.Value, frame.Value, address.Value);
        }

        public void WriteConnection(ConnectionSettings settings, JsonWriter json)
        {
            var s = (ModbusRtuConnection)settings;
            json.Write("baudRate", s.BaudRate);
            json.Write("frame", s.Frame.ToString());
            json.Write("address", s.Address);
        }

        public bool Accepts(ConnectionSettings settings) =>
            settings is ModbusRtuConnection s && s.BaudRate >= 50 && s.BaudRate <= 4000000 && s.Address >= 1 && s.Address <= 247 &&
            SerialFrame.TryParse(s.Frame.ToString()) != null;

        public bool IsReserved(InterfaceSettings settings, DeviceAddress address) =>
            ((ModbusRtuSettings)settings).ErrorAnswer is ModbusErrorAnswer answer && address is ModbusAddress modbus &&
            modbus.Area == ModbusArea.Holding && modbus.Register == answer.Register;

        public IEnumerable<ConnectionSettings> GetSearchAttempts(InterfaceSettings settings)
        {
            var s = (ModbusRtuSettings)settings;
            yield return s.Factory;
            foreach (var address in Enumerable.Range(s.AddressMin, s.AddressMax - s.AddressMin + 1))
            {
                if (address != s.Factory.Address)
                    yield return new ModbusRtuConnection(s.Factory.BaudRate, s.Factory.Frame, address);
            }

            foreach (var baud in s.BaudRates)
            foreach (var frame in s.Frames)
            {
                if (baud == s.Factory.BaudRate && frame.Equals(s.Factory.Frame))
                    continue;
                for (var address = s.AddressMin; address <= s.AddressMax; address++)
                    yield return new ModbusRtuConnection(baud, frame, address);
            }
        }
    }
}
