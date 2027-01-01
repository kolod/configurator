using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Communication;
using Xunit;

namespace Configurator.Core.Tests.Descriptions
{
    /// <summary>Research R-13 of specs/008-mcp-server: no protection disappears without being named.</summary>
    public class ProtectionComparerTests
    {
        private const string Yaml = @"
format: 1
device: { id: example.press, revision: 1, name: Press, manufacturer: Example, author: J. Smith, source: Manual, verified: true, firmware: { min: ""1.0"", max: ""2.0"" } }
interfaces:
  - { id: rs485, type: modbus-rtu, baudRates: [9600], frames: [8N1], factory: { baudRate: 9600, frame: 8N1, address: 1 } }
identification: { match: [ { parameter: ""ID"", equals: 5 } ], model: ""ID"" }
state: { running: { parameter: ""ST"", equals: 1, text: Running } }
restore: { unlock: [ { parameter: ""KEY"", value: 7, publicCode: true } ], commit: [ { parameter: ""KEY"", value: 9 } ], restart: true }
conditions:
  idle: { parameter: ""ST"", equals: 0, text: Idle }
  calm: { all: [ idle, { not: running } ], text: Calm }
parameters:
  - { id: ""ID"", name: Model, address: { modbus: { area: holding, register: 0 } }, type: uint16, access: read }
  - { id: ""ST"", name: State, address: { modbus: { area: holding, register: 1 } }, type: uint16, access: read }
  - { id: ""KEY"", name: Key, address: { modbus: { area: holding, register: 2 } }, type: uint16, access: write, flags: [dangerous] }
  - { id: ""SPEED"", name: Speed, address: { modbus: { area: holding, register: 10 } }, type: uint16, min: 5, max: 600, step: 0.5, display: { divisor: 10, decimals: 1 }, access: read-write, writeIf: calm }
  - { id: ""MODE"", name: Mode, address: { modbus: { area: holding, register: 11 } }, type: uint16, options: [ { value: 0, name: { en: Slow, uk: Повільно } }, { value: 1, name: Fast } ], access: read-write, writeIf: { not: running, text: Stop it } }
  - { id: ""ADR"", name: Address, address: { modbus: { area: holding, register: 12 } }, type: uint16, access: read-write, flags: [communication, device-specific] }
  - { id: ""PIN"", name: Access code, address: { modbus: { area: holding, register: 20 } }, type: text, length: 8, access: read-write, flags: [secret, dangerous] }
  - { id: ""HOURS"", name: Hours, address: { modbus: { area: holding, register: 30 } }, type: uint16, access: read-write, flags: [volatile] }
  - { id: ""LOW"", name: Low part, address: { modbus: { area: holding, register: 40, byte: low } }, type: uint8, access: read-write, flags: [dangerous] }
  - { id: ""HIGH"", name: High part, address: { modbus: { area: holding, register: 40, byte: high } }, type: uint8, access: read-write }
  - { id: ""SET"", name: Set point, address: { modbus: { area: holding, register: 50 } }, type: uint16, max: { parameter: ""SPEED"" }, access: read-write }
";

        [Fact]
        public void TheSameDescriptionLosesNothing()
        {
            Assert.Empty(Compare());
            foreach (var file in new[] { DescriptionFixtures.DeviceText("drive.yaml"), DescriptionFixtures.DeviceText("converter.yaml"), DescriptionFixtures.FileText("aqteck.tpm138-modbus.yaml"),
                         DescriptionFixtures.FileText("aqteck.tpm138-oven.yaml"), DescriptionFixtures.FileText("gmtcnt.micno-00220h.yaml") })
                Assert.Empty(ProtectionComparer.Compare(Read(file), Read(file)));
        }

        [Theory]
        [InlineData("flags: [secret, dangerous]", "flags: [dangerous]", "PIN SecretMark")]
        [InlineData("flags: [secret, dangerous]", "flags: [secret]", "PIN DangerousMark")]
        [InlineData("flags: [communication, device-specific]", "flags: [device-specific]", "ADR CommunicationMark")]
        [InlineData("flags: [communication, device-specific]", "flags: [communication]", "ADR DeviceSpecificMark")]
        [InlineData(", flags: [communication, device-specific]", "", "ADR CommunicationMark; ADR DeviceSpecificMark")]
        public void ALostMarkIsNamed(string old, string changed, string losses)
        {
            Assert.Equal(losses, Text(Compare((old, changed))));
            // More marks are more protection.
            Assert.Empty(ProtectionComparer.Compare(Read(Change((old, changed))), Read(Yaml)));
        }

