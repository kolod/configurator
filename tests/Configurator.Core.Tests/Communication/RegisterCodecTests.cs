using System;
using System.Linq;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Values;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class RegisterCodecTests
    {
        private static Item Create(string fields) => ValueFixtures.Device("X " + fields).Find("X");

        private static RawValue Decode(string fields, params int[] registers) => Decode(fields, null, false, registers);

        private static RawValue Decode(string fields, int? bit, bool isHighByte, params int[] registers) =>
            // One register before the value shows that the offset is used.
            RegisterCodec.Decode(new[] { 0x5555 }.Concat(registers).Select(r => (ushort)r).ToArray(), 1,
                new ModbusAddress(ModbusArea.Holding, 1000, bit, isHighByte), Create(fields).Representation);

        [Theory]
        [InlineData("uint16", "big", "big", 0x1234L, 0x1234, 0)]
        [InlineData("uint16", "little", "big", 0x1234L, 0x3412, 0)]
        [InlineData("int16", "big", "little", -2L, 0xFFFE, 0)]
        [InlineData("int16", "little", "big", -2L, 0xFEFF, 0)]
        [InlineData("uint32", "big", "big", 0x89ABCDEFL, 0x89AB, 0xCDEF)]
        [InlineData("uint32", "big", "little", 0x89ABCDEFL, 0xCDEF, 0x89AB)]
        [InlineData("uint32", "little", "big", 0x89ABCDEFL, 0xAB89, 0xEFCD)]
        [InlineData("uint32", "little", "little", 0x89ABCDEFL, 0xEFCD, 0xAB89)]
        [InlineData("int32", "big", "big", -2L, 0xFFFF, 0xFFFE)]
        public void DecodesIntegersInEveryOrder(string type, string bytes, string words, long expected, int first, int second) =>
            Assert.Equal(RawValue.FromInteger(expected),
                Decode($"type: {type}, encoding: {{ byteOrder: {bytes}, wordOrder: {words} }}", first, second));

        [Fact]
        public void DecodesBitFields()
        {
            Assert.Equal(RawValue.FromInteger(0x8001), Decode("type: bits16, bits: { 0: A }", 0x8001));
            Assert.Equal(RawValue.FromInteger(0x80000001), Decode("type: bits32, bits: { 0: A }", 0x8000, 1));
        }

        [Fact]
        public void FloatKeepsItsBits()
        {
            Assert.Equal(RawValue.FromFloat(1.5f), Decode("type: float32", 0x3FC0, 0));
            Assert.Equal(0x7FA01234u, Decode("type: float32", 0x7FA0, 0x1234).FloatBits);
            Assert.Equal(0x7FA01234u, Decode("type: float32, encoding: { wordOrder: little }", 0x1234, 0x7FA0).FloatBits);
        }

        [Fact]
        public void PartsOfARegisterAreTakenFromTheRegisterAsSent()
        {
            var relay = ValueFixtures.Device();
            foreach (var order in new[] { "big", "little" })
            {
                var encoding = $", encoding: {{ byteOrder: {order} }}";
                Assert.Equal(-128L, Decode("type: int8" + encoding, null, true, 0x8001).Integer);
                Assert.Equal(1L, Decode("type: int8" + encoding, null, false, 0x8001).Integer);
                Assert.Equal(0x80L, Decode("type: uint8" + encoding, null, true, 0x8001).Integer);
            }

            var alarm = relay.Find("ALM");
            var address = (ModbusAddress)alarm.GetAddress(relay.Interfaces[0]);
            Assert.True(RegisterCodec.Decode(new ushort[] { 8 }, 0, address, alarm.Representation).Boolean);
            Assert.False(RegisterCodec.Decode(new ushort[] { 0xFFF7 }, 0, address, alarm.Representation).Boolean);
        }

        [Fact]
        public void DecodesTexts()
        {
            Assert.Equal("ABC", Decode("type: text, length: 6", 0x4142, 0x4300, 0).Text);
            Assert.Equal("ABC", Decode("type: text, length: 3, encoding: { byteOrder: little }", 0x4241, 0x9943).Text);
            Assert.Equal("ABC", Decode("type: text, length: 3", 0x4142, 0x4399).Text); // the last half register is not text
            Assert.Equal("", Decode("type: text, length: 2", 0).Text);
            Assert.Equal("ü", Decode("type: text, length: 4", 0xC3BC, 0).Text);
            Assert.Equal(new byte[] { 0xFF, 0x41, 0, 0 }, Decode("type: text, length: 4", 0xFF41, 0).GetBytes());
        }

        [Theory]
        [InlineData(DataType.UInt16, 0xFFFEL, 0xFFFE)]
        [InlineData(DataType.Int16, -2L, 0xFFFE)]
        [InlineData(DataType.Int16, 5L, 5)]
        [InlineData(DataType.Bits16, 0x8001L, 0x8001)]
        public void EncodesWholeRegisters(DataType type, long value, int register)
        {
            Assert.Equal(register, RegisterCodec.Encode(RawValue.FromInteger(value), type, ByteOrder.Big));
            Assert.Equal(((register & 255) << 8) | (register >> 8), RegisterCodec.Encode(RawValue.FromInteger(value), type, ByteOrder.Little));
        }

        [Fact]
        public void EncodingNeverCutsAValue()
        {
            Assert.Throws<ArgumentException>(() => RegisterCodec.Encode(RawValue.FromInteger(65536), DataType.UInt16, ByteOrder.Big));
            Assert.Throws<ArgumentException>(() => RegisterCodec.Encode(RawValue.FromInteger(-1), DataType.UInt16, ByteOrder.Big));
            Assert.Throws<ArgumentException>(() => RegisterCodec.Encode(RawValue.FromInteger(40000), DataType.Int16, ByteOrder.Big));
            Assert.Throws<ArgumentException>(() => RegisterCodec.Encode(RawValue.FromInteger(1), DataType.UInt32, ByteOrder.Big));
            Assert.Throws<ArgumentException>(() => RegisterCodec.Encode(RawValue.FromBoolean(true), DataType.UInt16, ByteOrder.Big));
        }

        [Fact]
        public void OnlyWholeHoldingRegistersCanBeWritten()
        {
            var writable = Enum.GetValues(typeof(DataType)).Cast<DataType>()
                .Where(t => RegisterCodec.CanWrite(new ModbusAddress(ModbusArea.Holding, 1, null, false), t));
            Assert.Equal(new[] { DataType.Int16, DataType.UInt16, DataType.Bits16 }, writable);
            Assert.False(RegisterCodec.CanWrite(new ModbusAddress(ModbusArea.Input, 1, null, false), DataType.UInt16));
            Assert.False(RegisterCodec.CanWrite(null, DataType.UInt16));
        }
    }
}
