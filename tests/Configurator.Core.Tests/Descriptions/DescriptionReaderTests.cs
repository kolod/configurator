using System.Linq;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Descriptions
{
    public class DescriptionReaderTests
    {
        [Fact]
        public void ReadsDeviceData()
        {
            var info = DescriptionFixtures.Device("converter.yaml").Device;
            Assert.Equal("example.vfd100-1k5", info.Id);
            Assert.Equal(3, info.Revision);
            Assert.Equal("Приклад VFD-100, 1,5 кВт", info.Name.Get("uk"));
            Assert.Equal("Example Drives", info.Manufacturer);
            Assert.Equal("1.10", info.FirmwareMin);
            Assert.Equal("2.99", info.FirmwareMax);
            Assert.Equal("CC0-1.0", info.License);
            Assert.Equal("Corrected limits", Assert.Single(info.Changes).Text.Get("en"));
            Assert.False(info.IsVerified);
        }

        [Fact]
        public void ReadsEveryPropertyOfAParameter()
        {
            var device = DescriptionFixtures.Device("converter.yaml");
            var item = device.Find("P02.01");
            Assert.Equal("Номінальний струм двигуна", item.Name.Get("uk"));
            Assert.Equal("Copy the value from the motor nameplate.", item.Description.Get("de"));
            Assert.Equal("motor", item.Parameter.Group.Id);
            Assert.Equal(DataType.UInt16, item.Representation.Type);
            Assert.Equal("A", item.Representation.Unit.Get("uk"));
            Assert.Equal(10m, item.Representation.Display.Divisor.Constant);
            Assert.Equal(1m, item.Representation.Display.Decimals.Constant);
            Assert.Equal(0.1m, item.Representation.Min.Constant);
            Assert.Equal(20m, item.Representation.Max.Constant);
            Assert.Equal(3.8m, item.Representation.Default.Constant.Number);
            Assert.Equal(Access.ReadWrite, item.Access);
            Assert.Equal(ItemFlags.Dangerous, item.Flags);
            Assert.Equal(20, item.PauseAfterMs);
            Assert.IsType<GroupCondition>(item.WriteIf);
            Assert.Equal("P00.03", device.Find("P00.04").Representation.Max.Reference.ToString());
            Assert.Equal(0xFFFF, device.Find("P00.04").Representation.Default.Special.Integer);
            Assert.Equal("Без обмеження", device.Find("P00.04").Representation.Special.Single().Name.Get("uk"));
            Assert.Equal("Векторне", device.Find("P05.00").Representation.Options.Values[1].Name.Get("uk"));
            Assert.Equal("Аварія", device.Find("d00.02").Representation.Bits[1].Get("uk"));
            Assert.Equal(-1, device.Find("P00.03").Order);
            Assert.NotNull(device.Find("P05.02").VisibleIf);
        }

        [Fact]
        public void ReadsEveryAccessModeAndDataKind()
        {
            var device = DescriptionFixtures.Device("relay.yaml");
            Assert.Equal(Access.Write, device.Find("1-20").Access);
            Assert.Equal(Access.Read, device.Find("SN").Access);
            Assert.Equal(12, device.Find("SN").Representation.Length);
            Assert.Equal(DataType.Float32, device.Find("010").Representation.Type);
            Assert.Equal(ByteOrder.Little, device.Find("010").Representation.WordOrder);
            Assert.Equal(ByteOrder.Big, device.Find("010").Representation.ByteOrder);
            Assert.Equal("Only in the delay mode", device.GetText(device.Find("1").WriteIf).Get("en"));
        }

        [Fact]
        public void KeepsParameterNumbersAndOrder()
        {
            var device = DescriptionFixtures.Device("relay.yaml");
            Assert.Equal(new[] { "1", "2", "1-20", "010", "SN", "T-low", "ALM" }, device.Items.Select(i => i.Key.ToString()));
            Assert.Null(device.Find("10"));
        }

        [Fact]
        public void ReadsRules()
        {
            var device = DescriptionFixtures.Device("converter.yaml");
            Assert.True(device.Identification.IsIdentifiable);
            Assert.Equal(2, device.Identification.Match.Count);
            Assert.Equal("d00.01", device.Identification.Firmware.ToString());
            Assert.NotNull(device.Running);
            var unlock = Assert.Single(device.Restore.Unlock);
            Assert.Equal("Сервісний пароль", unlock.Ask.Get("uk"));
            Assert.Null(unlock.Value);
            var commit = Assert.Single(device.Restore.Commit);
            Assert.Equal(1, commit.Value.Integer);
            Assert.Equal(500, commit.PauseAfterMs);
            Assert.True(device.Restore.Restart);
            Assert.False(DescriptionFixtures.Device("relay.yaml").Identification.IsIdentifiable);
        }

        [Fact]
        public void MissingLimitParameterIsNamedWithItsLine()
        {
            var yaml = DescriptionFixtures.DeviceText("converter.yaml").Replace("max: { parameter: \"P00.03\" }", "max: { parameter: \"P00.77\" }");
            var result = DescriptionFixtures.ReadText(yaml);
            Assert.Null(result.Value);
            var problem = Assert.Single(result.Problems);
            Assert.Equal(ProblemCode.UnknownReference, problem.Code);
            Assert.Equal("P00.04", problem.Subject);
            Assert.Contains("P00.77", ProblemText.Get(problem, "uk"));
            var line = yaml.Split('\n').TakeWhile(l => !l.Contains("P00.77")).Count() + 1;
            Assert.Equal(line, problem.Line);
        }

        [Fact]
        public void ReportsAllIndependentMistakes()
        {
            var yaml = DescriptionFixtures.DeviceText("converter.yaml")
                .Replace("revision: 3\n  name", "revision: x\n  name").Replace("revision: 3\r\n  name", "revision: x\r\n  name")
                .Replace("options: controlMode", "options: other")
                .Replace("group: motor", "group: engine")
                .Replace("type: int32", "type: int33")
                .Replace("model: \"d00.00\"", "model: \"d99\"");
            var codes = DescriptionFixtures.ReadText(yaml).Problems.Select(p => p.Code).ToList();
            Assert.Equal(new[]
            {
                ProblemCode.WrongType, ProblemCode.OutOfRange, ProblemCode.UnknownReference,
                ProblemCode.UnknownReference, ProblemCode.UnknownReference,
                ProblemCode.UnknownReference, ProblemCode.UnknownReference // three parameters are in the group
            }.OrderBy(c => c), codes.OrderBy(c => c));
        }

        [Fact]
        public void WrongTypeDoesNotHideOtherMistakesOfTheParameter()
        {
            var yaml = DescriptionFixtures.DeviceText("converter.yaml")
                .Replace("type: int32", "type: int33")
                .Replace("decimals: { parameter: \"P05.01\" }", "decimals: { parameter: \"P9\" }, extra: 1");
            Assert.Equal(new[] { ProblemCode.OutOfRange, ProblemCode.UnknownField, ProblemCode.UnknownReference },
                DescriptionFixtures.ReadText(yaml).Problems.Select(p => p.Code).OrderBy(c => c.ToString()));
        }

        [Fact]
        public void UnknownInterfaceTypeLeavesTheDeviceUsable()
        {
            var yaml = DescriptionFixtures.DeviceText("relay.yaml")
                .Replace("identification:", "  - { id: ow, type: other, speed: 9600 }\nidentification:")
                .Replace("address: { modbus: { area: holding, register: 0 } }", "address: { modbus: { area: holding, register: 0 }, other: { name: \"t.on\", index: 0 } }");
            var result = DescriptionFixtures.ReadText(yaml);
            Assert.NotNull(result.Value);
            Assert.Equal(ProblemCode.UnknownInterface, Assert.Single(result.Problems).Code);
            Assert.False(result.Value.Interfaces[1].IsSupported);
        }

        [Fact]
        public void OnlyUnknownInterfacesAreAnError()
        {
            var yaml = DescriptionFixtures.DeviceText("relay.yaml").Replace("type: modbus-rtu", "type: other");
            var result = DescriptionFixtures.ReadText(yaml);
            Assert.Null(result.Value);
            Assert.Equal(new[] { ProblemCode.UnknownInterface, ProblemCode.NoUsableInterface }, result.Problems.Select(p => p.Code));
        }

        [Fact]
        public void ItemReachableOnlyThroughUnknownInterfaceIsAnError()
        {
            var yaml = DescriptionFixtures.DeviceText("relay.yaml")
                .Replace("identification:", "  - { id: ow, type: other }\nidentification:")
                .Replace("address: { modbus: { area: input, register: 20 } }", "address: { ow: { name: \"sn\" } }");
            var problem = DescriptionFixtures.ReadText(yaml).Problems.Single(p => p.Severity == Severity.Error);
            Assert.Equal(ProblemCode.NoUsableInterface, problem.Code);
            Assert.Equal("SN", problem.Subject);
        }

        [Fact]
        public void NewerFormatIsTheOnlyReport()
        {
            var problem = Assert.Single(DescriptionFixtures.ReadText("format: 7\nnew: { x: 1 }\n").Problems);
            Assert.Equal(ProblemCode.FormatTooNew, problem.Code);
        }

        [Fact]
        public void MutualLimitsAreAllowed()
        {
            var yaml = DescriptionFixtures.DeviceText("converter.yaml").Replace("    min: 10\n", "    min: { parameter: \"P00.04\" }\n").Replace("    min: 10\r\n", "    min: { parameter: \"P00.04\" }\r\n");
            Assert.Contains("min: { parameter: \"P00.04\" }", yaml);
            Assert.Empty(DescriptionFixtures.ReadText(yaml).Problems);
        }

        [Theory]
        [InlineData("text")]
        [InlineData("[1, 2]")]
        [InlineData("{}")]
        [InlineData("format: 1\ndevice: 5\ninterfaces: 5\nidentification: 5\nparameters: 5\nstate: 5\nrestore: 5\ngroups: 5\noptions: 5\nconditions: 5\n")]
        [InlineData("format: 1\ndevice: []\ninterfaces: [1]\nidentification: []\nparameters: [[]]\nstate: []\nrestore: { unlock: [1], commit: 2 }\ngroups: [1]\noptions: { a: 1 }\nconditions: { a: [] }\n")]
        public void WrongShapesAreReportedWithoutFailure(string yaml)
        {
            var result = DescriptionFixtures.ReadText(yaml);
            Assert.Null(result.Value);
            Assert.NotEmpty(result.Problems);
        }

        [Fact]
        public void ManyParametersAreLimited()
        {
            var item = "  - { id: \"N{0}\", name: N, address: { modbus: { area: input, register: 1 } }, type: uint16, access: read }\n";
            var yaml = DescriptionFixtures.DeviceText("relay.yaml") +
                       string.Concat(Enumerable.Range(0, 20001).Select(i => item.Replace("{0}", i.ToString())));
            Assert.Contains(DescriptionFixtures.ReadText(yaml).Problems, p => p.Code == ProblemCode.LimitExceeded);
        }
    }
}
