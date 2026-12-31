using System;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Interfaces
{
    /// <summary>The rules of contracts/format-additions.md of feature 005.</summary>
    public class OvenInterfaceTests
    {
        private const string Step = "addresses: { min: 0, max: 248, step: 8 }";
        private const string Number = "id: x, name: X, access: read-write, ";

        private static ReadResult<DeviceDescription> Read(string addresses, params string[] parameters) =>
            DescriptionFixtures.ReadText(OvenFixtures.Describe(addresses, parameters));

        private static DeviceDescription Valid(string addresses, params string[] parameters)
        {
            var result = Read(addresses, parameters);
            Assert.True(result.Problems.Count == 0, DescriptionFixtures.Describe(result));
            return result.Value;
        }

        [Fact]
        public void ReadsSettingsAndAddresses()
        {
            var device = Valid(Step, Number + "type: decimal, digits: 4, address: { oven: { name: c.sp, index: 2 } }, sub: { count: 6, addressStep: 1 }");
            var settings = (OvenSettings)device.Interfaces[0].Settings;
            Assert.Equal((0, 248, 8, 300), (settings.AddressMin, settings.AddressMax, settings.AddressStep, settings.TimeoutMs));
            Assert.Equal(new OvenConnection(9600, new SerialFrame('N', 1), 0), settings.Factory);
            Assert.Equal(Enumerable.Range(2, 6), device.Items.Skip(1).Select(i => ((OvenAddress)i.GetAddress(device.Interfaces[0])).Index));
            Assert.Equal((4, null), (device.Items[1].Representation.Digits, device.Items[1].Representation.FixedDecimals));
        }

        [Fact]
        public void EveryAddressIsPossibleWithoutAStep()
        {
            var settings = (OvenSettings)Valid("pauseMs: 0").Interfaces[0].Settings;
            Assert.Equal((0, 255, 1), (settings.AddressMin, settings.AddressMax, settings.AddressStep));
            Assert.True(settings.IsPossible(255));
        }

        [Theory]
        [InlineData(ProblemCode.OutOfRange, "type: uint8, address: { oven: { name: TOOLONG } }")]
        [InlineData(ProblemCode.OutOfRange, "type: uint8, address: { oven: { name: \"A+B\" } }")]
        [InlineData(ProblemCode.OutOfRange, "type: uint8, address: { oven: { name: \"n.Err\" } }")]
        [InlineData(ProblemCode.OutOfRange, "type: uint8, address: { oven: { name: A, index: 8 } }")]
        [InlineData(ProblemCode.OutOfRange, "type: uint8, address: { oven: { name: A, index: -1 } }")]
        [InlineData(ProblemCode.OutOfRange, "type: uint8, address: { oven: { name: A, index: 1 } }, sub: { count: 8, addressStep: 1 }")]
        [InlineData(ProblemCode.MissingField, "type: uint8, address: { oven: { index: 1 } }")]
        [InlineData(ProblemCode.FieldConflict, "type: float32, address: { oven: { name: A } }")]
        [InlineData(ProblemCode.FieldConflict, "type: text, length: 8, address: { oven: { name: A } }")]
        [InlineData(ProblemCode.FieldConflict, "type: int16, address: { oven: { name: A } }")]
        [InlineData(ProblemCode.FieldConflict, "type: uint8, digits: 4, address: { oven: { name: A } }")]
        [InlineData(ProblemCode.OutOfRange, "type: decimal, digits: 7, address: { oven: { name: A } }")]
        [InlineData(ProblemCode.OutOfRange, "type: decimal, digits: 4, display: { decimals: 4 }, address: { oven: { name: A } }")]
        [InlineData(ProblemCode.FieldConflict, "type: decimal, display: { divisor: 10 }, address: { oven: { name: A } }")]
        [InlineData(ProblemCode.FieldConflict, "type: decimal, display: { decimals: { parameter: y } }, address: { oven: { name: A } }")]
        [InlineData(ProblemCode.FieldConflict, "type: decimal, special: [ { value: 1, name: One } ], address: { oven: { name: A } }")]
        [InlineData(ProblemCode.FieldConflict, "type: decimal, options: [ { value: 1, name: One } ], address: { oven: { name: A } }")]
        public void ReportsErrorsInParameters(ProblemCode expected, string fields)
        {
            var result = Read(Step, Number + fields, "id: y, name: Y, access: read, type: uint8, address: { oven: { name: Y } }");
            Assert.Null(result.Value);
            var problem = Assert.Single(result.Problems.Where(p => p.Severity == Severity.Error).GroupBy(p => (p.Code, p.Line))).First();
            Assert.Equal(expected, problem.Code);
            Assert.True(problem.Line > 1);
        }

        [Fact]
        public void LongTextIsRefused() => Assert.Contains(Read(Step, "id: x, name: X, access: read, type: text, length: 16, address: { oven: { name: A } }").Problems,
            p => p.Code == ProblemCode.OutOfRange);

        [Theory]
        [InlineData("addresses: { min: 0, max: 249, step: 8 }")]
        [InlineData("addresses: { min: 3, max: 248, step: 8 }")] // the factory address is not in the range
        [InlineData("addresses: { min: 0, max: 248, step: 0 }")]
        [InlineData("addresses: { min: 0, max: 256 }")]
        public void ReportsErrorsInTheRangeOfAddresses(string addresses) =>
            Assert.Contains(Read(addresses).Problems, p => p.Code == ProblemCode.OutOfRange || p.Code == ProblemCode.InvalidLimits);

        [Fact]
        public void DecimalNeedsTheProtocolThatCarriesIt()
        {
            var text = DescriptionFixtures.DeviceText("relay.yaml") + "  - { id: x, name: X, access: read, type: decimal, address: { modbus: { area: holding, register: 100 } } }\n";
            Assert.Contains(DescriptionFixtures.ReadText(text).Problems, p => p.Code == ProblemCode.FieldConflict);
        }

        [Fact]
        public void StepWorksForModbusToo()
        {
            string Text(int factory) => DescriptionFixtures.DeviceText("relay.yaml")
                .Replace("factory: { baudRate: 9600, frame: 8N1, address: 1 }", $"addresses: {{ min: 1, max: 41, step: 10 }}\n    factory: {{ baudRate: 9600, frame: 8N1, address: {factory} }}");
            var valid = DescriptionFixtures.ReadText(Text(11));
            Assert.True(valid.Problems.Count == 0, DescriptionFixtures.Describe(valid));
            var settings = (ModbusRtuSettings)valid.Value.Interfaces[0].Settings;
            Assert.Equal(new[] { 1, 11, 21, 31, 41, 51 }, Enumerable.Range(1, 55).Where(settings.IsPossible));
            Assert.Equal(ProblemCode.OutOfRange, DescriptionFixtures.ReadText(Text(12)).Problems.Single().Code);
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(8, true)]
        [InlineData(248, true)]
        [InlineData(17, false)]
        [InlineData(255, false)]
        [InlineData(-8, false)]
        [InlineData(256, false)]
        public void OtherAddressesThanBaseAddressesAreRefused(int address, bool isPossible)
        {
            var definition = OvenFixtures.Controller.Interfaces[0];
            var settings = OvenFixtures.Connection(address);
            Assert.Equal(isPossible, definition.Accepts(settings));
            if (isPossible)
                Assert.Equal(settings, ConnectionAttempt.Manual(definition, settings, DriveFixtures.Adapter).Settings);
            else
                Assert.Throws<ArgumentException>(() => ConnectionAttempt.Manual(definition, settings, DriveFixtures.Adapter));
        }

        [Fact]
        public void ProtocolsAreNotMixed()
        {
            var (oven, modbus) = (OvenFixtures.Controller.Interfaces[0], DriveFixtures.Drive.Interfaces[0]);
            Assert.False(oven.Accepts(new ModbusRtuConnection(9600, new SerialFrame('N', 1), 8)));
            Assert.False(modbus.Accepts(OvenFixtures.Connection(8)));
            Assert.NotEqual<SerialConnection>(OvenFixtures.Connection(8), new ModbusRtuConnection(9600, new SerialFrame('N', 1), 8));
        }

        /// <summary>Only the router of this project knows the protocol.</summary>
        [Fact]
        public void ARouterIsPossible()
        {
            var adapter = new AdapterInfo("COM3", null, null, null, null, new Route(RouteDirection.Calls, "hall3", 47502, RouteKind.Router));
            var definition = OvenFixtures.Controller.Interfaces[0];
            Assert.True(definition.Accepts(adapter));
            Assert.Same(adapter, ConnectionAttempt.Manual(definition, OvenFixtures.Settings, adapter).Adapter);
        }

        [Theory]
        [InlineData(RouteKind.Transparent)]
        [InlineData(RouteKind.Translating)]
        [InlineData(RouteKind.Unknown)]
        public void NoConverterIsPossible(RouteKind kind)
        {
            var adapter = new AdapterInfo("COM3", null, null, null, null, new Route(RouteDirection.Calls, "hall3", 502, kind));
            var definition = OvenFixtures.Controller.Interfaces[0];
            Assert.False(definition.Accepts(adapter));
            Assert.Throws<ArgumentException>(() => ConnectionAttempt.Manual(definition, OvenFixtures.Settings, adapter));
        }
    }
}
