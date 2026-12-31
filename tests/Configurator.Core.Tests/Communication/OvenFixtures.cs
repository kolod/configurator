using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>The TPM138 of the repository with a simulated device that fits it.</summary>
    internal static class OvenFixtures
    {
        public static readonly DeviceDescription Controller = Load();
        public static readonly SerialConnection Settings = Connection(0);

        private static DeviceDescription Load()
        {
            var result = DescriptionFixtures.ReadText(DescriptionFixtures.FileText("aqteck.tpm138-oven.yaml"));
            Assert.True(result.Problems.Count == 0, DescriptionFixtures.Describe(result));
            return result.Value;
        }

        public static SerialConnection Connection(int address, int baudRate = 9600) => new OvenConnection(baudRate, new SerialFrame('N', 1), address);

        public static OvenAddress Address(Item item) => (OvenAddress)item.GetAddress(Controller.Interfaces[0]);

        /// <summary>Every item has a value within its limits that depends on its place in the description.</summary>
        /// <param name="values">These values, as they must be read.</param>
        public static SimulatedOvenDevice Create(out Dictionary<ItemKey, RawValue> values, SerialConnection settings = null, VirtualClock clock = null)
        {
            var device = new SimulatedOvenDevice(settings ?? Settings, clock);
            values = new Dictionary<ItemKey, RawValue>();
            for (var i = 0; i < Controller.Items.Count; i++)
                values.Add(Controller.Items[i].Key, Fill(device, Controller.Items[i], i));
            return device;
        }

        public static SimulatedOvenDevice Create(SerialConnection settings = null, VirtualClock clock = null) => Create(out _, settings, clock);

        /// <summary>The frame that asks for a parameter, made without the code under test.</summary>
        public static byte[] ReadRequest(int address, string name)
        {
            var code = SimulatedOvenDevice.GetCode(name);
            return SimulatedOvenDevice.Encode(new[] { (byte)address, (byte)0x10, (byte)(code / 256), (byte)(code % 256) });
        }

        /// <summary>Gives the device a value for the item.</summary>
        private static RawValue Fill(SimulatedOvenDevice device, Item item, int number)
        {
            var r = item.Representation;
            var (name, channel) = (Address(item).Name, Address(item).Index);
            switch (r.Type)
            {
                case DataType.Text:
                    var text = item.Key.ToString() == "dev" ? "TRM138M" : "V0.05";
                    device.Set(name, channel, false, Encoding.ASCII.GetBytes(text).Reverse().ToArray());
                    return RawValue.FromText(text);
                case DataType.Float32:
                    // 20.5 and the time of the measurement.
                    device.Set(name, channel, false, 0x41, 0xA4, 0, 0, 0x12, 0x34);
                    return RawValue.FromFloat(20.5f);
                case DataType.Decimal when r.FixedDecimals == 3:
                    var slope = 900 + number % 201;
                    device.Set(name, channel, true, (byte)(0x30 + slope / 256), (byte)(slope % 256));
                    return RawValue.FromDecimal(slope / 1000m + 0.000m);
                case DataType.Decimal:
                    var (digits, decimals) = (1 + number * 37 % 99, number % 3);
                    var isNegative = r.Min.Constant < 0 && number % 2 == 0;
                    device.Set(name, channel, true, Shorten((isNegative ? 0x80 : 0) + 16 * decimals, digits));
                    return RawValue.FromDecimal((isNegative ? -digits : digits) / new[] { 1m, 10m, 100m }[decimals] + new[] { 0m, 0.0m, 0.00m }[decimals]);
                default:
                    var value = r.Options != null ? r.Options.Values[number % r.Options.Values.Count].Value.Integer
                        : r.Min == null ? number % 200 : (long)r.Min.Constant + number * 101 % (long)(r.Max.Constant - r.Min.Constant + 1);
                    device.Set(name, channel, false, value < 256 ? new[] { (byte)value } : new[] { (byte)(value / 256), (byte)(value % 256) });
                    return RawValue.FromInteger(value);
            }
        }

        private static byte[] Shorten(int first, int digits) => digits < 16 ? new[] { (byte)(first + digits) } : new[] { (byte)first, (byte)digits };

        public static OpenResult TryOpen(SimulatedDevice device, SerialConnection settings = null, DeviceDescription description = null, SessionOptions options = null)
        {
            description = description ?? Controller;
            var attempt = ConnectionAttempt.Manual(description.Interfaces[0], settings ?? device.Connection, DriveFixtures.Adapter);
            return DeviceSession.Open(description, attempt, options, default(CancellationToken), device.OpenLine, device.Clock);
        }

        public static DeviceSession Open(SimulatedDevice device, DeviceDescription description = null, SessionOptions options = null)
        {
            var result = TryOpen(device, null, description, options);
            Assert.True(result.Failure == null, result.Failure?.Kind.ToString());
            return result.Session;
        }

        public static ReadOutcome ReadAll(DeviceSession session) => DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1.0");

        public static ChangePlan Plan(DeviceSession session, params (string Key, RawValue Value)[] changes) =>
            ChangePlanner.PlanChanges(session, changes.ToDictionary(c => ArchiveFixtures.Key(c.Key), c => c.Value));

        /// <summary>The interface "oven" of a description that has these parameters, given as lines of flow fields.</summary>
        public static string Describe(string addresses = "addresses: { min: 0, max: 248, step: 8 }", params string[] parameters) =>
            "format: 1\ndevice: { id: example.oven, revision: 1, name: Example, manufacturer: Example, author: A, source: S, verified: false }\n" +
            "interfaces:\n  - id: rs485\n    type: oven\n    baudRates: [9600]\n    frames: [8N1]\n    " + addresses + "\n" +
            "    factory: { baudRate: 9600, frame: 8N1, address: 0 }\n    timeoutMs: 300\nidentification: { probe: dev }\nparameters:\n" +
            "  - { id: dev, name: Name, address: { oven: { name: dev } }, type: text, length: 8, access: read }\n" +
            string.Concat(parameters.Select(p => "  - { " + p + " }\n"));
    }
}
