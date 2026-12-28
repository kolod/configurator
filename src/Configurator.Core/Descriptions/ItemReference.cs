using Configurator.Core.Problems;
using Configurator.Core.Text;

namespace Configurator.Core.Descriptions
{
    /// <summary>A reference to an item by its number.</summary>
    public sealed class ItemReference
    {
        private ItemReference(ItemKey key, SourcePosition position)
        {
            Key = key;
            Position = position;
        }

        public ItemKey Key { get; }
        internal SourcePosition Position { get; }

        public override string ToString() => Key.ToString();

        /// <summary>Reads the reference itself; its existence is checked by <see cref="ReferenceChecker"/>.</summary>
        internal static ItemReference Read(TextNode node, string name, NodeFields fields)
        {
            var text = fields.ScalarText(node, name);
            if (text == null)
                return null;
            if (ItemKey.TryParse(text, out var key))
                return new ItemReference(key, new SourcePosition(node));
            fields.OutOfRange(node, name, text, "P00.01, P00.01[1]");
            return null;
        }

        internal static ItemReference Read(NodeFields fields, string name, bool required = false)
        {
            var node = fields.ValueNode(name, required);
            return node == null ? null : Read(node, name, fields);
        }
    }
}
