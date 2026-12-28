using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Descriptions
{
    /// <summary>Checks everything that needs the whole description: references, circles, limits, addresses.</summary>
    internal sealed class ReferenceChecker
    {
        private readonly DescriptionContext _context;
        private readonly Dictionary<string, Condition> _conditions;
        private readonly HashSet<AddressMap.Entry> _reportedAddresses = new HashSet<AddressMap.Entry>();

        private ReferenceChecker(DescriptionContext context)
        {
            _context = context;
            _conditions = context.Conditions.ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal);
            if (context.HasRunning)
                _conditions[NamedCondition.Running] = context.Running;
        }

        public static void Check(DescriptionContext context)
        {
            var checker = new ReferenceChecker(context);
            foreach (var condition in checker._conditions)
                checker.CheckCondition(condition.Value,
                    condition.Key == NamedCondition.Running ? "state" : "conditions." + condition.Key);
            foreach (var item in context.Items.Values)
                checker.CheckItem(item);
            checker.CheckIdentification();
            checker.CheckRestore();
            checker.CheckChains();
            checker.CheckSameAddresses();
        }

        private void CheckItem(Item item)
        {
            var subject = item.Key.ToString();
            CheckCondition(item.WriteIf, subject);
            CheckCondition(item.VisibleIf, subject);
            if (item.WriteIf != null && !HasText(item.WriteIf))
                _context.Report(ProblemCode.MissingField, item.WriteIf.Position, subject, "text");

            var r = item.Representation;
            foreach (var number in new[] { r.Min, r.Max, r.Display.Multiplier, r.Display.Divisor, r.Display.Decimals })
                CheckNumber(number, subject);
            if (r.Min?.Constant > r.Max?.Constant)
                _context.Report(ProblemCode.InvalidLimits, r.Max.Position, subject, r.Min, r.Max);
        }

        /// <summary>The referenced item, or null with a problem.</summary>
        private Item Resolve(ItemReference reference, string subject)
        {
            if (_context.Items.TryGetValue(reference.Key, out var item))
                return item;
            _context.Report(ProblemCode.UnknownReference, reference.Position, subject, reference, Term.Parameter);
            return null;
        }

        private void CheckNumber(NumberOrReference number, string subject)
        {
            if (number?.Reference == null)
                return;
            var type = Resolve(number.Reference, subject)?.Representation.TypeOrNull;
            if (type != null && !type.Value.IsNumeric())
                _context.Report(ProblemCode.WrongType, number.Reference.Position, subject, number, Term.Number);
        }

        private void CheckCondition(Condition condition, string subject)
        {
            switch (condition)
            {
                case NamedCondition named when !_conditions.ContainsKey(named.Name):
                    _context.Report(ProblemCode.UnknownReference, named.Position, subject, named.Name, Term.Condition);
                    break;
                case NotCondition not:
                    CheckCondition(not.Inner, subject);
                    break;
                case GroupCondition group:
                    foreach (var part in group.Parts)
                        CheckCondition(part, subject);
                    break;
                case ComparisonCondition comparison:
                    CheckComparison(comparison, subject);
                    break;
            }
        }

        private void CheckComparison(ComparisonCondition comparison, string subject)
        {
            var type = Resolve(comparison.Item, subject)?.Representation.TypeOrNull;
            if (type == null)
                return;
            if (comparison.Bit != null)
            {
                if ((!type.Value.IsInteger() && !type.Value.IsBits()) || comparison.Bit >= type.Value.BitCount())
                    _context.Report(ProblemCode.FieldConflict, comparison.Position, subject, "bit: " + comparison.Bit,
                        "type: " + type.ToString().ToLowerInvariant());
            }

            foreach (var constant in comparison.Constants)
            {
                if (type == DataType.Bool && constant.Boolean == null)
                    WrongType(constant, Term.Boolean);
                else if (type != DataType.Bool && type != DataType.Text && constant.Number == null)
                    WrongType(constant, Term.Number);
            }

            void WrongType(ScalarConstant constant, Term expected) =>
                _context.Report(ProblemCode.WrongType, constant.Position, subject, constant, expected);
        }

        private bool HasText(Condition condition)
        {
            var steps = 0;
            while (condition is NamedCondition named)
            {
                // An unknown or wrong condition, a circle and an overlong chain are reported elsewhere.
                if (++steps > ReadLimits.MaxNesting || !_conditions.TryGetValue(named.Name, out condition) || condition == null)
                    return true;
            }

            return condition.Text != null;
        }

        private void CheckIdentification()
        {
            const string subject = "identification";
            var identification = _context.Identification;
            foreach (var comparison in identification.Match)
            {
                CheckComparison(comparison, subject);
                CheckReadable(comparison.Item, false);
            }

            foreach (var reference in new[] { identification.Probe, identification.Model, identification.Firmware, identification.Serial })
            {
                if (reference != null)
                    CheckReadable(reference, true);
            }

            void CheckReadable(ItemReference reference, bool reportUnknown)
            {
                if (!reportUnknown && !_context.Items.ContainsKey(reference.Key))
                    return;
                if (Resolve(reference, subject)?.AccessOrNull == Access.Write)
                    _context.Report(ProblemCode.FieldConflict, reference.Position, subject, reference, "access: write");
            }
        }

        private void CheckRestore()
        {
            foreach (var step in _context.Restore.Unlock.Concat(_context.Restore.Commit).Where(s => s.Item != null))
            {
                const string subject = "restore";
                var item = Resolve(step.Item, subject);
                if (item == null)
                    continue;
                if (item.AccessOrNull == Access.Read)
                    _context.Report(ProblemCode.FieldConflict, step.Item.Position, subject, step.Item, "access: read");
                if (step.RawNode == null || item.Representation.TypeOrNull == null)
                    continue;
                // The type of the value is known only now.
                var fields = NodeFields.ForReporting(_context.Problems, subject);
                step.Value = RulesReader.ReadRaw(step.RawNode, "value", item.Representation.Type,
                    item.Representation.Length, fields);
                step.RawNode = null;
            }
        }

        private void CheckChains()
        {
            var names = _context.Conditions.Select(c => c.Key).ToList();
            if (_context.HasRunning)
                names.Add(NamedCondition.Running);
            var areNamesValid = Check(names, n => Parts(_conditions[n]).OfType<NamedCondition>()
                .Where(p => _conditions.ContainsKey(p.Name))
                .Select(p => new KeyValuePair<string, SourcePosition>(p.Name, p.Position)).ToList(), n => "conditions." + n);

            var items = _context.Items.Values.ToList();
            Check(items, i => References(i.Representation.Display).ToList(), i => i.Key.ToString());

            // Items and shared conditions are nodes of one graph, so that each condition is visited once.
            if (areNamesValid)
                Check(items.Concat<object>(names).ToList(), n => VisibilityReferences(n).ToList(), n => n.ToString());

            bool Check<T>(IReadOnlyList<T> nodes, Func<T, IReadOnlyList<KeyValuePair<T, SourcePosition>>> edges, Func<T, string> subject) =>
                new DependencyGraph<T>(nodes, edges).Check(ReadLimits.MaxNesting,
                    (cycle, position) => _context.Report(ProblemCode.ReferenceCycle, position, subject(cycle[0]), Chain(cycle)),
                    (node, position) => _context.Report(ProblemCode.LimitExceeded, position, subject(node),
                        Term.ReferenceChain, ReadLimits.MaxNesting));
        }

        private static string Chain<T>(IReadOnlyList<T> cycle) =>
            cycle.Count <= 10
                ? string.Join(" → ", cycle)
                : string.Join(" → ", cycle.Take(8)) + " → … → " + cycle[cycle.Count - 1];

        private IEnumerable<KeyValuePair<Item, SourcePosition>> References(DisplayFormat display)
        {
            foreach (var number in new[] { display.Multiplier, display.Divisor, display.Decimals })
            {
                if (number.Reference != null && _context.Items.TryGetValue(number.Reference.Key, out var target))
                    yield return new KeyValuePair<Item, SourcePosition>(target, number.Reference.Position);
            }
        }

        /// <param name="node">An item, or the name of a shared condition.</param>
        private IEnumerable<KeyValuePair<object, SourcePosition>> VisibilityReferences(object node)
        {
            foreach (var part in Parts(node is Item item ? item.VisibleIf : _conditions[(string)node]))
            {
                if (part is NamedCondition named && _conditions.ContainsKey(named.Name))
                    yield return new KeyValuePair<object, SourcePosition>(named.Name, named.Position);
                if (part is ComparisonCondition comparison && _context.Items.TryGetValue(comparison.Item.Key, out var target))
                    yield return new KeyValuePair<object, SourcePosition>(target, comparison.Item.Position);
            }
        }

        /// <summary>The condition and everything inside it; the depth is limited by the YAML reader.</summary>
        private static IEnumerable<Condition> Parts(Condition condition)
        {
            if (condition == null)
                return Enumerable.Empty<Condition>();
            var inner = condition is NotCondition not ? new[] { not.Inner } :
                condition is GroupCondition group ? group.Parts : new Condition[0];
            return new[] { condition }.Concat(inner.SelectMany(Parts));
        }

        private void CheckSameAddresses()
        {
            foreach (var definition in _context.Interfaces.Where(i => i.IsSupported))
            {
                var seen = new Dictionary<DeviceAddress, Item>();
                foreach (var item in _context.Items.Values.Where(i => i.AccessOrNull != null && i.Access != Access.Read))
                {
                    var entry = item.Addresses?.Find(definition);
                    if (entry == null)
                        continue;
                    if (!seen.TryGetValue(entry.Address, out var other))
                        seen.Add(entry.Address, item);
                    else if (_reportedAddresses.Add(entry))
                        _context.Problems.Add(Severity.Warning, ProblemCode.SameAddress, entry.Position.Line,
                            entry.Position.Column, item.Key.ToString(), other.Key);
                }
            }
        }
    }
}
