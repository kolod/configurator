using System.Globalization;
using Configurator.Core.Text;

namespace Configurator.Core.Descriptions
{
    /// <summary>A constant, or a reference to the item that holds the number (limits, scale, decimals).</summary>
    public sealed class NumberOrReference
    {
        internal NumberOrReference(decimal constant, SourcePosition position = default(SourcePosition))
        {
            Constant = constant;
            Position = position;
        }

        private NumberOrReference(ItemReference reference, SourcePosition position)
        {
            Reference = reference;
            Position = position;
        }

        public decimal? Constant { get; }
        public ItemReference Reference { get; }
        internal SourcePosition Position { get; }

        public override string ToString() =>
            Constant?.ToString(CultureInfo.InvariantCulture) ?? Reference.ToString();

        internal static NumberOrReference Read(NodeFields fields, string name, decimal min, decimal max,
            bool integer = false)
        {
            var node = fields.ValueNode(name);
            if (node == null)
                return null;
            if (node.Kind == NodeKind.Mapping)
            {
                var inner = NodeFields.Open(node, fields.Problems, fields.Subject, name);
                var reference = ItemReference.Read(inner, "parameter", true);
                inner.ReportUnknown();
                return reference == null ? null : new NumberOrReference(reference, new SourcePosition(node));
            }

            var number = integer
                ? fields.ReadInteger(node, name, (long)min, (long)max)
                : fields.ReadNumber(node, name, min, max);
            return number == null ? null : new NumberOrReference(number.Value, new SourcePosition(node));
        }
    }
}
