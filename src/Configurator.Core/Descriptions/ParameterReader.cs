using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Configurator.Core.Problems;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Descriptions
{
    /// <summary>Reads "parameters" and checks the fields of each item against each other.</summary>
    internal static class ParameterReader
    {
        private const decimal MaxScale = NumberLine.MaxFactor;

        private static readonly Dictionary<string, Access> AccessNames = new Dictionary<string, Access>
        {
            ["read"] = Access.Read,
            ["read-write"] = Access.ReadWrite,
            ["write"] = Access.Write
        };

        private static readonly Dictionary<string, ItemFlags> FlagNames = new Dictionary<string, ItemFlags>
        {
            ["dangerous"] = ItemFlags.Dangerous,
            ["communication"] = ItemFlags.Communication,
            ["device-specific"] = ItemFlags.DeviceSpecific,
            ["secret"] = ItemFlags.Secret,
            ["volatile"] = ItemFlags.Volatile
        };

        private static readonly string[] NumericFields = { "display", "min", "max", "step" };

        private static readonly string[] DisplayFields = { "multiplier", "divisor", "offset", "decimals", "scaleByDecimals" };

        public static void ReadAll(NodeFields root, DescriptionContext context)
        {
            foreach (var node in root.List("parameters", true))
            {
                var fields = NodeFields.Open(node, context.Problems, null, "parameters");
                if (fields != null)
                    ReadParameter(fields, context);
                if (context.IsItemLimitExceeded)
                    return;
            }
        }

        private static void ReadParameter(NodeFields fields, DescriptionContext context)
        {
            var number = fields.Text("id", true);
            fields.Subject = number;
            if (number != null && !ItemKey.IsValidNumber(number))
            {
                fields.OutOfRange(fields.ValueNode("id"), "id", number, "1 … 50, ≠ [ ]");
                number = null;
            }

            var groupId = fields.Text("group");
            Group group = null;
            if (groupId != null && !context.GroupsById.TryGetValue(groupId, out group))
                fields.Report(ProblemCode.UnknownReference, fields.ValueNode("group"), groupId, Term.Group);

            var isKept = number != null && context.ParameterNumbers.Add(number);
            if (number != null && !isKept)
                fields.Report(ProblemCode.Duplicate, fields.ValueNode("id"), number);

            var properties = ReadProperties(fields, context);
            var sub = fields.ValueNode("sub");
            fields.ReportUnknown();
            if (!properties.Has("name"))
                fields.Report(ProblemCode.MissingField, fields.Node, "name");
            var parameter = new Parameter(number, properties.Name, properties.Description, group) { IsContainer = fields.Has("sub") };
            if (parameter.IsContainer)
            {
                parameter.Items = SubparameterReader.ReadItems(sub, parameter, properties, fields, context);
            }
            else
            {
                if (!context.CountItem(fields.Node, number))
                    return;
                properties.ReadTypedFields();
                var representation = CheckItem(properties, fields, context);
                if (number != null)
                    parameter.Items = new[] { new Item(new ItemKey(number), parameter, properties, representation) };
            }

            if (!isKept)
                return;
            context.Parameters.Add(parameter);
            foreach (var item in parameter.Items)
                context.Items.Add(item.Key, item);
        }

        /// <summary>
        /// Reads the inheritable fields of one level, without requiring any of them. "special" and "default" follow
        /// in <see cref="ItemProperties.ReadTypedFields"/>.
        /// </summary>
        public static ItemProperties ReadProperties(NodeFields fields, DescriptionContext context)
        {
            var p = new ItemProperties();
            foreach (var entry in fields.Node.Entries)
                p.Names[entry.Key.Value] = entry.Key;

            p.Name = fields.Localized("name");
            p.Description = fields.Localized("description");
            p.Address = context.ReadAddress(fields);
            var errorsBefore = fields.Problems.ErrorCount;
            p.Type = fields.Choice("type", DataTypes.Names);
            p.Length = fields.Integer("length", 1, 250);
            p.Digits = fields.Integer("digits", 1, DecimalLine.MaxDigits);
            p.IsRepresentationBroken = fields.Problems.ErrorCount > errorsBefore;
            DescriptionReader.ReadEncoding(fields, out var byteOrder, out var wordOrder);
            p.ByteOrder = byteOrder;
            p.WordOrder = wordOrder;
            p.Access = fields.Choice("access", AccessNames);
            p.WriteIf = ReadCondition(fields, "writeIf");
            p.VisibleIf = ReadCondition(fields, "visibleIf");
            p.Unit = fields.Localized("unit");
            errorsBefore = fields.Problems.ErrorCount;
            p.Options = ReadOptions(fields, context);
            p.Bits = ReadBits(fields);
            if (fields.ValueNode("special") != null)
                p.SpecialField = new TypedField<OptionList>(fields.Problems, type => new OptionList(null,
                    DescriptionReader.ReadNamedValues(fields, "special", type == null || type == DataType.Float32)));
            p.Display = ReadDisplay(fields, p);
            p.Min = NumberOrReference.Read(fields, "min", decimal.MinValue, decimal.MaxValue);
            p.Max = NumberOrReference.Read(fields, "max", decimal.MinValue, decimal.MaxValue);
            p.Step = ReadStep(fields);
            if (fields.ValueNode("default") != null)
                p.DefaultField = new TypedField<DefaultValue>(fields.Problems, type => ReadDefault(fields, type));
            p.IsRepresentationBroken |= fields.Problems.ErrorCount > errorsBefore;
            p.Flags = ReadFlags(fields);
            p.Order = fields.Integer("order", -1000000, 1000000);
            p.PauseAfterMs = fields.Integer("pauseAfterMs", 0, 600000);
            return p;
        }

        /// <summary>The size is limited, because the condition is checked for each subparameter that inherits it.</summary>
        private static Condition ReadCondition(NodeFields fields, string name)
        {
            var condition = ConditionReader.Read(fields, name);
            if (condition == null || condition.SelfAndInner().Sum(p => 1 + ((p as ComparisonCondition)?.Constants.Count ?? 0)) <= ReadLimits.MaxConditionSize)
                return condition;
            fields.Report(ProblemCode.LimitExceeded, fields.ValueNode(name), Term.ConditionSize, ReadLimits.MaxConditionSize);
            return null;
        }

        private static OptionList ReadOptions(NodeFields fields, DescriptionContext context)
        {
            var node = fields.ValueNode("options");
            if (node == null)
                return null;
            if (node.Kind != NodeKind.Scalar)
                return new OptionList(null, DescriptionReader.ReadNamedValues(fields, "options", false));
            if (context.OptionLists.TryGetValue(node.Value, out var list))
                return list;
            fields.Report(ProblemCode.UnknownReference, node, node.Value, Term.OptionList);
            return null;
        }

        private static IReadOnlyDictionary<int, LocalizedText> ReadBits(NodeFields fields)
        {
            var bits = fields.Mapping("bits");
            if (bits == null)
                return null;
            var result = new Dictionary<int, LocalizedText>();
            foreach (var entry in bits.Node.Entries)
            {
                var number = bits.ReadInteger(entry.Key, "bits", 0, 31);
                var text = bits.Localized(entry.Key.Value);
                if (number == null)
                    continue;
                if (result.ContainsKey((int)number.Value))
                    bits.Report(ProblemCode.Duplicate, entry.Key, entry.Key.Value);
                else
                    result.Add((int)number.Value, text);
            }

            return result;
        }

        private static DisplayFormat ReadDisplay(NodeFields fields, ItemProperties p)
        {
            var display = fields.Mapping("display");
            if (display == null)
                return null;
            foreach (var entry in display.Node.Entries.Where(e => DisplayFields.Contains(e.Key.Value)))
                p.DisplayNames[entry.Key.Value] = entry.Key;
            var multiplier = ReadScale(display, "multiplier");
            var divisor = ReadScale(display, "divisor");
            var offset = display.Number("offset", -MaxScale, MaxScale) ?? 0;
            var decimals = NumberOrReference.Read(display, "decimals", 0, NumberLine.MaxDecimals, true);
            var byDecimals = display.Boolean("scaleByDecimals") ?? false;
            display.ReportUnknown();
            return new DisplayFormat(multiplier, divisor, offset, decimals, byDecimals);
        }

        private static NumberOrReference ReadScale(NodeFields display, string name)
        {
            var result = NumberOrReference.Read(display, name, -MaxScale, MaxScale);
            if (result?.Constant == null || NumberLine.IsFactor(result.Constant.Value))
                return result;
            display.OutOfRange(display.ValueNode(name), name, result.ToString(),
                "≥ " + NumberLine.MinFactor.ToString(CultureInfo.InvariantCulture) + ", ≤ -" +
                NumberLine.MinFactor.ToString(CultureInfo.InvariantCulture));
            return null;
        }

        private static decimal? ReadStep(NodeFields fields)
        {
            var step = fields.Number("step", decimal.MinValue, decimal.MaxValue);
            if (step == null || step > 0)
                return step;
            fields.OutOfRange(fields.ValueNode("step"), "step", fields.ValueNode("step").Value, "> 0");
            return null;
        }

        private static DefaultValue ReadDefault(NodeFields fields, DataType? type)
        {
            var node = fields.ValueNode("default");
            if (node == null)
                return null;
            var position = new SourcePosition(node);
            if (node.Kind != NodeKind.Mapping)
            {
                var constant = ScalarConstant.Read(node, "default", fields);
                return constant == null ? null : new DefaultValue(constant, null, position);
            }

            var inner = NodeFields.Open(node, fields.Problems, fields.Subject, "default");
            var special = inner.ValueNode("special", true);
            inner.ReportUnknown();
            if (special == null || type == null)
                return null;
            if (!type.Value.IsNumeric())
            {
                fields.Report(ProblemCode.InvalidDefault, special, special.Value ?? "special");
                return null;
            }

            var raw = RulesReader.ReadRaw(special, "special", type.Value, 0, inner);
            return raw == null ? null : new DefaultValue(null, raw, position);
        }

        private static ItemFlags? ReadFlags(NodeFields fields)
        {
            if (!fields.Has("flags"))
                return null;
            return fields.List("flags").Select(n => fields.ReadChoice(n, "flags", FlagNames) ?? ItemFlags.None)
                .Aggregate(ItemFlags.None, (all, flag) => all | flag);
        }

        /// <summary>Checks the effective properties of an item against each other.</summary>
        public static Representation CheckItem(ItemProperties p, NodeFields fields, DescriptionContext context)
        {
            foreach (var name in new[] { "address", "type", "access" }.Where(n => !p.Has(n)))
                fields.Report(ProblemCode.MissingField, fields.Node, name);

            void Conflict(string name, string other) =>
                fields.Report(ProblemCode.FieldConflict, p.Names[name], name, other);

            var kinds = new[] { "unit", "options", "bits" }.Where(p.Has).ToList();
            foreach (var kind in kinds.Skip(1))
                Conflict(kind, kinds[0]);
            if (p.Has("writeIf") && p.Access == Access.Read)
                Conflict("writeIf", "access: read");

            context.CheckAddress(p.Address, p.Type, p.Length ?? 0, p.Access, fields.Subject);
            if (p.Type != null)
            {
                var errorsBefore = context.Problems.ErrorCount;
                CheckType(p, p.Type.Value, fields, context);
                p.IsRepresentationBroken |= context.Problems.ErrorCount > errorsBefore;
            }

            return new Representation(p, p.Type, p.ByteOrder ?? context.ByteOrder, p.WordOrder ?? context.WordOrder);
        }

        private static void CheckType(ItemProperties p, DataType type, NodeFields fields, DescriptionContext context)
        {
            void Conflict(string name, string other) =>
                fields.Report(ProblemCode.FieldConflict, p.Names[name], name, other);

            var typeText = "type: " + DataTypes.Names.First(n => n.Value == type).Key;
            if (type == DataType.Text && !p.Has("length"))
                fields.Report(ProblemCode.MissingField, fields.Node, "length");
            if (type != DataType.Text && p.Has("length"))
                Conflict("length", typeText);
            if (type != DataType.Decimal && p.Has("digits"))
                Conflict("digits", typeText);
            if (type.IsBits() && !p.Has("bits"))
                fields.Report(ProblemCode.MissingField, fields.Node, "bits");
            if (!type.IsBits() && p.Has("bits"))
                Conflict("bits", typeText);
            if (p.Has("options") && !type.IsInteger() && type != DataType.Bool)
                Conflict("options", typeText);
            if (p.Has("special") && (!type.IsNumeric() || type == DataType.Decimal))
                Conflict("special", typeText);

            var notNumeric = p.Has("options") ? "options" : type.IsNumeric() ? null : typeText;
            foreach (var name in NumericFields.Where(n => notNumeric != null && p.Has(n)))
                Conflict(name, notNumeric);
            if (type == DataType.Float32 || type == DataType.Decimal)
            {
                foreach (var name in p.DisplayNames.Where(n => n.Key != "decimals"))
                    fields.Report(ProblemCode.FieldConflict, name.Value, name.Key, typeText);
            }

            if (type == DataType.Decimal && p.Display != null && p.DisplayNames.TryGetValue("decimals", out var decimals))
            {
                var most = Math.Min(RawValue.MaxDecimalPlaces, (p.Digits ?? DecimalLine.MaxDigits) - 1);
                if (p.Display.Decimals.Reference != null)
                    fields.Report(ProblemCode.FieldConflict, decimals, "decimals: { parameter }", typeText);
                else if (p.Display.Decimals.Constant > most)
                    fields.Report(ProblemCode.OutOfRange, decimals, "decimals", p.Display.Decimals, "0 … " + most);
            }

            CheckRawValues(p, type, context, fields.Subject);
        }

        private static void CheckRawValues(ItemProperties p, DataType type, DescriptionContext context, string subject)
        {
            void Check(NamedValue value, string name, long min, long max)
            {
                if (value.Value.Kind == RawValueKind.Integer && (value.Value.Integer < min || value.Value.Integer > max))
                    context.Report(ProblemCode.OutOfRange, value.Position, subject, name, value.Value, $"{min} … {max}");
            }

            if (type.IsInteger() || type == DataType.Bool)
            {
                var min = type == DataType.Bool ? 0 : type.MinValue();
                var max = type == DataType.Bool ? 1 : type.MaxValue();
                if (p.Options != null && context.CheckedOptions.Add(Tuple.Create(p.Options, type)))
                {
                    foreach (var option in p.Options.Values)
                        Check(option, "options", min, max);
                }

                if (type != DataType.Bool && p.Special != null && context.CheckedOptions.Add(Tuple.Create(p.Special, type)))
                {
                    foreach (var special in p.Special.Values)
                        Check(special, "special", min, max);
                }
            }

            if (type.IsBits() && p.Bits != null && p.Bits.Count > 0 && p.Bits.Keys.Max() >= type.BitCount())
                context.Report(ProblemCode.OutOfRange, new SourcePosition(p.Names["bits"]), subject, "bits",
                    p.Bits.Keys.Max(), $"0 … {type.BitCount() - 1}");
        }
    }
}
