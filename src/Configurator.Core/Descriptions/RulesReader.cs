using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Problems;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Descriptions
{
    /// <summary>Reads "conditions", "state", "identification" and "restore".</summary>
    internal static class RulesReader
    {
        public static void ReadConditions(NodeFields root, DescriptionContext context)
        {
            var conditions = root.Mapping("conditions");
            if (conditions != null)
            {
                foreach (var entry in conditions.Node.Entries)
                {
                    var name = entry.Key.Value;
                    conditions.Subject = "conditions." + name;
                    var condition = ConditionReader.Read(conditions, name);
                    if (name == NamedCondition.Running)
                        conditions.Report(ProblemCode.Duplicate, entry.Key, name);
                    else
                        context.Conditions.Add(new KeyValuePair<string, Condition>(name, condition));
                }
            }

            var state = root.Mapping("state");
            if (state == null)
                return;
            state.Subject = "state";
            context.HasRunning = state.Has(NamedCondition.Running);
            context.Running = ConditionReader.Read(state, NamedCondition.Running, true);
            state.ReportUnknown();
        }

        public static void ReadIdentification(NodeFields root, DescriptionContext context)
        {
            var node = root.ValueNode("identification", true);
            if (node == null || (node.Kind == NodeKind.Scalar && node.Value == "none"))
                return;
            var fields = NodeFields.Open(node, context.Problems, "identification");
            if (fields == null)
                return;

            var match = new List<ComparisonCondition>();
            foreach (var part in fields.List("match"))
            {
                var condition = ConditionReader.Read(part, "match", fields);
                if (condition is ComparisonCondition comparison)
                    match.Add(comparison);
                else if (condition != null)
                    fields.WrongType(part, "match", Term.Condition);
            }

            if (!fields.Has("match") && !fields.Has("probe"))
                fields.Report(ProblemCode.MissingField, node, "match");
            context.Identification = new Identification(match, ItemReference.Read(fields, "probe"),
                ItemReference.Read(fields, "model"), ItemReference.Read(fields, "firmware"),
                ItemReference.Read(fields, "serial"));
            fields.ReportUnknown();
        }

        public static void ReadRestore(NodeFields root, DescriptionContext context)
        {
            var fields = root.Mapping("restore");
            if (fields == null)
                return;
            fields.Subject = "restore";
            var unlock = ReadSteps(fields, "unlock", context);
            var commit = ReadSteps(fields, "commit", context);
            context.Restore = new RestoreRules(unlock, commit, fields.Boolean("restart") ?? false);
            fields.ReportUnknown();
        }

        private static IReadOnlyList<WriteStep> ReadSteps(NodeFields owner, string name, DescriptionContext context) =>
            owner.List(name).Select(n => ReadStep(n, name, context)).Where(s => s != null).ToList();

        private static WriteStep ReadStep(TextNode node, string name, DescriptionContext context)
        {
            var fields = NodeFields.Open(node, context.Problems, "restore." + name, name);
            if (fields == null)
                return null;

            var item = ItemReference.Read(fields, "parameter");
            var hasAddress = fields.Has("address");
            if (hasAddress && fields.Has("parameter"))
                fields.Report(ProblemCode.FieldConflict, fields.NameNode("address"), "address", "parameter");
            else if (!hasAddress && !fields.Has("parameter"))
                fields.Report(ProblemCode.MissingField, node, "parameter");
            var address = context.ReadAddress(fields);
            DataType? type = null;
            var length = 0;
            if (hasAddress)
            {
                type = fields.Choice("type", DataTypes.Names, true);
                length = fields.Integer("length", 1, 250, type == DataType.Text) ?? 0;
                context.CheckAddress(address, type, length, Access.Write, fields.Subject);
            }

            var ask = ReadAsk(fields, name);
            var valueNode = fields.Has("ask") && name == "unlock" ? null : fields.ValueNode("value", true);
            var pause = fields.Integer("pauseAfterMs", 0, 600000) ?? 0;
            fields.ReportUnknown();

            RawValue value = null;
            if (valueNode != null && type != null)
            {
                value = ReadRaw(valueNode, "value", type.Value, length, fields);
                valueNode = null;
            }

            return new WriteStep(item, address, type, length, context.ByteOrder, value, ask, pause, valueNode);
        }

        /// <summary>
        /// Unlocking asks the user, or has a code that the manufacturer publishes. A password must not get into
        /// the description unnoticed (constitution, Principle II).
        /// </summary>
        private static LocalizedText ReadAsk(NodeFields fields, string name)
        {
            if (name != "unlock")
                return null;
            var ask = fields.Localized("ask");
            if (fields.Has("ask"))
            {
                foreach (var other in new[] { "value", "publicCode" }.Where(fields.Has))
                {
                    fields.ValueNode(other);
                    if (other == "value")
                        fields.Report(ProblemCode.FieldConflict, fields.NameNode(other), other, "ask");
                }
            }
            else if (fields.Has("value"))
            {
                var isPublic = fields.Boolean("publicCode", true);
                if (isPublic == false)
                    fields.Report(ProblemCode.MissingField, fields.NameNode("publicCode"), "publicCode: true");
            }

            return ask;
        }

        /// <summary>A raw value of the given type, or null with a problem.</summary>
        public static RawValue ReadRaw(TextNode node, string name, DataType type, int length, NodeFields fields)
        {
            if (type == DataType.Bool)
            {
                var flag = NodeFields.TryBoolean(node);
                if (flag == null)
                    fields.WrongType(node, name, Term.Boolean);
                return flag == null ? null : RawValue.FromBoolean(flag.Value);
            }

            if (type == DataType.Text)
            {
                var text = fields.ScalarText(node, name);
                if (text == null)
                    return null;
                var value = RawValue.FromText(text);
                if (value.Fits(type, length))
                    return value;
                fields.OutOfRange(node, name, text, "≤ " + length);
                return null;
            }

            if (type == DataType.Float32)
            {
                var number = fields.ReadNumber(node, name, decimal.MinValue, decimal.MaxValue);
                return number == null ? null : RawValue.FromFloat((float)number.Value);
            }

            if (type == DataType.Decimal)
            {
                var number = fields.ReadNumber(node, name, -RawValue.MaxMantissa, RawValue.MaxMantissa);
                var value = number == null ? null : RawValue.FromDecimal(number.Value);
                if (number != null && value == null)
                    fields.OutOfRange(node, name, node.Value, "≤ " + RawValue.MaxMantissa);
                return value;
            }

            var integer = fields.ReadInteger(node, name, type.MinValue(), type.MaxValue());
            return integer == null ? null : RawValue.FromInteger(integer.Value);
        }
    }
}
