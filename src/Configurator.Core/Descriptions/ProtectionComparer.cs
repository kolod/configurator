using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Configurator.Core.Interfaces;
using Configurator.Core.Values;

namespace Configurator.Core.Descriptions
{
    /// <summary>What of a description protects a device, or the person at it.</summary>
    public enum ProtectionPart
    {
        SecretMark, DangerousMark, CommunicationMark, DeviceSpecificMark, Access, WriteCondition, Limits, Step, Options,

        /// <summary>Where a value comes from that a condition, a limit or the identification uses.</summary>
        Source,

        /// <summary>The order of bytes, for all parameters together.</summary>
        Encoding,

        Identification, Firmware, Running, Restore
    }

    /// <summary>One protection that is taken away, weakened or changed.</summary>
    public sealed class ProtectionLoss
    {
        internal ProtectionLoss(ItemKey key, LocalizedText name, ProtectionPart part, string before, string after) =>
            (Key, Name, Part, Before, After) = (key, name, part, before, after);

        /// <summary>Null if it is not about one parameter.</summary>
        public ItemKey Key { get; }

        /// <summary>Of the parameter or the shared condition; null for a part of the whole device.</summary>
        public LocalizedText Name { get; }

        public ProtectionPart Part { get; }

        /// <summary>In the words of the file, which are the same in every language; "–" for nothing.</summary>
        public string Before { get; }

        public string After { get; }
    }

    /// <summary>
    /// What a new description of the same device takes away (research R-13 of specs/008-mcp-server). Whether a new limit is safer, only a person can know, so
    /// every change of one is named. Parameters are compared by number and by their place in the device, because a new number must hide nothing.
    /// </summary>
    public static class ProtectionComparer
    {
        private static readonly (ItemFlags Flag, ProtectionPart Part, string Name)[] Marks =
        {
            (ItemFlags.Secret, ProtectionPart.SecretMark, "secret"), (ItemFlags.Dangerous, ProtectionPart.DangerousMark, "dangerous"),
            (ItemFlags.Communication, ProtectionPart.CommunicationMark, "communication"), (ItemFlags.DeviceSpecific, ProtectionPart.DeviceSpecificMark, "device-specific")
        };

        public static IReadOnlyList<ProtectionLoss> Compare(DeviceDescription before, DeviceDescription after) => new Comparison(before, after).Compare();

        private sealed class Comparison
        {
            private const string Nothing = ProtectionText.Nothing;
            private const int MaxKeys = 10;

            private readonly DeviceDescription _before;
            private readonly DeviceDescription _after;
            private readonly ProtectionText _old;
            private readonly ProtectionText _new;
            private readonly List<ProtectionLoss> _losses = new List<ProtectionLoss>();

            /// <summary>Shared conditions whose change was already named.</summary>
            private readonly HashSet<string> _named = new HashSet<string>(StringComparer.Ordinal);

            public Comparison(DeviceDescription before, DeviceDescription after)
            {
                (_before, _after) = (before, after);
                (_old, _new) = (new ProtectionText(before), new ProtectionText(after));
            }

            public IReadOnlyList<ProtectionLoss> Compare()
            {
                var places = _before.Items.SelectMany(i => GetPlaces(i).Select(p => (p.Key, p.Mask, Item: i))).ToLookup(p => p.Key, p => (p.Mask, p.Item));
                var used = new HashSet<ItemKey>(_old.GetUsed().Concat(_new.GetUsed()));
                var orders = new List<(string Before, string After, ItemKey Key)>();
                foreach (var item in _after.Items)
                {
                    var old = _before.Find(item.Key);
                    var others = GetOthers(item, places).Where(o => o != old).ToList();
                    // What two parameters of one place always had different is no change.
                    var known = old == null ? new List<Difference>() : others.Where(o => GetOthers(old, places).Contains(o)).SelectMany(o => GetDifferences(o, old, _old)).ToList();
                    var differences = (old == null ? Enumerable.Empty<Difference>() : GetDifferences(old, item, _new))
                        .Concat(others.SelectMany(o => GetDifferences(o, item, _new)).Where(d => !known.Any(k => k.Old == d.Old && k.Part == d.Part && k.After == d.After))).ToList();
                    foreach (var group in differences.GroupBy(d => d.Part).OrderBy(g => g.Key))
                        Add(item, group.Key, string.Join("; ", group.Select(d => (d.Old == old ? "" : d.Old.Key + ": ") + d.Before).Distinct()), group.First().After);
                    if (old == null || (!IsWritable(item) && !used.Contains(item.Key)))
                        continue;

                    if (used.Contains(item.Key))
                        CompareSource(old, item, differences.Any(d => d.Old == old && d.Part == ProtectionPart.Limits));
                    if (item.Representation.Type != DataType.Bool)
                        orders.Add((ProtectionText.GetOrder(old), ProtectionText.GetOrder(item), item.Key));
                }

                foreach (var group in orders.Where(o => o.Before != o.After).GroupBy(o => (o.Before, o.After), o => o.Key))
                {
                    var keys = group.ToList();
                    Add(null, ProtectionPart.Encoding, group.Key.Before,
                        group.Key.After + ": " + string.Join(", ", keys.Take(MaxKeys)) + (keys.Count > MaxKeys ? " + " + (keys.Count - MaxKeys) : ""));
                }

                CompareWhole(ProtectionPart.Identification, t => t.GetIdentification());
                CompareWhole(ProtectionPart.Firmware, t => t.GetFirmware());
                CompareWhole(ProtectionPart.Running, t => t.Write(t.Description.Running));
                CompareWhole(ProtectionPart.Restore, t => t.GetRestore(false), t => t.GetRestore(true));
                return _losses;
            }

