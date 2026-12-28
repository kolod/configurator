using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Problems;
using Configurator.Core.Text;

namespace Configurator.Core.Descriptions
{
    internal static class ConditionReader
    {
        private static readonly Dictionary<string, ComparisonOperator> Operators = new Dictionary<string, ComparisonOperator>
        {
            ["equals"] = ComparisonOperator.Equals,
            ["notEquals"] = ComparisonOperator.NotEquals,
            ["less"] = ComparisonOperator.Less,
            ["lessOrEqual"] = ComparisonOperator.LessOrEqual,
            ["greater"] = ComparisonOperator.Greater,
            ["greaterOrEqual"] = ComparisonOperator.GreaterOrEqual,
            ["in"] = ComparisonOperator.In
        };

        private static readonly string[] Forms = { "parameter", "all", "any", "not" };

        public static Condition Read(NodeFields owner, string name, bool required = false)
        {
            var node = owner.ValueNode(name, required);
            return node == null ? null : Read(node, name, owner);
        }

        /// <summary>Null when the condition has a problem. The nesting is limited by the YAML reader.</summary>
        public static Condition Read(TextNode node, string name, NodeFields owner)
        {
            if (node.Kind == NodeKind.Broken)
                return null;
            var position = new SourcePosition(node);
            if (node.Kind == NodeKind.Scalar)
                return new NamedCondition(node.Value, position);
            if (node.Kind == NodeKind.Sequence)
            {
                owner.WrongType(node, name, Term.Condition);
                return null;
            }

            var fields = NodeFields.Open(node, owner.Problems, owner.Subject, name);
            var text = fields.Localized("text");
            var forms = Forms.Where(fields.Has).ToList();
            Condition result = null;
            if (forms.Count == 0)
                fields.Report(ProblemCode.MissingField, node, "parameter");
            else if (forms.Count > 1)
                fields.Report(ProblemCode.FieldConflict, fields.NameNode(forms[1]), forms[1], forms[0]);
            else
                result = ReadForm(forms[0], fields, text, position);
            foreach (var form in forms)
                fields.ValueNode(form);
            fields.ReportUnknown();
            return result;
        }

        private static Condition ReadForm(string form, NodeFields fields, LocalizedText text, SourcePosition position)
        {
            switch (form)
            {
                case "parameter":
                    return ReadComparison(fields, text, position);
                case "not":
                    var inner = Read(fields, "not");
                    return inner == null ? null : new NotCondition(inner, text, position);
                default:
                    var nodes = fields.List(form, true);
                    var parts = nodes.Select(n => Read(n, form, fields)).ToList();
                    return parts.Count == 0 || parts.Contains(null)
                        ? null
                        : new GroupCondition(form == "all", parts, text, position);
            }
        }

        private static Condition ReadComparison(NodeFields fields, LocalizedText text, SourcePosition position)
        {
            var item = ItemReference.Read(fields, "parameter");
            var bit = fields.Integer("bit", 0, 31);
            var names = fields.Node.Entries.Select(e => e.Key.Value).Where(Operators.ContainsKey).ToList();
            if (names.Count == 0)
            {
                fields.Report(ProblemCode.MissingField, fields.Node, "equals");
                return null;
            }

            foreach (var other in names.Skip(1))
            {
                fields.ValueNode(other);
                fields.Report(ProblemCode.FieldConflict, fields.NameNode(other), other, names[0]);
            }

            var name = names[0];
            var constants = new List<ScalarConstant>();
            if (name == "in")
            {
                constants.AddRange(fields.List(name, true).Select(n => ScalarConstant.Read(n, name, fields)));
            }
            else
            {
                var node = fields.ValueNode(name);
                if (node != null)
                    constants.Add(ScalarConstant.Read(node, name, fields));
            }

            if (item == null || names.Count > 1 || constants.Count == 0 || constants.Contains(null) ||
                (bit == null && fields.Has("bit")))
                return null;
            return new ComparisonCondition(item, bit, Operators[name], constants, text, position);
        }
    }
}
