using Configurator.Core.Text;

namespace Configurator.Core.Descriptions
{
    /// <summary>
    /// A constant whose type depends on the item it is compared with or assigned to. The text is always
    /// present; a number or a boolean only when the file has it unquoted.
    /// </summary>
    public sealed class ScalarConstant
    {
        internal ScalarConstant(TextNode node)
        {
            Text = node.Value;
            Number = NodeFields.TryNumber(node);
            Boolean = NodeFields.TryBoolean(node);
            Position = new SourcePosition(node);
        }

        public string Text { get; }
        public decimal? Number { get; }
        public bool? Boolean { get; }
        internal SourcePosition Position { get; }

        public override string ToString() => Text;

        internal static ScalarConstant Read(TextNode node, string name, NodeFields fields) =>
            fields.ScalarText(node, name) == null ? null : new ScalarConstant(node);
    }
}
