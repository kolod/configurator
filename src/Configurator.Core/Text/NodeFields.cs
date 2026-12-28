using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;

namespace Configurator.Core.Text
{
    /// <summary>
    /// Reads the fields of one mapping. Every method reports its problem and returns null (or the default), so
    /// that reading continues. A present but wrong field counts as present: see <see cref="Has"/>.
    /// </summary>
    internal sealed class NodeFields
    {
        private static readonly Regex Decimal = new Regex(@"^[-+]?[0-9]+(\.[0-9]+)?$", RegexOptions.CultureInvariant);
        private static readonly Regex Hexadecimal = new Regex("^0x[0-9A-Fa-f]{1,8}$", RegexOptions.CultureInvariant);

        private readonly Dictionary<string, KeyValuePair<TextNode, TextNode>> _entries;
        private readonly HashSet<string> _known = new HashSet<string>(StringComparer.Ordinal);

        private NodeFields(TextNode node, ProblemList problems, string subject)
        {
            Node = node;
            Problems = problems;
            Subject = subject;
            _entries = node.Entries.ToDictionary(e => e.Key.Value, StringComparer.Ordinal);
        }

        public TextNode Node { get; }
        public ProblemList Problems { get; }

        /// <summary>The item or section named in problems; readers set it when the item number is known.</summary>
        public string Subject { get; set; }

        /// <summary>Null, with a problem, when the node is not a mapping.</summary>
        public static NodeFields Open(TextNode node, ProblemList problems, string subject, string field = null)
        {
            if (node.Kind == NodeKind.Mapping)
                return new NodeFields(node, problems, subject);
            if (node.Kind != NodeKind.Broken)
                problems.Add(Severity.Error, ProblemCode.WrongType, node.Line, node.Column, subject,
                    field ?? subject ?? "?", Term.Mapping);
            return null;
        }

        /// <summary>For values that are read later than the mapping they stand in.</summary>
        public static NodeFields ForReporting(ProblemList problems, string subject) =>
            new NodeFields(new TextNode(NodeKind.Mapping, 1, 1), problems, subject);

        public bool Has(string name) => _entries.ContainsKey(name);

        public TextNode NameNode(string name) => _entries[name].Key;

        /// <summary>The value node; null when absent, empty (reported) or already reported.</summary>
        public TextNode ValueNode(string name, bool required = false)
        {
            _known.Add(name);
            if (!_entries.TryGetValue(name, out var entry))
            {
                if (required)
                    Report(ProblemCode.MissingField, Node, name);
                return null;
            }

            if (entry.Value.IsEmpty)
            {
                Report(ProblemCode.MissingField, entry.Key, name);
                return null;
            }

            return entry.Value.Kind == NodeKind.Broken ? null : entry.Value;
        }

        public NodeFields Mapping(string name, bool required = false)
        {
            var node = ValueNode(name, required);
            return node == null ? null : Open(node, Problems, Subject, name);
        }

        /// <summary>The usable elements of a list; empty when absent or wrong.</summary>
        public IReadOnlyList<TextNode> List(string name, bool required = false)
        {
            var node = ValueNode(name, required);
            if (node == null)
                return Array.Empty<TextNode>();
            if (node.Kind != NodeKind.Sequence)
            {
                WrongType(node, name, Term.List);
                return Array.Empty<TextNode>();
            }

            if (required && node.Items.Count == 0)
                Report(ProblemCode.MissingField, node, name);
            return node.Items.Where(i => i.Kind != NodeKind.Broken).ToList();
        }

        public string Text(string name, bool required = false)
        {
            var node = ValueNode(name, required);
            return node == null ? null : ScalarText(node, name);
        }

        public LocalizedText Localized(string name, bool required = false)
        {
            var node = ValueNode(name, required);
            return node == null ? null : ReadLocalized(node, name);
        }

        public decimal? Number(string name, decimal min, decimal max, bool required = false)
        {
            var node = ValueNode(name, required);
            return node == null ? null : ReadNumber(node, name, min, max);
        }

