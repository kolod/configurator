using System.Linq;
using System.Text.RegularExpressions;
using Configurator.Core.Problems;

namespace Configurator.Core.Text
{
    /// <summary>
    /// Reads JSON with the YAML parser and refuses what is YAML but not JSON (research R-2). Comments and
    /// trailing commas are tolerated.
    /// </summary>
    internal static class JsonNodeReader
    {
        private static readonly Regex Literal = new Regex(
            @"\A(?:true|false|null|-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][-+]?[0-9]+)?)\z", RegexOptions.CultureInvariant);

        /// <summary>The root node, or null when the file cannot be used at all.</summary>
        public static TextNode Read(byte[] content, ProblemList problems)
        {
            var root = YamlNodeReader.Read(content, problems);
            return root != null && Check(root, problems) ? root : null;
        }

        /// <summary>A plain <c>null</c>.</summary>
        public static bool IsNull(TextNode node) =>
            node.Kind == NodeKind.Scalar && !node.IsQuoted && node.Value == "null";

        /// <summary>The mapping without fields that are null, which means the same as an absent field.</summary>
        public static TextNode WithoutNulls(TextNode node)
        {
            var result = new TextNode(node.Kind, node.Line, node.Column, node.Value, node.IsQuoted, node.IsFlow);
            result.Items.AddRange(node.Items);
            result.Entries.AddRange(node.Entries.Where(e => !IsNull(e.Value)));
            return result;
        }

        /// <summary>The nesting is limited by the YAML reader. Stops at the first mistake, like any syntax error.</summary>
        private static bool Check(TextNode node, ProblemList problems)
        {
            switch (node.Kind)
            {
                case NodeKind.Broken:
                    return true;
                case NodeKind.Scalar:
                    return node.IsDoubleQuoted || (!node.IsQuoted && Literal.IsMatch(node.Value)) || Fail(node, problems);
                default:
                    return node.IsFlow
                        ? node.Items.All(i => Check(i, problems)) &&
                          node.Entries.All(e => (e.Key.IsDoubleQuoted || Fail(e.Key, problems)) && Check(e.Value, problems))
                        : Fail(node, problems);
            }
        }

        private static bool Fail(TextNode node, ProblemList problems)
        {
            problems.Add(Severity.Error, ProblemCode.Syntax, node.Line, node.Column, null, Term.InvalidSyntax);
            return false;
        }
    }
}
