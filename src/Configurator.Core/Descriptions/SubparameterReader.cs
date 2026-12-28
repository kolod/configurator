using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Configurator.Core.Problems;
using Configurator.Core.Text;

namespace Configurator.Core.Descriptions
{
    /// <summary>Shared numbers and names of subparameters, for example "Motor 1" to "Motor 4".</summary>
    internal sealed class SubparameterSet
    {
        public SubparameterSet(IReadOnlyList<KeyValuePair<string, LocalizedText>> entries, bool isBroken)
        {
            Entries = entries;
            IsBroken = isBroken;
        }

        public IReadOnlyList<KeyValuePair<string, LocalizedText>> Entries { get; }

        /// <summary>Some entries were refused while reading.</summary>
        public bool IsBroken { get; }
    }

    /// <summary>Reads "sets" and the three forms of "sub".</summary>
    internal static class SubparameterReader
    {
        private const int MaxFirst = 1000000;

        public static void ReadSets(NodeFields root, DescriptionContext context)
        {
            var sets = root.Mapping("sets");
            if (sets == null)
                return;
            foreach (var set in sets.Node.Entries)
            {
                sets.Subject = "sets." + set.Key.Value;
                var errorsBefore = context.Problems.ErrorCount;
                var ids = new HashSet<string>(StringComparer.Ordinal);
                var entries = new List<KeyValuePair<string, LocalizedText>>();
                foreach (var node in sets.List(set.Key.Value, true))
                {
                    var fields = NodeFields.Open(node, context.Problems, sets.Subject, "sets");
                    if (fields == null)
                        continue;
                    var id = ReadId(fields, ids);
                    var name = fields.Localized("name", true);
                    fields.ReportUnknown();
                    if (id != null)
                        entries.Add(new KeyValuePair<string, LocalizedText>(id, name));
                }

                context.Sets.Add(set.Key.Value, new SubparameterSet(entries, context.Problems.ErrorCount > errorsBefore));
            }
        }

        /// <param name="sub">The value of "sub"; null when it has a reported problem.</param>
        /// <param name="inherited">The properties written at the parameter.</param>
        /// <param name="fields">The fields of the parameter.</param>
        public static IReadOnlyList<Item> ReadItems(TextNode sub, Parameter parameter, ItemProperties inherited,
            NodeFields fields, DescriptionContext context)
        {
            var items = new List<Item>();
            var isComplete = sub != null && (sub.Kind == NodeKind.Sequence
                ? ReadIndividual(parameter, inherited, fields, context, items)
                : ReadUniform(sub, parameter, inherited, fields, context, items));
            if (!isComplete && parameter.Number != null)
                context.IncompleteContainers.Add(parameter.Number);
            inherited.SpecialField?.ReadIfUnused(inherited.Type);
            inherited.DefaultField?.ReadIfUnused(inherited.Type);
            return items;
        }

        /// <summary>False when some subparameter could not be read.</summary>
        private static bool ReadIndividual(Parameter parameter, ItemProperties inherited, NodeFields owner,
            DescriptionContext context, List<Item> items)
        {
            var nodes = owner.List("sub", true);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in nodes)
            {
                if (!context.CountItem(node, parameter.Number))
                    return false;
                var fields = NodeFields.Open(node, context.Problems, parameter.Number, "sub");
                if (fields == null)
                    continue;
                var key = KeyOf(parameter, ReadId(fields, ids));
                fields.Subject = key?.ToString() ?? parameter.Number;
                var properties = PropertyInheritance.Apply(inherited, ParameterReader.ReadProperties(fields, context));
                properties.ReadTypedFields();
                fields.ReportUnknown();
                var representation = ParameterReader.CheckItem(properties, fields, context);
                if (key != null)
                    items.Add(new Item(key, parameter, properties, representation));
            }

            return items.Count > 0 && items.Count == owner.ValueNode("sub").Items.Count;
        }

