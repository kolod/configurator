using System;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Routing;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Interfaces
{
    public sealed class ModbusRtuConnection : SerialConnection
    {
        public ModbusRtuConnection(int baudRate, SerialFrame frame, int address) : base(baudRate, frame, address)
        {
        }

        public override SerialConnection With(int? baudRate = null, SerialFrame? frame = null, int? address = null) =>
            new ModbusRtuConnection(baudRate ?? BaudRate, frame ?? Frame, address ?? Address);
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

    public sealed class ModbusRtuSettings : SerialSettings
    {
        public int MaxRegisters { get; internal set; }

        /// <summary>Null when the device refuses only with standard exceptions.</summary>
        public ModbusErrorAnswer ErrorAnswer { get; internal set; }
    }

    internal sealed class ModbusRtuInterface : SerialInterface
    {
        public override string Name => "modbus-rtu";
        public override string AddressFamily => ModbusAddress.Family;
        public override bool CanUseRoute(RouteKind kind) => true;
        protected override int MinAddress => 1;
        protected override int MaxAddress => 247;

        protected override SerialSettings ReadOwnSettings(NodeFields fields)
        {
            var settings = new ModbusRtuSettings { MaxRegisters = fields.Integer("maxRegisters", 1, 125) ?? 125 };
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

        protected override SerialConnection Create(int baudRate, SerialFrame frame, int address) => new ModbusRtuConnection(baudRate, frame, address);

        public override DeviceAddress ReadAddress(TextNode node, NodeFields owner) => ModbusAddress.Read(node, owner);

        public override DeviceAddress MoveAddress(DeviceAddress address, int offset) => ((ModbusAddress)address).Move(offset);

        public override void CheckAddress(DeviceAddress address, DataType type, int length, Access access,
            Action<ProblemCode, object[]> report) => ((ModbusAddress)address).Check(type, length, access, report);

        public override void CheckInDevice(InterfaceSettings settings, DeviceAddress address, Action<ProblemCode, object[]> report)
        {
        }

        public override bool IsReserved(InterfaceSettings settings, DeviceAddress address) =>
            ((ModbusRtuSettings)settings).ErrorAnswer is ModbusErrorAnswer answer && address is ModbusAddress modbus &&
            modbus.Area == ModbusArea.Holding && modbus.Register == answer.Register;
    }
}
