using System;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Values;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Descriptions
{
    public class SubparameterTests
    {
        private static int Register(DeviceDescription device, string key, int definition = 0) =>
            ((ModbusAddress)device.Find(key).GetAddress(device.Interfaces[definition])).Register;

        private static ReadResult<DeviceDescription> Read(params string[] parameters) =>
            DescriptionFixtures.ReadText(ValueFixtures.Text(parameters));

        private static Parameter Container(DeviceDescription device, string number) =>
            device.Parameters.Single(p => p.Number == number);

        [Fact]
        public void DataSetsShareWhatIsWrittenOnce()
        {
            var device = DescriptionFixtures.Device("converter.yaml");
            var parameter = Container(device, "P03.01");
            Assert.True(parameter.IsContainer);
            Assert.Equal("Motor current", parameter.Name.Get("en"));
            Assert.Equal(new[] { "P03.01[1]", "P03.01[2]", "P03.01[3]", "P03.01[4]" }, parameter.Items.Select(i => i.Key.ToString()));
            Assert.Equal(new[] { "Двигун 1", "Двигун 2", "Двигун 3", "Двигун 4" }, parameter.Items.Select(i => i.Name.Get("uk")));
            Assert.All(parameter.Items, item =>
            {
                Assert.Same(parameter, item.Parameter);
                Assert.Same(item, device.Find(item.Key));
                Assert.Equal("A", item.Representation.Unit.Get("en"));
                Assert.Equal(20m, item.Representation.Max.Constant);
                Assert.Equal(Access.ReadWrite, item.Access);
                Assert.Equal(ItemFlags.Dangerous, item.Flags);
                Assert.NotNull(item.WriteIf);
                Assert.Equal("One value for each motor data set.", item.Description.Get("en"));
            });
            Assert.Null(device.Find("P03.01"));
        }

        [Fact]
        public void AddressStepMovesEveryInterface()
        {
            var device = DescriptionFixtures.Device("converter.yaml");
            Assert.Equal(new[] { 0x3001, 0x3101, 0x3201, 0x3301 }, "1234".Select(n => Register(device, $"P03.01[{n}]")));
            Assert.Equal(new[] { 0x7001, 0x7101, 0x7201, 0x7301 }, "1234".Select(n => Register(device, $"P03.01[{n}]", 1)));
        }

        [Fact]
        public void CountGivesNumbersAndKeepsTheName()
        {
            var parameter = Container(DescriptionFixtures.Device("converter.yaml"), "P04.00");
            Assert.Equal(Enumerable.Range(0, 8).Select(i => i.ToString()), parameter.Items.Select(i => i.Key.Sub));
            Assert.All(parameter.Items, i => Assert.Equal("Fixed speed", i.Name.Get("en")));
            var device = ValueFixtures.Device("X type: uint16, sub: { count: 2, addressStep: 3 }");
            Assert.Equal(new[] { "X[1]", "X[2]" }, Container(device, "X").Items.Select(i => i.Key.ToString()));
            Assert.Equal(3, Register(device, "X[2]") - Register(device, "X[1]"));
        }

        [Fact]
        public void PlainParameterIsItsOnlyItem()
        {
            var parameter = Container(DescriptionFixtures.Device("converter.yaml"), "P02.01");
            Assert.False(parameter.IsContainer);
            Assert.Same(parameter, Assert.Single(parameter.Items).Parameter);
        }

        [Fact]
        public void OwnPropertiesWinInABlock()
        {
            var device = DescriptionFixtures.Device("block.yaml");
            var items = Container(device, "p2200").Items;
            Assert.Equal(7, items.Count);

            var source = items[0].Representation;
            Assert.Null(source.Unit); // own options remove the inherited unit
            Assert.Equal("Terminals", source.Options.Find(RawValue.FromInteger(1)).Name.Get("en"));
            Assert.Equal(DataType.UInt16, source.Type);

            Assert.Equal(DataType.UInt32, items[1].Representation.Type);
            Assert.Equal("s", items[1].Representation.Unit.Get("en"));
            Assert.Equal(3600m, items[1].Representation.Max.Constant);
            Assert.Equal("Settings of the local control panel.", items[1].Description.Get("en"));

            Assert.Equal("Zero means that the motor coasts.", items[2].Description.Get("en"));
            Assert.Null(items[2].Representation.Max);
            Assert.Equal(0, items[2].Representation.Default.Special.Integer);

            Assert.Equal("rpm", items[3].Representation.Unit.Get("en"));
            Assert.Null(items[5].Representation.Unit);
            Assert.Equal(2, items[5].Representation.Bits.Count);
            Assert.Equal(Access.Read, items[6].Access);
            Assert.Equal(Access.ReadWrite, items[5].Access);
            Assert.All(items, i => Assert.Equal(10, i.PauseAfterMs));
        }

        [Fact]
        public void OwnUnitRemovesInheritedOptions()
        {
            var device = ValueFixtures.Device("X type: uint16, options: [ { value: 0, name: Off } ], sub: [ { id: a }, " +
                "{ id: b, unit: V, max: 5, address: { modbus: { area: holding, register: 7000 } } } ]");
            Assert.NotNull(device.Find("X[a]").Representation.Options);
            Assert.Null(device.Find("X[b]").Representation.Options);
            Assert.Equal("V", device.Find("X[b]").Representation.Unit.Get("en"));
        }

        [Fact]
        public void ObjectsAreNotMerged()
        {
            var device = ValueFixtures.Device("X type: uint32, encoding: { byteOrder: little, wordOrder: little }, display: { divisor: 10, decimals: 1 }, flags: [secret], " +
                "sub: [ { id: a }, { id: b, encoding: { byteOrder: little }, display: { decimals: 0 }, flags: [], address: { modbus: { area: holding, register: 7000 } } } ]");
            var (a, b) = (device.Find("X[a]"), device.Find("X[b]"));
            Assert.Equal((ByteOrder.Little, ByteOrder.Little), (a.Representation.ByteOrder, a.Representation.WordOrder));
            Assert.Equal((ByteOrder.Little, ByteOrder.Big), (b.Representation.ByteOrder, b.Representation.WordOrder));
            Assert.Equal(1m, b.Representation.Display.Divisor.Constant);
            Assert.Equal((ItemFlags.Secret, ItemFlags.None), (a.Flags, b.Flags));
        }

        [Fact]
        public void SpecialValuesAndDefaultFollowTheTypeOfTheSubparameter()
        {
            var device = ValueFixtures.Device("X special: [ { value: 7, name: Off } ], default: { special: 7 }, " +
                "sub: [ { id: a, type: uint16 }, { id: b, type: float32, address: { modbus: { area: holding, register: 7000 } } } ]");
            Assert.Equal(7, device.Find("X[a]").Representation.Default.Special.Integer);
            Assert.Equal(RawValue.FromFloat(7), device.Find("X[b]").Representation.Default.Special);
            Assert.Equal("Off", device.Find("X[b]").Representation.FindSpecial(RawValue.FromFloat(7)).Name.Get("en"));
        }

        [Fact]
        public void MistakeInAnUnusedInheritedFieldIsReported()
        {
            var result = Read("X type: uint16, special: [ { value: 1 } ], sub: [ { id: a, special: [ { value: 2, name: N } ] } ]");
            Assert.Equal(ProblemCode.MissingField, Assert.Single(result.Problems).Code);
        }

        [Fact]
        public void EveryWrongSubparameterIsReportedButAnInheritedMistakeOnce()
        {
            var result = Read("X type: text, sub: { count: 5, addressStep: 4 }", "Y type: uint16, min: 5, max: 1, sub: { count: 5, addressStep: 1 }",
                "Z sub: [ { id: a }, { id: b, type: uint16 }, { id: c } ]");
            Assert.Equal(new[] { "X[1] MissingField", "Z[a] MissingField", "Z[c] MissingField", "Y[1] InvalidLimits" },
                result.Problems.Where(p => p.Severity == Severity.Error).Select(p => $"{p.Subject} {p.Code}"));
        }

        [Fact]
        public void FirstSubparameterBehindTheLastRegisterIsNamed()
        {
            var yaml = DescriptionFixtures.DeviceText("relay.yaml") +
                "  - { id: X, name: N, address: { modbus: { area: holding, register: 65000 } }, type: uint32, access: read, sub: { count: 9, addressStep: 267 } }\n";
            Assert.Equal(ProblemCode.OutOfRange, Assert.Single(DescriptionFixtures.ReadText(yaml).Problems).Code);
            Assert.Equal("X[4]", DescriptionFixtures.ReadText(yaml.Replace("267", "200")).Problems.Single().Subject);
            Assert.Equal("X[3]", DescriptionFixtures.ReadText(yaml.Replace("267", "268")).Problems.Single().Subject);
            // 65534 is the last register at which 32 bits fit.
            Assert.Empty(DescriptionFixtures.ReadText(yaml.Replace("count: 9", "count: 3")).Problems);
        }

        [Fact]
        public void OverlappingSetsGiveAWarning()
        {
            var result = Read("X type: uint16, sub: { count: 3, addressStep: 20 }", "Y type: uint16");
            Assert.NotNull(result.Value);
            Assert.Equal(new[] { ProblemCode.SameAddress }, result.Problems.Select(p => p.Code));
        }

        [Fact]
        public void NumberOfItemsIsLimitedAcrossParameters()
        {
            var fits = Read("X type: uint16, sub: { count: 10000, addressStep: 1 }");
            Assert.NotNull(fits.Value);
            var result = Read("X type: uint16, sub: { count: 19000, addressStep: 1 }", "Y type: uint16, sub: { count: 19000, addressStep: 1 }", "Z type: uint16");
            Assert.Equal(ProblemCode.LimitExceeded, Assert.Single(result.Problems, p => p.Severity == Severity.Error).Code);
        }

        [Fact]
        public void SameSubparameterInLimitsScaleAndConditions()
        {
            var device = ValueFixtures.Device("H type: uint16, sub: { count: 3, addressStep: 1 }",
                "X type: uint16, max: { parameter: \"H[*]\" }, display: { decimals: { parameter: \"D[*]\" }, scaleByDecimals: true }, " +
                "visibleIf: { parameter: \"H[*]\", greater: 5 }, sub: { count: 2, addressStep: 1 }",
                "D type: uint16, sub: { count: 3, addressStep: 1 }");
            var values = ValueFixtures.Values(("H[1]", 4), ("H[2]", 9), ("D[1]", 0), ("D[2]", 1));
            var converter = new ValueConverter(device);
            var (first, second) = (device.Find("X[1]"), device.Find("X[2]"));

            var refused = converter.ToRaw(first, 5, values);
            Assert.Equal((ValueReason.AboveMaximum, 4m, "H[1]"), (refused.Reason, refused.Limit, refused.RelatedItem.Key.ToString()));
            Assert.Equal(50, converter.ToRaw(second, 5, values).Raw.Integer);
            Assert.Equal("5.0", converter.ToDisplay(second, RawValue.FromInteger(50), values).GetText("en"));

            var evaluator = new ConditionEvaluator(device);
            Assert.Equal(ConditionState.False, evaluator.Evaluate(first.VisibleIf, values, first).State);
            Assert.Equal(ConditionState.True, evaluator.Evaluate(second.VisibleIf, values, second).State);
            Assert.Equal(ConditionState.Unknown, evaluator.Evaluate(second.VisibleIf, values).State);
        }

        [Fact]
        public void MissingCounterpartIsNamed()
        {
            var problem = Assert.Single(Read("H type: uint16, sub: { count: 2, addressStep: 1 }",
                "X type: uint16, max: { parameter: \"H[*]\" }, sub: { count: 3, addressStep: 1 }").Problems);
            Assert.Equal("X[3]", problem.Subject);
            Assert.Contains("H[3]", problem.ToString());
        }

        [Fact]
        public void ReferenceToAContainerExplainsWhatIsMissing()
        {
            var problem = Assert.Single(Read("H type: uint16, sub: { count: 2, addressStep: 1 }", "X type: uint16, max: { parameter: \"H\" }").Problems);
            Assert.Equal(ProblemCode.UnknownReference, problem.Code);
            Assert.Contains("square brackets", problem.ToString());
        }

        [Fact]
        public void DefaultIsCheckedForEachOwnRepresentation()
        {
            var result = Read("X type: uint16, default: 9, sub: [ { id: a }, { id: b, max: 5, address: { modbus: { area: holding, register: 7000 } } } ]");
            Assert.Equal(("X[b]", ProblemCode.InvalidDefault), (result.Problems.Single().Subject, result.Problems.Single().Code));
        }

        [Fact]
        public void ValuesReturnToTheirSubparameters()
        {
            foreach (var name in new[] { "converter.yaml", "block.yaml" })
            {
                var device = DescriptionFixtures.Device(name);
                var saved = device.Items.Where(i => i.Representation.Type == DataType.UInt16 && !i.Flags.HasFlag(ItemFlags.Secret))
                    .Select((item, i) => (item.Key, Value: RawValue.FromInteger(i + 1))).ToDictionary(p => p.Key, p => p.Value);
                Assert.Contains(saved.Keys, k => k.Sub != null);
                var version = new ValueVersion(device, ArchiveFixtures.Time, ValueOrigin.Device, "1.0", saved);
                var json = ArchiveFixtures.Write(version, device);
                var opened = ArchiveFixtures.Read(json, device, out var problems);
                Assert.DoesNotContain(problems, p => p.Severity == Severity.Error);
                Assert.Equal(saved.OrderBy(p => p.Key.ToString(), StringComparer.Ordinal), opened.Values.OrderBy(p => p.Key.ToString(), StringComparer.Ordinal));
                if (name == "converter.yaml")
                    Assert.Contains("\"P03.01[2]\": ", json);
            }
        }

        [Theory]
        [InlineData("P03.01")]
        [InlineData("P03.01[*]")]
        [InlineData("P03.01[5]")]
        public void ValueOfAContainerIsUnknown(string key)
        {
            var device = DescriptionFixtures.Device("converter.yaml");
            var json = ArchiveFixtures.Write(new ValueVersion(device, ArchiveFixtures.Time, ValueOrigin.Device, "1.0",
                ArchiveFixtures.Values(("P03.01[2]", RawValue.FromInteger(38)))), device);
            ArchiveFixtures.Read(json.Replace("P03.01[2]", key), device, out var problems);
            Assert.Contains(problems, p => p.Code == ProblemCode.UnknownItem);
        }
    }
}
