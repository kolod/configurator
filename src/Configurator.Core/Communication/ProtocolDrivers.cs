using System;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Communication.Oven;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Communication
{
    /// <summary>The protocols that this program can speak.</summary>
    internal static class ProtocolDrivers
    {
        public static bool Supports(InterfaceDefinition definition) => definition.Settings is SerialSettings;

        /// <param name="attempt">With an interface for which <see cref="Supports"/> is true.</param>
        /// <param name="line">Belongs to the driver from now on.</param>
        public static IProtocolDriver Create(DeviceDescription description, ConnectionAttempt attempt, ILine line, IClock clock, FrameRecord frames,
            SessionOptions options)
        {
            var connection = (SerialConnection)attempt.Settings;
            switch (attempt.Interface.Settings)
            {
                case ModbusRtuSettings modbus:
                    return new ModbusDriver(description, attempt.Interface, new ModbusMaster(line, clock, frames, connection, modbus, options));
                case OvenSettings oven:
                    return new OvenDriver(attempt.Interface, new OvenMaster(line, clock, frames, connection, oven, options));
                default:
                    throw new ArgumentException("The protocol is not supported.", nameof(attempt));
            }
        }

        /// <summary>The item can be read on this interface.</summary>
        public static bool CanRead(Item item, InterfaceDefinition definition) =>
            item.Access != Access.Write && (definition.Settings is ModbusRtuSettings modbus
                ? ReadBlocks.CanRead(item, definition, modbus.MaxRegisters)
                : item.GetAddress(definition) is OvenAddress);
    }
}
