using Configurator.Core.Text;

namespace Configurator.Core.Descriptions
{
    /// <summary>Where a part of the description stands in its file; used for problems found later.</summary>
    internal struct SourcePosition
    {
        public SourcePosition(TextNode node)
        {
            Line = node.Line;
            Column = node.Column;
        }

        public int Line { get; }
        public int Column { get; }
    }
}
