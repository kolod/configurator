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
        private readonly ValueConverter _converter;

        /// <summary>Uniform subparameters share one representation.</summary>
        private readonly HashSet<Representation> _checkedRepresentations = new HashSet<Representation>();

        private readonly HashSet<AddressMap.Entry> _reportedAddresses = new HashSet<AddressMap.Entry>();

        private ReferenceChecker(DescriptionContext context)
        {
            _context = context;
            _converter = new ValueConverter(key => context.Items.TryGetValue(key, out var item) ? item : null);
            _conditions = context.Conditions.ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal);
            if (context.HasRunning)
                _conditions[NamedCondition.Running] = context.Running;
        }

        public static void Check(DescriptionContext context)
        {
            var checker = new ReferenceChecker(context);
            foreach (var condition in checker._conditions)
                checker.CheckCondition(condition.Value, null,
                    condition.Key == NamedCondition.Running ? "state" : "conditions." + condition.Key);
            foreach (var item in context.Items.Values)
                checker.CheckItem(item);
            checker.CheckIdentification();
            checker.CheckRestore();
            checker.CheckChains();
            checker.CheckSameAddresses();
            checker.CheckReservedAddresses();
            checker.CheckAddressesInDevice();
        }

        private void CheckItem(Item item)
        {
            var subject = item.Key.ToString();
            CheckCondition(item.WriteIf, item, subject);
            CheckCondition(item.VisibleIf, item, subject);
            if (item.WriteIf != null && !HasText(item.WriteIf))
                _context.Report(ProblemCode.MissingField, item.WriteIf.Position, subject, "text");

            var r = item.Representation;
            var areReferencesValid = true;
            foreach (var number in new[] { r.Min, r.Max, r.Display.Multiplier, r.Display.Divisor, r.Display.Decimals })
                areReferencesValid &= CheckNumber(number, item, subject);
            if (r.Min?.Constant > r.Max?.Constant)
                _context.Report(ProblemCode.InvalidLimits, r.Max.Position, subject, r.Min, r.Max);
            else if (_checkedRepresentations.Add(r) && r.TypeOrNull != null && !r.IsBroken && CheckDisplay(r, subject) && areReferencesValid)
                CheckDefault(item, subject);
        }

        /// <summary>False when device values would look the same; a referenced scale is checked when it is used.</summary>
        private bool CheckDisplay(Representation r, string subject)
        {
            var display = r.Display;
            if (!r.Type.IsInteger() || display.Multiplier.Constant == null || display.Divisor.Constant == null ||
                (display.Decimals.Constant == null && !display.ScaleByDecimals))
                return true;
            if (NumberLine.IsUsable(display.Multiplier.Constant.Value, display.Divisor.Constant.Value,
                (int)(display.Decimals.Constant ?? 0), display.ScaleByDecimals))
                return true;
            // A constant that the file does not contain has no position.
            var part = new[] { display.Decimals, display.Divisor, display.Multiplier }.First(p => p.Position.Line > 0);
            _context.Report(ProblemCode.LossyDisplay, part.Position, subject, display.Decimals);
            return false;
        }

        /// <summary>A default that depends on values of the device cannot be checked and is accepted.</summary>
        private void CheckDefault(Item item, string subject)
        {
            var r = item.Representation;
            if (r.Default == null)
                return;
            var constant = r.Default.Constant;
            bool isValid;
            if (constant == null)
            {
                isValid = r.FindSpecial(r.Default.Special) != null;
            }
            else if (r.Type == DataType.Text)
            {
                isValid = RawValue.FromText(constant.Text).Fits(DataType.Text, r.Length);
            }
            else if (r.Type == DataType.Bool && constant.Boolean != null)
            {
                isValid = r.Options == null || r.Options.Find(RawValue.FromBoolean(constant.Boolean.Value)) != null;
            }
            else if (constant.Number == null || (r.Type == DataType.Bool && r.Options == null))
            {
                _context.Report(ProblemCode.WrongType, r.Default.Position, subject, "default",
                    r.Type == DataType.Bool ? Term.Boolean : Term.Number);
                return;
            }
            else
            {
                isValid = _converter.ToRawWithoutNeighbours(item, constant.Number.Value, ValueLookup.Empty).Status != InputStatus.Invalid;
            }

            if (!isValid)
                _context.Report(ProblemCode.InvalidDefault, r.Default.Position, subject,
                    constant?.Text ?? r.Default.Special.ToString());
        }

        /// <param name="referring">The item that contains the reference; null for a section of the file.</param>
        private Item Find(ItemReference reference, Item referring)
        {
            var key = reference.GetKey(referring);
            return key != null && _context.Items.TryGetValue(key, out var item) ? item : null;
        }

        /// <summary>The referenced item, or null with a problem.</summary>
        private Item Resolve(ItemReference reference, Item referring, string subject)
        {
            var item = Find(reference, referring);
            if (item != null || _context.IncompleteContainers.Contains(reference.Key.Number))
                return item;
            var isContainer = reference.Key.Sub == null && _context.ParameterNumbers.Contains(reference.Key.Number);
            _context.Report(ProblemCode.UnknownReference, reference.Position, subject,
                reference.GetKey(referring) ?? reference.Key, isContainer ? Term.ParameterWithSubparameters : Term.Parameter);
            return null;
        }

        /// <summary>False when the number refers to no item or to one that is not a number.</summary>
        private bool CheckNumber(NumberOrReference number, Item referring, string subject)
        {
            if (number?.Reference == null)
                return true;
            var item = Resolve(number.Reference, referring, subject);
            if (item == null)
                return false;
            if (item.Representation.TypeOrNull?.IsNumeric() != false)
                return true;
            _context.Report(ProblemCode.WrongType, number.Reference.Position, subject, number, Term.Number);
            return false;
        }

        private void CheckCondition(Condition condition, Item referring, string subject)
        {
            switch (condition)
            {
                case NamedCondition named when !_conditions.ContainsKey(named.Name):
                    _context.Report(ProblemCode.UnknownReference, named.Position, subject, named.Name, Term.Condition);
                    break;
                case NotCondition not:
                    CheckCondition(not.Inner, referring, subject);
                    break;
                case GroupCondition group:
                    foreach (var part in group.Parts)
                        CheckCondition(part, referring, subject);
                    break;
                case ComparisonCondition comparison:
                    CheckComparison(comparison, referring, subject);
                    break;
            }
        }

        private void CheckComparison(ComparisonCondition comparison, Item referring, string subject)
        {
            var type = Resolve(comparison.Item, referring, subject)?.Representation.TypeOrNull;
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
                CheckComparison(comparison, null, subject);
                CheckReadable(comparison.Item, false);
            }

            foreach (var reference in new[] { identification.Probe, identification.Model, identification.Firmware, identification.Serial })
            {
                if (reference != null)
                    CheckReadable(reference, true);
            }

            void CheckReadable(ItemReference reference, bool reportUnknown)
            {
                if (!reportUnknown && Find(reference, null) == null)
                    return;
                if (Resolve(reference, null, subject)?.AccessOrNull == Access.Write)
                    _context.Report(ProblemCode.FieldConflict, reference.Position, subject, reference, "access: write");
            }
        }

        private void CheckRestore()
        {
            foreach (var step in _context.Restore.Unlock.Concat(_context.Restore.Commit).Where(s => s.Item != null))
            {
                const string subject = "restore";
                var item = Resolve(step.Item, null, subject);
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
            var areNamesValid = Check(names, n => _conditions[n].SelfAndInner().OfType<NamedCondition>()
                .Where(p => _conditions.ContainsKey(p.Name))
                .Select(p => new KeyValuePair<string, SourcePosition>(p.Name, p.Position)).ToList(), n => "conditions." + n);

            var items = _context.Items.Values.ToList();
            Check(items, i => References(i).ToList(), i => i.Key.ToString());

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

        private IEnumerable<KeyValuePair<Item, SourcePosition>> References(Item item)
        {
            var display = item.Representation.Display;
            foreach (var number in new[] { display.Multiplier, display.Divisor, display.Decimals })
            {
                if (number.Reference != null && Find(number.Reference, item) is Item target)
                    yield return new KeyValuePair<Item, SourcePosition>(target, number.Reference.Position);
            }
        }

        /// <param name="node">An item, or the name of a shared condition.</param>
        private IEnumerable<KeyValuePair<object, SourcePosition>> VisibilityReferences(object node)
        {
            foreach (var part in (node is Item item ? item.VisibleIf : _conditions[(string)node]).SelfAndInner())
            {
                if (part is NamedCondition named && _conditions.ContainsKey(named.Name))
                    yield return new KeyValuePair<object, SourcePosition>(named.Name, named.Position);
                if (part is ComparisonCondition comparison && Find(comparison.Item, node as Item) is Item target)
                    yield return new KeyValuePair<object, SourcePosition>(target, comparison.Item.Position);
            }
        }

        /// <summary>The correct answer to a write there could not be told from the report of an error.</summary>
        private void CheckReservedAddresses()
        {
            var steps = _context.Restore.Unlock.Concat(_context.Restore.Commit);
            var written = _context.Items.Values.Where(i => i.AccessOrNull != null && i.Access != Access.Read)
                .Select(i => new KeyValuePair<string, AddressMap>(i.Key.ToString(), i.Addresses))
                .Concat(steps.Select(s => new KeyValuePair<string, AddressMap>("restore", s.Address)))
                .Where(w => w.Value != null).ToList();
            foreach (var definition in _context.Interfaces.Where(i => i.IsSupported))
            foreach (var pair in written)
            {
                var entry = pair.Value.Find(definition);
                if (entry != null && definition.Type.IsReserved(definition.Settings, entry.Address))
                    _context.Report(ProblemCode.FieldConflict, entry.Position, pair.Key, entry.Address, definition.Id + ": errorAnswer");
            }
        }

        /// <summary>An address of the neighbouring device must not be asked or written.</summary>
        private void CheckAddressesInDevice()
        {
            var maps = _context.Items.Values.Select(i => new KeyValuePair<string, AddressMap>(i.Key.ToString(), i.Addresses))
                .Concat(_context.Restore.Unlock.Concat(_context.Restore.Commit).Select(s => new KeyValuePair<string, AddressMap>("restore", s.Address)))
                .Where(m => m.Value != null).ToList();
            foreach (var definition in _context.Interfaces.Where(i => i.IsSupported))
            foreach (var pair in maps)
            {
                var entry = pair.Value.Find(definition);
                if (entry != null)
                    definition.Type.CheckInDevice(definition.Settings, entry.Address,
                        (code, arguments) => _context.Report(code, entry.Position, pair.Key, arguments));
            }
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