        [Fact]
        public void WiderAccessIsNamed()
        {
            const string state = "name: State, address: { modbus: { area: holding, register: 1 } }, type: uint16, access: read";
            var loss = Assert.Single(Compare((state, state + "-write")));
            Assert.Equal(("ST", ProtectionPart.Access, "read", "read-write"), (loss.Key.ToString(), loss.Part, loss.Before, loss.After));
            Assert.Equal("State", loss.Name.Get("en"));
            Assert.Empty(ProtectionComparer.Compare(Read(Change((state, state + "-write"))), Read(Yaml)));
            // Also what could only be written, for example a password.
            loss = Assert.Single(Compare(("access: write, flags", "access: read-write, flags")));
            Assert.Equal(("KEY", "write", "read-write"), (loss.Key.ToString(), loss.Before, loss.After));
        }

        /// <summary>A measured value is never restored.</summary>
        [Fact]
        public void AMeasuredValueThatBecomesASettingIsNamed()
        {
            var loss = Assert.Single(Compare((", flags: [volatile]", "")));
            Assert.Equal(("HOURS", ProtectionPart.Access, "read-write, volatile", "read-write"), (loss.Key.ToString(), loss.Part, loss.Before, loss.After));
        }

        [Theory]
        [InlineData("max: 600", "max: 601", "SPEED Limits", "5 … 600", "5 … 601")]
        [InlineData("max: 600", "max: 599", "SPEED Limits", "5 … 600", "5 … 599")]
        [InlineData("min: 5, max: 600, ", "", "SPEED Limits", "5 … 600", "uint16")]
        [InlineData("display: { divisor: 10, decimals: 1 }", "display: { divisor: 1, decimals: 1 }", "SPEED Limits", "/ 10", "× 1")]
        [InlineData("max: { parameter: \"SPEED\" }", "max: { parameter: \"ADR\" }", "SET Limits", "SPEED", "ADR")]
        [InlineData("step: 0.5", "step: 0.1", "SPEED Step", "0.5", "0.1")]
        [InlineData("step: 0.5, ", "", "SPEED Step", "0.5", "–")]
        [InlineData("{ value: 1, name: Fast }", "{ value: 1, name: Fast }, { value: 2, name: Turbo }", "MODE Options", "–", "2 = Turbo")]
        [InlineData(", { value: 1, name: Fast }", "", "MODE Options", "1 = Fast", "–")]
        [InlineData("name: Fast", "name: Slow", "MODE Options", "1 = Fast", "1 = Slow")]
        [InlineData("Повільно", "Швидко", "MODE Options", "0 = Slow / Повільно", "0 = Slow / Швидко")]
        [InlineData("type: uint16, access: read-write, flags: [communication, device-specific]", "type: uint32, access: read-write, flags: [communication, device-specific]", "ADR Limits", "uint16", "uint32")]
        public void AChangedRangeIsNamed(string old, string changed, string losses, string before, string after)
        {
            var result = Compare((old, changed));
            Assert.Equal(losses, Text(result));
            Assert.Contains(before, result[0].Before);
            Assert.Contains(after, result[0].After);
        }

        [Fact]
        public void AnotherTranslationOfAnOptionIsNoLoss() => Assert.Empty(Compare(("name: Fast", "name: { en: Fast, uk: Швидко }")));

