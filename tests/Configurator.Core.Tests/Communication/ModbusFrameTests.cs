using System;
using System.Globalization;
using System.Linq;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Modbus;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>Reference frames of contracts/modbus-exchange.md: from the manual and from captures of a real converter.</summary>
    public class ModbusFrameTests
    {
        internal static byte[] Bytes(string text) =>
            text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(b => byte.Parse(b, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();

        private static ExchangeResult Find(byte[] request, byte[] received, int? errorRegister = null) =>
            ModbusFrame.FindAnswer(request, received, 0, received.Length, errorRegister, out _);

        [Theory]
        [InlineData(2, 0xF00A, 5000, "02 06 F0 0A 13 88 97 AD")]
        [InlineData(1, 0xF000, 1, "01 06 F0 00 00 01 7B 0A")]
        public void BuildsWrites(int address, int register, int value, string frame) =>
            Assert.Equal(Bytes(frame), ModbusFrame.Write(address, register, (ushort)value));

        [Theory]
        [InlineData(0xF002, 2, "01 03 F0 02 00 02 56 CB", "01 03 04 00 00 00 01 3B F3", new[] { 0, 1 })]
        [InlineData(0x3000, 1, "01 03 30 00 00 01 8B 0A", "01 03 02 00 03 F8 45", new[] { 3 })]
        [InlineData(0x8000, 1, "01 03 80 00 00 01 AD CA", "01 03 02 00 00 B8 44", new[] { 0 })]
        public void BuildsReadsAndAcceptsTheirAnswers(int register, int count, string request, string answer, int[] values)
        {
            Assert.Equal(Bytes(request), ModbusFrame.Read(1, 3, register, count));
            var result = Find(Bytes(request), Bytes(answer));
            Assert.Equal(ExchangeKind.Success, result.Kind);
            Assert.Equal(values, result.Registers.Select(r => (int)r));
        }

        /// <summary>The last two are frames of a real TPM138, the first one is that of the Modbus specification with address 1.</summary>
        [Theory]
        [InlineData(1, 1, 19, 19, "01 01 03 CD 6B 05", "1011001111010110101")]
        [InlineData(8, 1, 0, 8, "08 01 01 00 52 14", "00000000")]
        [InlineData(8, 4, 64, 5, "08 04 0A 00 01 00 00 00 00 00 00 00 00 C1 24", "10000")]
        public void ReadsCoilsAndInputRegisters(int address, int function, int register, int count, string answer, string values)
        {
            var bytes = Bytes(answer);
            var request = ModbusFrame.Read(address, function, register, count);
            Assert.Equal(SimulatedDevice.Seal(new[] { address, function, 0, register, 0, count }.Select(b => (byte)b)), request);
            var result = Find(request, bytes.Length == bytes[2] + 3 ? SimulatedDevice.Seal(bytes) : bytes);
            Assert.Equal(ExchangeKind.Success, result.Kind);
            Assert.Equal(values, string.Concat(result.Registers));
        }

        [Theory]
        [InlineData(1, 3)]
        [InlineData(3, 4)]
        [InlineData(4, 3)]
        [InlineData(4, 1)]
        public void AnswerOfAnotherAreaIsNotAccepted(int asked, int answered)
        {
            var content = answered == 1 ? new byte[] { 1, 1, 1, 0 } : new byte[] { 1, (byte)answered, 2, 0, 5 };
            Assert.Null(Find(ModbusFrame.Read(1, asked, 0, 1), SimulatedDevice.Seal(content)));
        }

        [Fact]
        public void CorrectAnswerToAWriteRepeatsIt()
        {
            var request = Bytes("02 06 F0 0A 13 88 97 AD");
            Assert.Equal(ExchangeKind.Success, Find(request, request).Kind);
            Assert.Null(Find(request, SimulatedDevice.Seal(new byte[] { 2, 6, 0xF0, 0x0A, 0x13, 0x87 })));
            Assert.Null(Find(request, SimulatedDevice.Seal(new byte[] { 2, 6, 0xF0, 0x0B, 0x13, 0x88 })));
        }

        [Fact]
        public void RefusalWithFunction06NeedsTheRegisterOfTheDescription()
        {
            var write = Bytes("01 06 F0 00 00 01 7B 0A");
            var answer = Bytes("01 06 80 01 00 06 71 C8");
            Assert.Null(Find(write, answer));
            Assert.Null(Find(write, answer, 0x8002));
            foreach (var request in new[] { write, ModbusFrame.Read(1, 3, 0x1000, 1) })
            {
                var result = Find(request, answer, 0x8001);
                Assert.Equal((ExchangeKind.Refused, 6, true), (result.Kind, result.Code, result.IsDescribedCode));
            }
        }

        [Fact]
        public void ExceptionIsARefusal()
        {
            var result = Find(ModbusFrame.Read(1, 3, 0, 1), SimulatedDevice.Seal(new byte[] { 1, 0x83, 2 }));
            Assert.Equal((ExchangeKind.Refused, 2, false), (result.Kind, result.Code, result.IsDescribedCode));
            Assert.Null(Find(ModbusFrame.Read(1, 3, 0, 1), SimulatedDevice.Seal(new byte[] { 1, 0x86, 2 })));
            Assert.Null(Find(ModbusFrame.Read(1, 3, 0, 1), SimulatedDevice.Seal(new byte[] { 2, 0x83, 2 })));
        }

        [Fact]
        public void AnswerWithAnotherNumberOfRegistersIsNotAccepted() =>
            Assert.Null(Find(ModbusFrame.Read(1, 3, 0, 1), Bytes("01 03 04 00 00 00 01 3B F3")));

        [Fact]
        public void BytesBeforeTheAnswerAreSkipped()
        {
            var received = Bytes("00 01 03 01 03 02 00 03 F8 45");
            var result = ModbusFrame.FindAnswer(Bytes("01 03 30 00 00 01 8B 0A"), received, 0, received.Length, null, out var position);
            Assert.Equal((3, 3), (position, result.Registers[0]));
        }

        [Theory]
        [InlineData("01 03 F0 02 00 02 56 CB", "01 03 04 00 00 00 01 3B F3")]
        [InlineData("08 01 00 00 00 08 3D 55", "08 01 01 00 52 14")]
        [InlineData("08 04 00 40 00 01 30 87", "08 04 02 00 01 A4 F1")]
        [InlineData("01 06 F0 00 00 01 7B 0A", "01 06 F0 00 00 01 7B 0A")]
        [InlineData("01 06 F0 00 00 01 7B 0A", "01 06 80 01 00 06 71 C8")]
        public void EveryChangedBitAndEveryMissingByteIsNoticed(string request, string answer)
        {
            var sent = Bytes(request);
            var good = Bytes(answer);
            Assert.NotNull(Find(sent, good, 0x8001));
            for (var bit = 0; bit < 8 * good.Length; bit++)
            {
                var bad = good.ToArray();
                bad[bit / 8] ^= (byte)(1 << (bit % 8));
                Assert.Null(Find(sent, bad, 0x8001));
            }

            for (var i = 0; i < good.Length; i++)
                Assert.Null(Find(sent, good.Where((b, n) => n != i).ToArray(), 0x8001));
        }
    }
}
