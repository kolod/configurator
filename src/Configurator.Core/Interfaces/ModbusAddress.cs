using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Interfaces
{
    public enum ModbusArea { Holding, Input, Coil, Discrete }

    /// <summary>A register or bit, zero-based as sent in the request.</summary>
    public sealed class ModbusAddress : DeviceAddress, IEquatable<ModbusAddress>
    {
        internal const string Family = "modbus";

        private static readonly Dictionary<string, ModbusArea> Areas = new Dictionary<string, ModbusArea>
        {
            ["holding"] = ModbusArea.Holding,
            ["input"] = ModbusArea.Input,
            ["coil"] = ModbusArea.Coil,
            ["discrete"] = ModbusArea.Discrete
        };

        private static readonly Dictionary<string, bool> Bytes = new Dictionary<string, bool>
        {
            ["low"] = false,
            ["high"] = true
        };

        private readonly bool _hasByte;

        public ModbusAddress(ModbusArea area, int register, int? bit, bool isHighByte)
            : this(area, register, bit, isHighByte, isHighByte)
        {
        }

        private ModbusAddress(ModbusArea area, int register, int? bit, bool isHighByte, bool hasByte)
        {
            Area = area;
            Register = register;
            Bit = bit;
            IsHighByte = isHighByte;
            _hasByte = hasByte;
        }

        public ModbusArea Area { get; }
        public int Register { get; }

        /// <summary>The bit of a register that holds a boolean.</summary>
        public int? Bit { get; }

        /// <summary>An 8-bit value is in the high byte of the register.</summary>
        public bool IsHighByte { get; }

        internal static ModbusAddress Read(TextNode node, NodeFields owner)
        {
            var fields = NodeFields.Open(node, owner.Problems, owner.Subject, Family);
            if (fields == null)
                return null;
            var area = fields.Choice("area", Areas, true);
            var register = fields.Integer("register", 0, 65535, true);
            var bit = fields.Integer("bit", 0, 15);
            var high = fields.Choice("byte", Bytes);
            fields.ReportUnknown();
            if (area == null || register == null || (bit == null && fields.Has("bit")) ||
                (high == null && fields.Has("byte")))
                return null;
            return new ModbusAddress(area.Value, register.Value, bit, high == true, high != null);
        }

        internal ModbusAddress Move(int offset) => new ModbusAddress(Area, Register + offset, Bit, IsHighByte, _hasByte);

        internal void Check(DataType type, int length, Access access, Action<ProblemCode, object[]> report)
        {
            void Conflict(string first, string second) => report(ProblemCode.FieldConflict, new object[] { first, second });

            var areaText = "area: " + Area.ToString().ToLowerInvariant();
            var typeText = "type: " + type.ToString().ToLowerInvariant();
            if (type == DataType.Decimal)
            {
                Conflict(Family, typeText);
                return;
            }

            var isBitArea = Area == ModbusArea.Coil || Area == ModbusArea.Discrete;
            if (isBitArea && type != DataType.Bool)
                Conflict(areaText, typeText);
            else if (Bit != null && (isBitArea || type != DataType.Bool))
                Conflict("bit", isBitArea ? areaText : typeText);
            else if (!isBitArea && type == DataType.Bool && Bit == null)
                report(ProblemCode.MissingField, new object[] { "bit" });

            if (_hasByte && (type == DataType.Bool || type == DataType.Text || type.BitCount() != 8))
                Conflict("byte", typeText);
            if ((Area == ModbusArea.Input || Area == ModbusArea.Discrete) && access != Access.Read)
                Conflict(areaText, "access: write");

            var count = isBitArea ? 1 : CountRegisters(type, length);
            if (Register + count - 1 > 65535)
                report(ProblemCode.OutOfRange, new object[] { "register", Register.ToString(), "0 … " + (65536 - count) });
        }

        internal static int CountRegisters(DataType type, int length) =>
            type == DataType.Text ? (length + 1) / 2 : (type.BitCount() + 15) / 16;

        internal override IEnumerable<DevicePlace> GetPlaces(DataType type, int length)
        {
            var isBitArea = Area == ModbusArea.Coil || Area == ModbusArea.Discrete;
            var mask = isBitArea ? 1 : Bit != null ? 1 << Bit.Value : !_hasByte ? 0xFFFF : IsHighByte ? 0xFF00 : 0xFF;
            return Enumerable.Range(Register, isBitArea ? 1 : CountRegisters(type, length)).Select(r => new DevicePlace(Area + " " + r, mask));
        }

        public bool Equals(ModbusAddress other) =>
            other != null && Area == other.Area && Register == other.Register && Bit == other.Bit &&
            IsHighByte == other.IsHighByte;

        public override bool Equals(object obj) => Equals(obj as ModbusAddress);

        public override int GetHashCode() =>
            ((((int)Area * 397) ^ Register) * 397) ^ ((Bit ?? 16) * 2) ^ (IsHighByte ? 1 : 0);

        public override string ToString() =>
            $"{Area.ToString().ToLowerInvariant()} {Register}" + (Bit == null ? "" : "." + Bit) + (IsHighByte ? " high" : "");
    }
}