            private void Add(Item item, ProtectionPart part, string before, string after) => _losses.Add(new ProtectionLoss(item?.Key, item?.Name, part, before, after));

            private void CompareWhole(ProtectionPart part, Func<ProtectionText, string> write, Func<ProtectionText, string> show = null)
            {
                if (write(_old) == write(_new))
                    return;
                var (before, after) = ((show ?? write)(_old), (show ?? write)(_new));
                Add(null, part, before, before == after ? after + " (≠)" : after);
            }

            private void CompareSource(Item old, Item item, bool isScaleNamed)
            {
                var (oldPlace, place) = (ProtectionText.GetPlace(old), ProtectionText.GetPlace(item));
                var (oldForm, form) = (ProtectionText.GetForm(old, true), ProtectionText.GetForm(item, true));
                if (oldPlace != place || (oldForm != form && !isScaleNamed))
                    Add(item, ProtectionPart.Source, oldPlace + ", " + oldForm, place + ", " + form);
            }

            /// <param name="text">Of the description of <paramref name="item"/>.</param>
            private IEnumerable<Difference> GetDifferences(Item old, Item item, ProtectionText text)
            {
                foreach (var (flag, part, name) in Marks.Where(m => old.Flags.HasFlag(m.Flag) && !item.Flags.HasFlag(m.Flag)))
                    yield return new Difference(old, part, name, Nothing);

                var isWider = (CanRead(item) && !CanRead(old)) || (IsWritable(item) && !IsWritable(old)) || (old.IsDiagnostic && !item.IsDiagnostic);
                if (isWider)
                    yield return new Difference(old, ProtectionPart.Access, ProtectionText.GetAccess(old), ProtectionText.GetAccess(item));
                // What can only be read needs no rules for writing.
                if (!IsWritable(item))
                    yield break;

                if (_old.Write(old.WriteIf, old) != text.Write(item.WriteIf, item) && !IsShared(old, item, text))
                    yield return new Difference(old, ProtectionPart.WriteCondition, _old.Write(old.WriteIf, old), text.Write(item.WriteIf, item));
                foreach (var (part, before, after) in new[]
                         {
                             (ProtectionPart.Limits, ProtectionText.GetLimits(old), ProtectionText.GetLimits(item)),
                             (ProtectionPart.Step, ProtectionText.GetStep(old), ProtectionText.GetStep(item))
                         })
                {
                    if (before != after)
                        yield return new Difference(old, part, before, after);
                }

                var (lost, added) = ProtectionText.CompareOptions(old.Representation, item.Representation);
                if (lost != added)
                    yield return new Difference(old, ProtectionPart.Options, lost, added);
            }

            /// <summary>The condition is written as before, but a shared one in it is another. That is named once, and not for each of its parameters.</summary>
            private bool IsShared(Item old, Item item, ProtectionText text)
            {
                if (text != _new || _old.Write(old.WriteIf, old, false) != text.Write(item.WriteIf, item, false))
                    return false;
                foreach (var name in _old.GetNames(old.WriteIf).Where(n => _after.Conditions.ContainsKey(n)).Distinct())
                {
                    var (before, after) = (_old.Write(_before.Conditions[name], null, false), _new.Write(_after.Conditions[name], null, false));
                    if (before != after && _named.Add(name))
                        _losses.Add(new ProtectionLoss(null, new LocalizedText(name), ProtectionPart.WriteCondition, before, after));
                }

                return true;
            }

            private static bool CanRead(Item item) => item.Access != Access.Write;
            private static bool IsWritable(Item item) => item.Access != Access.Read;

            private static IEnumerable<DevicePlace> GetPlaces(Item item) =>
                item.Addresses.Entries.SelectMany(e => e.Address.GetPlaces(item.Representation.Type, item.Representation.Length)).Distinct();

