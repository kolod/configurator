using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Descriptions;

namespace Configurator.Core.Communication
{
    /// <summary>Which other items have to be read to understand a value or a condition.</summary>
    internal static class ItemDependencies
    {
        /// <summary>The items and those that hold their scales, directly or not.</summary>
        public static IReadOnlyList<Item> WithScales(DeviceDescription description, IEnumerable<Item> items)
        {
            var known = new HashSet<Item>();
            var result = items.Where(known.Add).ToList();
            for (var i = 0; i < result.Count; i++)
            {
                var display = result[i].Representation.Display;
                result.AddRange(Resolve(description, result[i], display.Multiplier, display.Divisor, display.Decimals).Where(known.Add).ToList());
            }

            return result;
        }

        /// <summary>The item itself and everything that decides whether a value of it is valid.</summary>
        public static IReadOnlyList<Item> OfValue(DeviceDescription description, Item item) =>
            WithScales(description, new[] { item }.Concat(Resolve(description, item, item.Representation.Min, item.Representation.Max)));

        /// <summary>What the write condition of the item needs.</summary>
        public static IReadOnlyList<Item> OfCondition(DeviceDescription description, Item item) =>
            OfCondition(description, item, item.WriteIf);

        /// <summary>What decides whether the item is shown.</summary>
        public static IReadOnlyList<Item> OfVisibility(DeviceDescription description, Item item) =>
            OfCondition(description, item, item.VisibleIf);

        /// <summary>The item itself and all items whose display, validity, condition or visibility depends on its value.</summary>
        public static IReadOnlyList<Item> DependingOn(DeviceDescription description, Item item) =>
            description.Items.Where(i => OfValue(description, i).Concat(OfCondition(description, i)).Concat(OfVisibility(description, i)).Contains(item)).ToList();

        private static IReadOnlyList<Item> OfCondition(DeviceDescription description, Item item, Condition condition)
        {
            var items = new List<Item>();
            var names = new HashSet<string>();
            var open = new Stack<Condition>(new[] { condition });
            while (open.Count > 0)
            {
                foreach (var part in open.Pop().SelfAndInner())
                {
                    if (part is NamedCondition named && names.Add(named.Name))
                        open.Push(named.Name == NamedCondition.Running ? description.Running : description.Conditions[named.Name]);
                    var key = (part as ComparisonCondition)?.Item.GetKey(item);
                    if (key != null)
                        items.Add(description.Find(key));
                }
            }

            return WithScales(description, items);
        }

        private static IEnumerable<Item> Resolve(DeviceDescription description, Item referring, params NumberOrReference[] numbers) =>
            numbers.Where(n => n?.Reference != null).Select(n => description.Find(n.Reference.GetKey(referring)));
    }
}
