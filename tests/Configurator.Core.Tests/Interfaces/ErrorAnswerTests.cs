using System.Linq;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Interfaces
{
    /// <summary>"errorAnswer" in contracts/format-additions.md.</summary>
    public class ErrorAnswerTests
    {
        private const string Restore = "restore: { commit: [ { address: { modbus: { area: holding, register: 0x8001 } }, type: uint16, value: 1 } ] }\n";

        private static string Relay(string errorAnswer, string more = "") => DescriptionFixtures.DeviceText("relay.yaml")
            .Replace("type: modbus-rtu", "type: modbus-rtu\n    errorAnswer: " + errorAnswer) + more;

        private static string Parameter(string area, string access) =>
            $"  - {{ id: E, name: E, address: {{ modbus: {{ area: {area}, register: 0x8001 }} }}, type: uint16, access: {access} }}\n";

        private static string Codes(string yaml) => ArchiveFixtures.Codes(DescriptionFixtures.ReadText(yaml).Problems);

        [Fact]
        public void IsReadWithItsCodes()
        {
            var result = DescriptionFixtures.ReadText(Relay("{ register: 0x8001, codes: [ { value: 6, name: { en: No, uk: Ні } } ] }"));
            Assert.Empty(result.Problems);
            var answer = ((ModbusRtuSettings)result.Value.Interfaces[0].Settings).ErrorAnswer;
            Assert.Equal(0x8001, answer.Register);
            Assert.Equal("Ні", answer.FindName(6).Get("uk"));
            Assert.Null(answer.FindName(7));
        }

        [Fact]
        public void IsOptionalAndSoAreTheCodes()
        {
            Assert.Null(((ModbusRtuSettings)DescriptionFixtures.Device("relay.yaml").Interfaces[0].Settings).ErrorAnswer);
            Assert.Equal("", Codes(Relay("{ register: 999 }")));
        }

        [Theory]
        [InlineData("{ codes: [ { value: 1, name: A } ] }", "missing-field")]
        [InlineData("{ register: 65536 }", "out-of-range")]
        [InlineData("{ register: -1 }", "out-of-range")]
        [InlineData("{ register: 1000, code: 1 }", "unknown-field")]
        [InlineData("{ register: 1000, codes: [ { value: 65536, name: A } ] }", "out-of-range")]
        [InlineData("{ register: 1000, codes: [ { value: -1, name: A } ] }", "out-of-range")]
        [InlineData("{ register: 1000, codes: [ { value: 1, name: A }, { value: 1, name: B } ] }", "duplicate")]
        [InlineData("{ register: 1000, codes: [ { value: 1 } ] }", "missing-field")]
        [InlineData("0x8001", "wrong-type")]
        public void MistakesAreReported(string errorAnswer, string expected) => Assert.Equal(expected, Codes(Relay(errorAnswer)));

        [Theory]
        [InlineData("holding", "read-write", "field-conflict")]
        [InlineData("holding", "write", "field-conflict")]
        [InlineData("holding", "read", "")]
        [InlineData("input", "read", "")]
        public void WritableItemAtTheRegisterIsAConflict(string area, string access, string expected) =>
            Assert.Equal(expected, Codes(Relay("{ register: 0x8001 }", Parameter(area, access))));

        [Fact]
        public void WriteStepAtTheRegisterIsAConflict()
        {
            var problem = Assert.Single(DescriptionFixtures.ReadText(Relay("{ register: 0x8001 }").Replace("parameters:", Restore + "parameters:")).Problems);
            Assert.Equal((ProblemCode.FieldConflict, "restore"), (problem.Code, problem.Subject));
            Assert.Equal("", Codes(Relay("{ register: 0x8002 }").Replace("parameters:", Restore + "parameters:")));
            Assert.Equal("field-conflict", Codes(Relay("{ register: 0x8001 }").Replace("parameters:",
                Restore.Replace("commit", "unlock").Replace("value: 1", "ask: Password") + "parameters:")));
        }
    }
}
