using System;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Values
{
    public class RawValueTests
    {
        [Theory]
        [InlineData(DataType.Int8, -128L, 127L)]
        [InlineData(DataType.UInt8, 0L, 255L)]
        [InlineData(DataType.Int16, -32768L, 32767L)]
        [InlineData(DataType.UInt16, 0L, 65535L)]
        [InlineData(DataType.Int32, -2147483648L, 2147483647L)]
        [InlineData(DataType.UInt32, 0L, 4294967295L)]
        [InlineData(DataType.Bits8, 0L, 255L)]
        [InlineData(DataType.Bits16, 0L, 65535L)]
        [InlineData(DataType.Bits32, 0L, 4294967295L)]
        public void IntegerRanges(DataType type, long min, long max)
        {
            Assert.True(RawValue.FromInteger(min).Fits(type, 0));
            Assert.True(RawValue.FromInteger(max).Fits(type, 0));
            Assert.False(RawValue.FromInteger(min - 1).Fits(type, 0));
            Assert.False(RawValue.FromInteger(max + 1).Fits(type, 0));
            Assert.False(RawValue.FromBoolean(true).Fits(type, 0));
        }

        [Theory]
        [InlineData(0x7FC00000u)]
        [InlineData(0x7FC01234u)]
        [InlineData(0x7F800001u)]
        [InlineData(0x80000000u)]
        [InlineData(0x40A00000u)]
        public void FloatKeepsEveryBit(uint bits)
        {
            var value = RawValue.FromFloatBits(bits);
            Assert.Equal(bits, value.FloatBits);
            Assert.True(value.Fits(DataType.Float32, 0));
            Assert.Equal(value, RawValue.FromFloatBits(bits));
        }

        [Fact]
        public void NegativeZeroDiffersFromZero() =>
            Assert.NotEqual(RawValue.FromFloatBits(0x80000000), RawValue.FromFloatBits(0));

        [Fact]
        public void TextFitsByItsBytes()
        {
            Assert.True(RawValue.FromText("ABCD").Fits(DataType.Text, 4));
            Assert.False(RawValue.FromText("ABCDE").Fits(DataType.Text, 4));
            Assert.False(RawValue.FromText("Дім").Fits(DataType.Text, 4));
            Assert.False(RawValue.FromText("\uD83D").Fits(DataType.Text, 4));
            Assert.True(RawValue.FromText("\uD83D\uDE00").Fits(DataType.Text, 4));
        }

        [Fact]
        public void BytesAreCopiedAndCompared()
        {
            var bytes = new byte[] { 1, 2 };
            var value = RawValue.FromBytes(bytes);
            bytes[0] = 9;
            Assert.Equal(RawValue.FromBytes(new byte[] { 1, 2 }), value);
            Assert.NotEqual(RawValue.FromBytes(new byte[] { 1 }), value);
            Assert.True(value.Fits(DataType.Text, 2));
            Assert.False(value.Fits(DataType.UInt16, 0));
        }

        [Fact]
        public void KindsAreNeverEqual()
        {
            Assert.NotEqual(RawValue.FromInteger(1), RawValue.FromBoolean(true));
            Assert.Throws<InvalidOperationException>(() => RawValue.FromInteger(1).Text);
        }
    }
}
