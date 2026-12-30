using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>The fictional converter drive.yaml with a simulated device that fits it.</summary>
    internal static class DriveFixtures
    {
        public static readonly DeviceDescription Drive = DescriptionFixtures.Device("drive.yaml");
        public static readonly AdapterInfo Adapter = new AdapterInfo("COM7", null, "1A86", "7523");
        public static readonly ModbusRtuConnection Settings = new ModbusRtuConnection(38400, new SerialFrame('N', 1), 1);

        public static IReadOnlyList<Item> Kept => Drive.Items.Where(i => !i.Flags.HasFlag(ItemFlags.Volatile)).ToList();

        public static ConnectionAttempt Attempt(DeviceDescription device = null, ModbusRtuConnection settings = null) =>
            ConnectionAttempt.Manual((device ?? Drive).Interfaces[0], settings ?? Settings, Adapter);

        /// <summary>Every readable register has a value that depends on its number and lies within the limits.</summary>
        public static SimulatedDevice Create(ModbusRtuConnection settings = null, VirtualClock clock = null)
        {
            var device = new SimulatedDevice(settings ?? Settings, clock);
            foreach (var item in Drive.Items.Where(i => i.Access != Access.Write))
            {
                var address = Address(item);
                if (address.Area == ModbusArea.Holding)
                    for (var i = 0; i < Count(item); i++)
                        device.Registers[address.Register + i] = (ushort)((address.Register + i) * 7 % 1000);
            }

            Set(device, "U0.00", 0);
            Set(device, "F0.00", 22);
            Set(device, "F0.01", 331);
            Set(device, "F0.05", 1);
            Set(device, "F0.06", 1);
            Set(device, "F0.07", 5000);
            Set(device, "F0.08", 5000);
            Set(device, "F0.09", 0);
            Set(device, "F0.12", unchecked((ushort)-250));
            Set(device, "F0.20", 0);
            Set(device, "F0.21", 0xABCD);
            Set(device, "F0.22", 1);
            Set(device, "F0.23", 5);
            SetText(device, "F0.02", "SN-0042");
            SetText(device, "F0.24", "Halle 3, Lüfter");
            return device;
        }

        /// <summary>
        /// The description without the two items that function 03 cannot reach, but with more measured parameters: U9.00 at
        /// register 0x5000 and so on. The device gets a value for each, from 1.
        /// </summary>
        /// <param name="distance">1 for neighbours, which are asked for together.</param>
        public static string AddMeasured(SimulatedDevice device, int count, int distance = 1, string flags = "volatile")
        {
            var lines = DescriptionFixtures.DeviceText("drive.yaml").Replace("\r\n", "\n").Split('\n')
                .Where(l => !l.Contains("\"U0.02\"") && !l.Contains("\"F0.24\"")).ToList();
            for (var i = count - 1; i >= 0; i--)
            {
                lines.Insert(lines.IndexOf("parameters:") + 1, $"  - {{ id: \"U9.{i:D2}\", group: U0, name: Measured {i}, " +
                    $"address: {{ modbus: {{ area: holding, register: {MeasuredRegister + i * distance} }} }}, type: uint16, access: read, flags: [{flags}] }}");
                device.Registers[MeasuredRegister + i * distance] = (ushort)(i + 1);
            }

            return string.Join("\n", lines);
        }

        public const int MeasuredRegister = 0x5000;

        public static ModbusAddress Address(Item item) => (ModbusAddress)item.GetAddress(Drive.Interfaces[0]);

        public static int Count(Item item) => item.Representation.Type == DataType.Text ? (item.Representation.Length + 1) / 2 :
            item.Representation.Type.BitCount() > 16 ? 2 : 1;

        public static void Set(SimulatedDevice device, string key, ushort value) =>
            device.Registers[Address(Drive.Find(key)).Register] = value;

        public static void SetText(SimulatedDevice device, string key, string text)
        {
            var item = Drive.Find(key);
            var bytes = Encoding.UTF8.GetBytes(text);
            Array.Resize(ref bytes, 2 * Count(item));
            for (var i = 0; i < Count(item); i++)
                device.Registers[Address(item).Register + i] = (ushort)((bytes[2 * i] << 8) | bytes[2 * i + 1]);
        }

        /// <summary>The expected value, calculated from the registers without the code under test.</summary>
        public static RawValue Expected(SimulatedDevice device, Item item)
        {
            var address = Address(item);
            var words = Enumerable.Range(address.Register, Count(item)).Select(r => device.Registers[r]).ToList();
            var type = item.Representation.Type;
            switch (type)
            {
                case DataType.Bool:
                    return RawValue.FromBoolean((words[0] & (1 << address.Bit.Value)) != 0);
                case DataType.UInt8:
                    return RawValue.FromInteger(address.IsHighByte ? words[0] / 256 : words[0] % 256);
                case DataType.Int16:
                    return RawValue.FromInteger(words[0] < 32768 ? words[0] : words[0] - 65536);
                case DataType.UInt32:
                    return RawValue.FromInteger(words[0] * 65536L + words[1]);
                case DataType.Float32:
                    return RawValue.FromFloatBits((uint)(words[0] * 65536L + words[1]));
                case DataType.Text:
                    return RawValue.FromText(Encoding.UTF8.GetString(words.SelectMany(w => new[] { (byte)(w >> 8), (byte)w }).ToArray()).TrimEnd('\0'));
                default:
                    return RawValue.FromInteger(words[0]);
            }
        }

        public static OpenResult TryOpen(SimulatedDevice device, SessionOptions options = null,
            CancellationToken token = default(CancellationToken), DeviceDescription description = null, ConnectionAttempt attempt = null) =>
            DeviceSession.Open(description ?? Drive, attempt ?? Attempt(description), options, token, device.OpenLine, device.Clock);

        public static DeviceSession Open(SimulatedDevice device, SessionOptions options = null, DeviceDescription description = null)
        {
            var result = TryOpen(device, options, description: description);
            Assert.True(result.Failure == null, result.Failure?.Kind.ToString());
            return result.Session;
        }
    }
}