        [Theory]
        // One of an item, of a shared one, and of the state that both use.
        [InlineData("writeIf: { not: running, text: Stop it }", "writeIf: running", "MODE WriteCondition")]
        [InlineData(", writeIf: { not: running, text: Stop it }", "", "MODE WriteCondition")]
        [InlineData(", writeIf: calm", ", writeIf: idle", "SPEED WriteCondition")]
        [InlineData("idle: { parameter: \"ST\", equals: 0,", "idle: { parameter: \"ST\", lessOrEqual: 3,", "(idle) WriteCondition")]
        [InlineData("calm: { all:", "calm: { any:", "(calm) WriteCondition")]
        [InlineData("running: { parameter: \"ST\", equals: 1,", "running: { parameter: \"ST\", equals: 2,", "() Running")]
        // The condition stays as it is written, but asks another place of the device.
        [InlineData("id: \"ST\", name: State, address: { modbus: { area: holding, register: 1 } }", "id: \"ST\", name: State, address: { modbus: { area: holding, register: 9 } }", "ST Source")]
        [InlineData("id: \"ST\", name: State, address: { modbus: { area: holding, register: 1 } }, type: uint16", "id: \"ST\", name: State, address: { modbus: { area: holding, register: 1 } }, type: uint16, display: { multiplier: 5 }", "ST Source")]
        public void AChangedConditionIsNamed(string old, string changed, string losses) => Assert.Equal(losses, Text(Compare((old, changed))));

        [Fact]
        public void AConditionIsToldAsText()
        {
            var loss = Assert.Single(Compare((", writeIf: { not: running, text: Stop it }", "")));
            Assert.Equal(("not running", "–"), (loss.Before, loss.After));
            loss = Assert.Single(Compare(("idle: { parameter: \"ST\", equals: 0,", "idle: { any: [ { parameter: \"ST\", bit: 3, in: [0, 2] }, { parameter: \"ID\", notEquals: 1 } ],")));
            Assert.Equal(("ST = 0", "(ST.3 in 0, 2) or (ID ≠ 1)"), (loss.Before, loss.After));
        }

        [Theory]
        [InlineData("equals: 5", "equals: 6", "() Identification")]
        [InlineData(", model: \"ID\" }", " }", "() Identification")]
        [InlineData("identification: { match: [ { parameter: \"ID\", equals: 5 } ], model: \"ID\" }", "identification: none", "() Identification")]
        [InlineData(", firmware: { min: \"1.0\", max: \"2.0\" }", "", "() Firmware")]
        [InlineData("max: \"2.0\"", "max: \"3.0\"", "() Firmware")]
        [InlineData("restart: true", "restart: false", "() Restore")]
        [InlineData("value: 7", "value: 8", "() Restore")]
        [InlineData("commit: [ { parameter: \"KEY\", value: 9 } ], ", "", "() Restore")]
        public void AChangedRuleOfTheDeviceIsNamed(string old, string changed, string losses)
        {
            var result = Compare((old, changed));
            Assert.Equal(losses, Text(result));
            Assert.NotEqual(result[0].Before, result[0].After);
        }

        /// <summary>One point for all parameters, because it is one field of the file.</summary>
        [Fact]
        public void TheOrderOfBytesIsNamedOnce()
        {
            var loss = Assert.Single(Compare(("interfaces:", "encoding: { byteOrder: little }\ninterfaces:")), l => l.Part == ProtectionPart.Encoding);
            Assert.Null(loss.Key);
            Assert.Contains("SPEED", loss.After);
        }

        [Theory]
        // Another number, the same register.
        [InlineData("id: \"PIN\"", "id: \"P1\"", "P1 SecretMark; P1 DangerousMark")]
        // A part of the secret text only.
        [InlineData("id: \"PIN\"", "id: \"P1\"", "P1 SecretMark; P1 DangerousMark", "type: text, length: 8", "type: text, length: 2", "register: 20", "register: 23")]
        public void ANewNumberHidesNothing(string old, string changed, string losses, params string[] more)
        {
            var changes = new List<(string, string)> { (old, changed), ("flags: [secret, dangerous]", "flags: [volatile]") };
            for (var i = 0; i < more.Length; i += 2)
                changes.Add((more[i], more[i + 1]));
            var marks = Compare(changes.ToArray()).Where(l => l.Part == ProtectionPart.SecretMark || l.Part == ProtectionPart.DangerousMark);
            Assert.Equal(losses, Text(marks));
        }