        /// <summary>Subparameters that differ only in number, name and address.</summary>
        private static bool ReadUniform(TextNode node, Parameter parameter, ItemProperties inherited, NodeFields owner,
            DescriptionContext context, List<Item> items)
        {
            var fields = NodeFields.Open(node, context.Problems, parameter.Number, "sub");
            if (fields == null)
                return false;
            var set = ReadNames(fields, inherited.Name, context);
            var step = fields.Integer("addressStep", 1, 65535, true);
            fields.ReportUnknown();
            if (set == null)
                return false;

            inherited.ReadTypedFields();
            Representation representation = null;
            var isAddressValid = true;
            foreach (var entry in set.Entries)
            {
                if (!context.CountItem(node, parameter.Number))
                    return false;
                var key = KeyOf(parameter, entry.Key);
                var offset = items.Count * (step ?? 0);
                var properties = inherited.With(entry.Value, offset == 0 ? inherited.Address : inherited.Address?.Move(offset));
                owner.Subject = key?.ToString() ?? parameter.Number;
                var errorsBefore = context.Problems.ErrorCount;
                // Everything but the address is the same for all, so it is checked once.
                if (representation == null)
                    representation = ParameterReader.CheckItem(properties, owner, context);
                else if (isAddressValid)
                    context.CheckAddress(properties.Address, properties.Type, properties.Length ?? 0, properties.Access, owner.Subject);
                isAddressValid &= context.Problems.ErrorCount == errorsBefore;
                if (key != null)
                    items.Add(new Item(key, parameter, properties, representation));
                if (key == null || step == null)
                    break;
            }

            owner.Subject = parameter.Number;
            return !set.IsBroken && step != null;
        }

        /// <summary>The numbers and names by "set" or "count", or null with a problem.</summary>
        private static SubparameterSet ReadNames(NodeFields fields, LocalizedText inheritedName, DescriptionContext context)
        {
            var setNode = fields.ValueNode("set");
            var hasCount = fields.Has("count");
            var count = fields.Integer("count", 1, ReadLimits.MaxItems);
            var first = hasCount ? fields.Integer("first", 0, MaxFirst) : null;
            if (fields.Has("set") && hasCount)
            {
                fields.Report(ProblemCode.FieldConflict, fields.NameNode("count"), "count", "set");
                return null;
            }

            if (hasCount)
            {
                if (count == null || (first == null && fields.Has("first")))
                    return null;
                return new SubparameterSet(Enumerable.Range(first ?? 1, count.Value).Select(i =>
                    new KeyValuePair<string, LocalizedText>(i.ToString(CultureInfo.InvariantCulture), inheritedName)).ToList(), false);
            }

            if (!fields.Has("set"))
                fields.Report(ProblemCode.MissingField, fields.Node, "set");
            var id = setNode == null ? null : fields.ScalarText(setNode, "set");
            if (id == null)
                return null;
            if (context.Sets.TryGetValue(id, out var set))
                return set;
            fields.Report(ProblemCode.UnknownReference, setNode, id, Term.SubparameterSet);
            return null;
        }

        private static ItemKey KeyOf(Parameter parameter, string id) =>
            parameter.Number == null || id == null ? null : new ItemKey(parameter.Number, id);

        /// <summary>A valid number that is not in <paramref name="known"/> yet, or null with a problem.</summary>
        private static string ReadId(NodeFields fields, HashSet<string> known)
        {
            var id = fields.Text("id", true);
            if (id == null)
                return null;
            if (!ItemKey.IsValidNumber(id) || id == ItemReference.SameSubparameter)
                fields.OutOfRange(fields.ValueNode("id"), "id", id, "1 … 50, ≠ [ ] *");
            else if (!known.Add(id))
                fields.Report(ProblemCode.Duplicate, fields.ValueNode("id"), id);
            else
                return id;
            return null;
        }
    }
}
