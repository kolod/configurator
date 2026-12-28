using System.Collections.Generic;

namespace Configurator.Core.Text
{
    internal enum NodeKind
    {
        Scalar,
        Sequence,
        Mapping,

        /// <summary>A place whose problem is already reported; readers skip it silently.</summary>
        Broken
    }

    /// <summary>A node of a YAML or JSON file with its position. Scalars keep their original text.</summary>
    internal sealed class TextNode
    {
        public TextNode(NodeKind kind, int line, int column, string value = null, bool isQuoted = false,
            bool isFlow = false, bool isDoubleQuoted = false)
        {
            Kind = kind;
            Line = line;
            Column = column;
            Value = value;
            IsQuoted = isQuoted;
            IsFlow = isFlow;
            IsDoubleQuoted = isDoubleQuoted;
        }

        public NodeKind Kind { get; }
        public int Line { get; }
        public int Column { get; }
        public string Value { get; }
        public bool IsQuoted { get; }
        public bool IsFlow { get; }

        /// <summary>The only quotes that JSON has.</summary>
        public bool IsDoubleQuoted { get; }

        public List<TextNode> Items { get; } = new List<TextNode>();
        public List<KeyValuePair<TextNode, TextNode>> Entries { get; } = new List<KeyValuePair<TextNode, TextNode>>();

        /// <summary>True for "key:" without a value.</summary>
        public bool IsEmpty => Kind == NodeKind.Scalar && !IsQuoted && Value.Length == 0;
    }
}