        [Fact]
        public void AnotherNumberInTheSameRegisterHasTheSameRules()
        {
            var result = Compare(("parameters:", "parameters:\n  - { id: \"NEW\", name: New, address: { modbus: { area: holding, register: 10 } }, type: uint16, access: read-write }"));
            Assert.Equal("NEW WriteCondition; NEW Limits; NEW Step", Text(result));
            Assert.StartsWith("SPEED: ", result[0].Before);
        }

        /// <summary>The two halves of a register are different places.</summary>
        [Fact]
        public void ANeighbourIsNotTheSame()
        {
            Assert.Equal("LOW DangerousMark", Text(Compare(("type: uint8, access: read-write, flags: [dangerous]", "type: uint8, access: read-write"))));
            var whole = Compare(("parameters:", "parameters:\n  - { id: \"BOTH\", name: Both, address: { modbus: { area: holding, register: 40 } }, type: uint16, access: read-write }"));
            Assert.Contains(whole, l => l.Key.ToString() == "BOTH" && l.Part == ProtectionPart.DangerousMark);
        }

        /// <summary>A value that is only read needs no limits.</summary>
        [Fact]
        public void LessAccessIsNoLoss()
        {
            const string speed = "min: 5, max: 600, step: 0.5, display: { divisor: 10, decimals: 1 }, access: read-write, writeIf: calm";
            Assert.DoesNotContain(Compare((speed, "access: read")), l => l.Key?.ToString() == "SPEED" && l.Part != ProtectionPart.Source);
        }

        [Fact]
        public void TheAddressOfOvenIsComparedToo()
        {
            var text = DescriptionFixtures.FileText("aqteck.tpm138-oven.yaml");
            var description = Read(text);
            var item = description.Items.First(i => i.Flags.HasFlag(ItemFlags.Communication));
            var at = text.IndexOf("id: \"" + item.Key.Number + "\"", StringComparison.Ordinal);
            var flags = text.IndexOf("    flags: [communication]", at, StringComparison.Ordinal);
            var changed = text.Remove(flags, "    flags: [communication]".Length).Insert(at + 5, "X");
            var losses = ProtectionComparer.Compare(description, Read(changed));
            Assert.Contains(losses, l => l.Part == ProtectionPart.CommunicationMark && l.Key.Number == "X" + item.Key.Number && l.Before == item.Key + ": communication");
        }

        [Fact]
        public void NoSecretStepIsTold()
        {
            var yaml = Yaml.Replace("access: write, flags: [dangerous]", "access: write, flags: [dangerous, secret]");
            var loss = Assert.Single(ProtectionComparer.Compare(Read(yaml), Read(yaml.Replace("value: 7", "value: 31337"))));
            Assert.Equal(ProtectionPart.Restore, loss.Part);
            Assert.DoesNotContain("31337", loss.Before + loss.After);
            Assert.NotEqual(loss.Before, loss.After);
        }

        [Fact]
        public void TheMarkOfTheAgentIsRead()
        {
            Assert.False(Read(Yaml).Device.IsFromAgent);
            Assert.True(Read(Change(("verified: true", "verified: false, agent: true"))).Device.IsFromAgent);
            Assert.False(Read(Change(("verified: true", "verified: false, agent: false"))).Device.IsFromAgent);
            Assert.True(DescriptionFixtures.ReadText(Change(("verified: true", "verified: false, agent: perhaps"))).Problems.Count > 0);
        }

        private static IReadOnlyList<ProtectionLoss> Compare(params (string Old, string New)[] changes) => ProtectionComparer.Compare(Read(Yaml), Read(Change(changes)));

        private static string Change(params (string Old, string New)[] changes)
        {
            var text = Yaml;
            foreach (var (old, changed) in changes)
            {
                var at = text.IndexOf(old, StringComparison.Ordinal);
                Assert.True(at >= 0, old);
                text = text.Substring(0, at) + changed + text.Substring(at + old.Length);
            }

            return text;
        }

        private static DeviceDescription Read(string yaml)
        {
            var result = DescriptionFixtures.ReadText(yaml);
            Assert.True(result.Value != null, DescriptionFixtures.Describe(result));
            return result.Value;
        }

        private static string Text(IEnumerable<ProtectionLoss> losses) => string.Join("; ", losses.Select(l => (l.Key?.ToString() ?? "(" + l.Name + ")") + " " + l.Part));
    }
}
