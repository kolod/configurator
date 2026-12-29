using System.Linq;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Interfaces
{
    public class ModbusInterfaceTests
    {
        [Fact]
        public void ReadsRtuSettings()
        {
            var settings = (ModbusRtuSettings)DescriptionFixtures.Device("converter.yaml").Interfaces[0].Settings;
            Assert.Equal(new[] { 4800, 9600, 19200, 38400 }, settings.BaudRates);
            Assert.Equal("8E1", settings.Frames[1].ToString());
            Assert.Equal(new ModbusRtuConnection(9600, new SerialFrame('N', 1), 1), settings.Factory);
            Assert.Equal(300, settings.TimeoutMs);
            Assert.Equal(5, settings.PauseMs);
            Assert.Equal(16, settings.MaxRegisters);
        }

        [Fact]
        public void UsesDefaults()
        {
            var rtu = (ModbusRtuSettings)DescriptionFixtures.Device("relay.yaml").Interfaces[0].Settings;
            Assert.Equal((1, 247, 500, 0, 125), (rtu.AddressMin, rtu.AddressMax, rtu.TimeoutMs, rtu.PauseMs, rtu.MaxRegisters));
            var tcp = (ModbusTcpSettings)DescriptionFixtures.Device("converter.yaml").Interfaces[1].Settings;
            Assert.Equal((502, 1, 1000, 125), (tcp.Port, tcp.UnitId, tcp.TimeoutMs, tcp.MaxRegisters));
        }

        [Fact]
        public void ReadsAddresses()
        {
            var device = DescriptionFixtures.Device("relay.yaml");
            ModbusAddress Address(string id) => (ModbusAddress)device.Find(id).GetAddress(device.Interfaces[0]);
            Assert.Equal(new ModbusAddress(ModbusArea.Coil, 5, null, false), Address("1-20"));
            Assert.Equal(new ModbusAddress(ModbusArea.Holding, 31, 3, false), Address("ALM"));
            Assert.True(Address("T-low").IsHighByte);
        }

        [Fact]
        public void InterfaceIdOverridesTheFamily()
        {
            var device = DescriptionFixtures.Device("converter.yaml");
            var item = device.Find("P00.03");
            Assert.Equal(3, ((ModbusAddress)item.GetAddress(device.Interfaces[0])).Register);
            Assert.Equal(0x1003, ((ModbusAddress)item.GetAddress(device.Interfaces[1])).Register);
        }
    }
}