        public int? Integer(string name, int min, int max, bool required = false)
        {
            var node = ValueNode(name, required);
            return node == null ? null : (int?)ReadInteger(node, name, min, max);
        }

        public bool? Boolean(string name, bool required = false)
        {
            var node = ValueNode(name, required);
            if (node == null)
                return null;
            var value = TryBoolean(node);
            if (value == null)
                WrongType(node, name, Term.Boolean);
            return value;
        }

        /// <summary>One of the given words.</summary>
        public T? Choice<T>(string name, IReadOnlyDictionary<string, T> choices, bool required = false) where T : struct
        {
            var node = ValueNode(name, required);
            return node == null ? null : ReadChoice(node, name, choices);
        }

        public T? ReadChoice<T>(TextNode node, string name, IReadOnlyDictionary<string, T> choices) where T : struct
        {
            var text = ScalarText(node, name);
            if (text == null)
                return null;
            if (choices.TryGetValue(text, out var value))
                return value;
            OutOfRange(node, name, text, string.Join(", ", choices.Keys));
            return null;
        }

        public string ScalarText(TextNode node, string name)
        {
            if (node.Kind == NodeKind.Scalar)
                return node.Value;
            WrongType(node, name, Term.Text);
            return null;
        }

        public decimal? ReadNumber(TextNode node, string name, decimal min, decimal max)
        {
            var value = TryNumber(node);
            if (value == null)
            {
                WrongType(node, name, Term.Number);
                return null;
            }

            return CheckRange(node, name, value.Value, min, max);
        }

        public long? ReadInteger(TextNode node, string name, long min, long max)
        {
            var value = TryNumber(node);
            if (value == null || value != decimal.Truncate(value.Value))
            {
                WrongType(node, name, Term.Integer);
                return null;
            }

            return (long?)CheckRange(node, name, value.Value, min, max);
        }

        private decimal? CheckRange(TextNode node, string name, decimal value, decimal min, decimal max)
        {
            if (value >= min && value <= max)
                return value;
            OutOfRange(node, name, node.Value, Invariant(min) + " … " + Invariant(max));
            return null;
        }

        /// <summary>A plain decimal or hexadecimal number; quoted text is never a number.</summary>
        public static decimal? TryNumber(TextNode node)
        {
            if (node.Kind != NodeKind.Scalar || node.IsQuoted)
                return null;
            if (Hexadecimal.IsMatch(node.Value))
                return uint.Parse(node.Value.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            return Decimal.IsMatch(node.Value) && decimal.TryParse(node.Value,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                out var value)
                ? value
                : (decimal?)null;
        }

        public static bool? TryBoolean(TextNode node)
        {
            if (node.Kind != NodeKind.Scalar || node.IsQuoted)
                return null;
            return node.Value == "true" ? true : node.Value == "false" ? false : (bool?)null;
        }

        public LocalizedText ReadLocalized(TextNode node, string name) =>
            LocalizedTextReader.Read(node, name, Problems, Subject);

        /// <summary>Must be called after all fields are read.</summary>
        public void ReportUnknown(Severity severity = Severity.Error)
        {
            foreach (var entry in _entries.Where(e => !_known.Contains(e.Key)))
                Report(ProblemCode.UnknownField, entry.Value.Key, severity, entry.Key);
        }

        public void WrongType(TextNode node, string name, Term expected)
        {
            if (node.Kind != NodeKind.Broken)
                Report(ProblemCode.WrongType, node, name, expected);
        }

        public void OutOfRange(TextNode node, string name, string value, string allowed) =>
            Report(ProblemCode.OutOfRange, node, name, value, allowed);

        public void Report(ProblemCode code, TextNode node, params object[] arguments) =>
            Report(code, node, Severity.Error, arguments);

        private void Report(ProblemCode code, TextNode node, Severity severity, params object[] arguments) =>
            Problems.Add(severity, code, node.Line, node.Column, Subject, arguments);

        private static string Invariant(decimal value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
