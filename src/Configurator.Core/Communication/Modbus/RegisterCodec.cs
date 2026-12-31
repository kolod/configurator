using System;
using System.Collections.Generic;
using System.Text;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Values;

namespace Configurator.Core.Communication.Modbus
{
    /// <summary>
    /// Conversion between registers and raw values ("Item access" in data-model.md). The byte order
    /// applies to values of whole registers and to texts; a single bit and a half of a register are found in the
    /// register as it was sent. A coil counts as a register with 0 or 1.
    /// </summary>
    internal static class RegisterCodec
    {
        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static int CountRegisters(Representation representation) =>
            ModbusAddress.CountRegisters(representation.Type, representation.Length);

        /// <summary>Function 06 changes one whole register, so the item must be exactly that.</summary>
        public static bool CanWrite(ModbusAddress address, DataType type) =>
            address != null && address.Area == ModbusArea.Holding &&
            (type == DataType.Int16 || type == DataType.UInt16 || type == DataType.Bits16);

        public static RawValue Decode(IReadOnlyList<ushort> registers, int offset, ModbusAddress address, Representation representation)
        {
            var type = representation.Type;
            var first = registers[offset];
            if (type == DataType.Text)
                return DecodeText(registers, offset, representation);
            if (type == DataType.Bool)
                return RawValue.FromBoolean(((first >> address.Bit.GetValueOrDefault()) & 1) != 0);
            if (type.BitCount() == 8)
            {
                var part = (byte)(address.IsHighByte ? first >> 8 : first);
                return RawValue.FromInteger(type == DataType.Int8 ? (sbyte)part : (long)part);
            }

            if (type.BitCount() == 16)
            {
                var word = Swap(first, representation.ByteOrder);
                return RawValue.FromInteger(type == DataType.Int16 ? (short)word : (long)word);
            }

            var isHighFirst = representation.WordOrder == ByteOrder.Big;
            var high = Swap(registers[offset + (isHighFirst ? 0 : 1)], representation.ByteOrder);
            var low = Swap(registers[offset + (isHighFirst ? 1 : 0)], representation.ByteOrder);
            var bits = ((uint)high << 16) | low;
            return type == DataType.Float32 ? RawValue.FromFloatBits(bits) :
                RawValue.FromInteger(type == DataType.Int32 ? (int)bits : (long)bits);
        }

        /// <summary>The register for a value of an item for which <see cref="CanWrite"/> is true.</summary>
        public static ushort Encode(RawValue value, DataType type, ByteOrder byteOrder)
        {
            if (type == DataType.Text || type.BitCount() != 16 || !value.Fits(type, 0))
                throw new ArgumentException("The value does not fit one register.", nameof(value));
            return Swap(unchecked((ushort)value.Integer), byteOrder);
        }

        private static RawValue DecodeText(IReadOnlyList<ushort> registers, int offset, Representation representation)
        {
            var bytes = new byte[representation.Length];
            for (var i = 0; i < bytes.Length; i++)
            {
                var word = Swap(registers[offset + i / 2], representation.ByteOrder);
                bytes[i] = (byte)(i % 2 == 0 ? word >> 8 : word);
            }

            var length = bytes.Length;
            while (length > 0 && bytes[length - 1] == 0)
                length--;
            try
            {
                return RawValue.FromText(StrictUtf8.GetString(bytes, 0, length));
            }
            catch (DecoderFallbackException)
            {
                return RawValue.FromBytes(bytes);
            }
        }

        private static ushort Swap(ushort word, ByteOrder order) =>
            order == ByteOrder.Big ? word : (ushort)((word << 8) | (word >> 8));
    }
}