            private static IReadOnlyList<Item> GetOthers(Item item, ILookup<string, (int Mask, Item Item)> places) =>
                GetPlaces(item).SelectMany(p => places[p.Key].Where(o => (o.Mask & p.Mask) != 0).Select(o => o.Item)).Distinct().ToList();

            private sealed class Difference
            {
                public Difference(Item old, ProtectionPart part, string before, string after) => (Old, Part, Before, After) = (old, part, before, after);

                public Item Old { get; }
                public ProtectionPart Part { get; }
                public string Before { get; }
                public string After { get; }
            }
        }
    }

    /// <summary>The protections of a description in short notes that can be compared and shown.</summary>
    internal sealed class ProtectionText
    {
        public const string Nothing = "–";

        private static readonly Dictionary<ComparisonOperator, string> Operators = new Dictionary<ComparisonOperator, string>
        {
            [ComparisonOperator.Equals] = "=", [ComparisonOperator.NotEquals] = "≠", [ComparisonOperator.Less] = "<", [ComparisonOperator.LessOrEqual] = "≤",
            [ComparisonOperator.Greater] = ">", [ComparisonOperator.GreaterOrEqual] = "≥", [ComparisonOperator.In] = "in"
        };

        private static readonly Dictionary<DataType, string> Types = DataTypes.Names.ToDictionary(n => n.Value, n => n.Key);

        public ProtectionText(DeviceDescription description) => Description = description;

        public DeviceDescription Description { get; }

        /// <param name="item">The one that the condition belongs to, or null.</param>
        /// <param name="isWhole">With the content of shared conditions instead of their names; the running state is always compared by itself.</param>
        public string Write(Condition condition, Item item = null, bool isWhole = true)
        {
            switch (condition)
            {
                case null:
                    return Nothing;
                case NamedCondition named:
                    return isWhole && named.Name != NamedCondition.Running ? Write(Description.Conditions[named.Name], item) : named.Name;
                case NotCondition not:
                    return "not " + WritePart(not.Inner, item, isWhole);
                case GroupCondition group:
                    return string.Join(group.IsAll ? " and " : " or ", group.Parts.Select(p => WritePart(p, item, isWhole)));
                default:
                    var comparison = (ComparisonCondition)condition;
                    return (comparison.Item.GetKey(item) ?? comparison.Item.Key) + (comparison.Bit == null ? "" : "." + comparison.Bit) + " " + Operators[comparison.Operator] + " " +
                           string.Join(", ", comparison.Constants);
            }
        }

        /// <summary>The shared conditions in it, also those of shared ones.</summary>
        public IEnumerable<string> GetNames(Condition condition) => condition.SelfAndInner().OfType<NamedCondition>().Where(n => n.Name != NamedCondition.Running)
            .SelectMany(n => new[] { n.Name }.Concat(GetNames(Description.Conditions[n.Name])));

        /// <summary>The parameters whose values decide about a protection.</summary>
        public IEnumerable<ItemKey> GetUsed()
        {
            var rules = Description.Identification;
            return Description.Items.Where(i => i.Access != Access.Read)
                .SelectMany(i => GetItems(i.WriteIf, i).Concat(GetReferences(i.Representation).Select(r => r.GetKey(i))))
                .Concat(GetItems(Description.Running, null)).Concat(rules.Match.Select(m => m.Item.Key))
                .Concat(new[] { rules.Model, rules.Firmware, rules.Serial }.Where(r => r != null).Select(r => r.Key)).Where(k => k != null);
        }

        public string GetIdentification()
        {
            var rules = Description.Identification;
            return Join("; ", rules.Match.Select(m => Write(m)).Concat(new[] { ("probe", rules.Probe), ("model", rules.Model), ("firmware", rules.Firmware), ("serial", rules.Serial) }
                .Where(r => r.Item2 != null).Select(r => r.Item1 + " " + r.Item2)));
        }

        public string GetFirmware()
        {
            var device = Description.Device;
            return device.FirmwareMin == null && device.FirmwareMax == null ? Nothing : (device.FirmwareMin ?? "") + " … " + (device.FirmwareMax ?? "");
        }

        /// <param name="isShown">Without values that are secret.</param>
        public string GetRestore(bool isShown)
        {
            var rules = Description.Restore;
            return Join("; ", rules.Unlock.Select(s => "unlock " + WriteStep(s, isShown)).Concat(rules.Commit.Select(s => "commit " + WriteStep(s, isShown)))
                .Concat(rules.Restart ? new[] { "restart" } : new string[0]));
        }

        public static string GetAccess(Item item) =>
            (item.Access == Access.Read ? "read" : item.Access == Access.Write ? "write" : "read-write") + (item.Flags.HasFlag(ItemFlags.Volatile) ? ", volatile" : "");

        public static string GetPlace(Item item) => Join(", ", item.Addresses.Entries.Select(e => e.Address.ToString()).Distinct());

