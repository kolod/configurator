using System;
using System.Collections.Generic;
using Configurator.Core.Communication.Oven;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Interfaces
{
    /// <summary>A named parameter in one channel of a device. Names that the protocol cannot tell from one another are equal.</summary>
    public sealed class OvenAddress : DeviceAddress, IEquatable<OvenAddress>
    {
        internal const string Family = "oven";
        internal const int MaxIndex = 255;

        private OvenAddress(string name, ushort code, int index)
        {
            Name = name;
            Code = code;
            Index = index;
        }

        public string Name { get; }

        /// <summary>What is sent for the name.</summary>
        internal ushort Code { get; }

        /// <summary>The channel, which is added to the address of the device.</summary>
        public int Index { get; }

        internal static OvenAddress Read(TextNode node, NodeFields owner)
        {
            var fields = NodeFields.Open(node, owner.Problems, owner.Subject, Family);
            if (fields == null)
                return null;
            var name = fields.Text("name", true);
            var index = fields.Has("index") ? fields.Integer("index", 0, MaxIndex) : 0;
            fields.ReportUnknown();
            var code = name == null ? null : OvenFrame.GetCode(name);
            // The device answers with this name when it refuses something.
            if (name != null && (code == null || code == OvenFrame.ErrorCode))
            {
                fields.OutOfRange(fields.ValueNode("name"), "name", name, "1 … 4 × (A … Z, 0 … 9, -, _, /) + \".\", ≠ n.Err");
                return null;
            }

            return code == null || index == null ? null : new OvenAddress(name, code.Value, index.Value);
        }

        internal OvenAddress Move(int offset) => new OvenAddress(Name, Code, Index + offset);

        /// <summary>The form of the other types is not known well enough to write them.</summary>
        internal static bool CanWrite(DataType type) =>
            type == DataType.Bool || type == DataType.UInt8 || type == DataType.UInt16 || type == DataType.Decimal;

        internal static void Check(DataType type, int length, Access access, Action<ProblemCode, object[]> report)
        {
            var typeText = "type: " + type.ToString().ToLowerInvariant();
            if (type == DataType.Float32 || type == DataType.Text)
            {
                if (access != Access.Read)
                    report(ProblemCode.FieldConflict, new object[] { "access: write", Family + ", " + typeText });
            }
            else if (!CanWrite(type))
            {
                report(ProblemCode.FieldConflict, new object[] { typeText, Family });
            }

            if (type == DataType.Text && length > OvenFrame.MaxData)
                report(ProblemCode.OutOfRange, new object[] { "length", length.ToString(), "1 … " + OvenFrame.MaxData });
        }

        internal override IEnumerable<DevicePlace> GetPlaces(DataType type, int length) => new[] { new DevicePlace(Code + " " + Index, 1) };

        public bool Equals(OvenAddress other) => other != null && Code == other.Code && Index == other.Index;
        public override bool Equals(object obj) => Equals(obj as OvenAddress);
        public override int GetHashCode() => Code * 397 ^ Index;
        public override string ToString() => $"{Name} [{Index}]";
    }
}
