using System.Collections.Generic;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Values;

namespace Configurator.Core.Communication.Modbus
{
    /// <summary>Items as registers and coils: neighbours are read together, and one holding register is written at a time.</summary>
    internal sealed class ModbusDriver : IProtocolDriver
    {
        private readonly DeviceDescription _description;
        private readonly InterfaceDefinition _interface;
        private readonly ModbusMaster _master;
        private readonly int _maxRegisters;
        private ICollection<(ModbusArea, int)> _secret;

        public ModbusDriver(DeviceDescription description, InterfaceDefinition definition, ModbusMaster master)
        {
            _description = description;
            _interface = definition;
            _master = master;
            _maxRegisters = ((ModbusRtuSettings)definition.Settings).MaxRegisters;
        }

        public EchoMode Echo => _master.Echo;
        public bool IsProvedByReading => false;

        public IReadOnlyList<IReadRequest> CreateRequests(IEnumerable<Item> items, out IReadOnlyList<Item> unsupported) =>
            ReadBlocks.Create(items, _interface, _maxRegisters, _secret ?? (_secret = ReadBlocks.FindSecret(_description, _interface)), out unsupported);

        public ExchangeResult Read(IReadRequest request, CancellationToken token)
        {
            var registers = (IRegisterRange)request;
            return _master.Read(registers.Function, registers.Register, registers.Count, request.IsSecret, token);
        }

        public RawValue Decode(Item item, IReadRequest request, ExchangeResult result, out UnreadReason reason)
        {
            reason = default(UnreadReason);
            var address = (ModbusAddress)item.GetAddress(_interface);
            return RegisterCodec.Decode(result.Registers, address.Register - ((IRegisterRange)request).Register, address, item.Representation);
        }

        public bool CanWrite(DeviceAddress address, DataType type) => RegisterCodec.CanWrite(address as ModbusAddress, type);

        public ExchangeResult Write(DeviceAddress address, DataType type, ByteOrder byteOrder, RawValue value, bool isSecret, CancellationToken token) =>
            _master.Write(((ModbusAddress)address).Register, RegisterCodec.Encode(value, type, byteOrder), isSecret, token);

        public void Dispose() => _master.Dispose();
    }
}