        public static string GetOrder(Item item) =>
            "byteOrder " + item.Representation.ByteOrder.ToString().ToLowerInvariant() + ", wordOrder " + item.Representation.WordOrder.ToString().ToLowerInvariant();

        /// <summary>Its type and, if wanted, its scale, without which a limit says nothing about the device.</summary>
        public static string GetForm(Item item, bool hasScale)
        {
            var form = item.Representation;
            var display = form.Display;
            var type = Types[form.Type] + (form.Type == DataType.Text ? "(" + form.Length + ")" : form.Type == DataType.Decimal ? "(" + form.Digits + ")" : "");
            if (!hasScale || !form.Type.IsNumeric())
                return type;
            return type + ", × " + Write(display.Multiplier, item) + " / " + Write(display.Divisor, item) + (display.ScaleByDecimals ? " / 10^" + Write(display.Decimals, item) : "") +
                   (display.Offset == 0 ? "" : " + " + Write(display.Offset));
        }

        public static string GetLimits(Item item)
        {
            var form = item.Representation;
            var hasLimits = form.Min != null || form.Max != null;
            return (hasLimits ? Write(form.Min, item) + " … " + Write(form.Max, item) + "; " : "") + GetForm(item, hasLimits);
        }

        public static string GetStep(Item item) => item.Representation.Step == null ? Nothing : Write(item.Representation.Step.Value);

        /// <summary>Only what differs, because a list can be long. A further translation is no difference.</summary>
        public static (string Lost, string Added) CompareOptions(Representation old, Representation form)
        {
            var (before, after) = (GetValues(old).ToList(), GetValues(form).ToList());
            return (Join(", ", before.Where(b => !after.Any(a => a.Value == b.Value && Covers(a.Name, b.Name))).Select(Write)),
                Join(", ", after.Where(a => !before.Any(b => a.Value == b.Value && Covers(a.Name, b.Name))).Select(Write)));

            bool Covers(LocalizedText name, LocalizedText oldName) => oldName.Texts.All(t => name.Get(t.Key ?? "en") == t.Value);
            string Write((string Value, LocalizedText Name) value) => value.Value + " = " + string.Join(" / ", value.Name.Texts.Select(t => t.Value).Distinct());
        }

        private static IEnumerable<(string Value, LocalizedText Name)> GetValues(Representation form) =>
            (form.Options?.Values ?? new NamedValue[0]).Select(o => (o.Value.ToString(), o.Name)).Concat(form.Special.Select(s => ("special " + s.Value, s.Name)))
            .Concat(form.Bits?.Select(b => ("bit " + b.Key, b.Value)) ?? new (string, LocalizedText)[0]);

        private static IEnumerable<ItemReference> GetReferences(Representation form) =>
            new[] { form.Min, form.Max, form.Display.Multiplier, form.Display.Divisor, form.Display.ScaleByDecimals ? form.Display.Decimals : null }
                .Select(n => n?.Reference).Where(r => r != null);

        private static string Join(string separator, IEnumerable<string> parts)
        {
            var text = string.Join(separator, parts);
            return text.Length == 0 ? Nothing : text;
        }

        private static string Write(decimal number) => number.ToString("0.############################", CultureInfo.InvariantCulture);

        private static string Write(NumberOrReference number, Item item) =>
            number == null ? "" : number.Constant != null ? Write(number.Constant.Value) : (number.Reference.GetKey(item) ?? number.Reference.Key).ToString();

        private string WritePart(Condition condition, Item item, bool isWhole)
        {
            var text = Write(condition, item, isWhole);
            return text.Contains(" ") ? "(" + text + ")" : text;
        }

        private IEnumerable<ItemKey> GetItems(Condition condition, Item item) => condition.SelfAndInner().SelectMany(c =>
            c is ComparisonCondition comparison ? new[] { comparison.Item.GetKey(item) } :
            c is NamedCondition named && named.Name != NamedCondition.Running ? GetItems(Description.Conditions[named.Name], item) : new ItemKey[0]);

        private string WriteStep(WriteStep step, bool isShown)
        {
            var item = step.Item == null ? null : Description.Find(step.Item.Key);
            var isHidden = isShown && item?.Flags.HasFlag(ItemFlags.Secret) == true;
            var target = step.Item?.ToString() ?? Join(", ", step.Address.Entries.Select(e => e.Address.ToString()).Distinct()) + " " + Types[step.Type.Value];
            return target + " = " + (step.Ask != null ? "? (" + string.Join(" / ", step.Ask.Texts.Select(t => t.Value)) + ")" : isHidden ? "•" : step.Value.ToString()) +
                   (step.PauseAfterMs == 0 ? "" : ", " + step.PauseAfterMs + " ms");
        }
    }
}
