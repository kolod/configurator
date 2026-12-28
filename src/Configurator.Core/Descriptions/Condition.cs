using System.Collections.Generic;
using System.Linq;

namespace Configurator.Core.Descriptions
{
    /// <summary>A condition of the description; see "Conditions" in contracts/device-description.md.</summary>
    public abstract class Condition
    {
        internal Condition(LocalizedText text, SourcePosition position)
        {
            Text = text;
            Position = position;
        }

        /// <summary>Explanation for the user, or null.</summary>
        public LocalizedText Text { get; }

        internal SourcePosition Position { get; }
    }

    internal static class ConditionParts
    {
        /// <summary>The condition and everything written inside it; the depth is limited by the YAML reader.</summary>
        public static IEnumerable<Condition> SelfAndInner(this Condition condition)
        {
            if (condition == null)
                return Enumerable.Empty<Condition>();
            var inner = condition is NotCondition not ? new[] { not.Inner } :
                condition is GroupCondition group ? group.Parts : new Condition[0];
            return new[] { condition }.Concat(inner.SelectMany(SelfAndInner));
        }
    }

    /// <summary>Refers to a shared condition or to the running state.</summary>
    public sealed class NamedCondition : Condition
    {
        /// <summary>The reserved name of the running state.</summary>
        public const string Running = "running";

        internal NamedCondition(string name, SourcePosition position) : base(null, position) => Name = name;

        public string Name { get; }
    }

    public sealed class NotCondition : Condition
    {
        internal NotCondition(Condition inner, LocalizedText text, SourcePosition position) : base(text, position) =>
            Inner = inner;

        public Condition Inner { get; }
    }

    /// <summary>All (or any) of the parts must be true.</summary>
    public sealed class GroupCondition : Condition
    {
        internal GroupCondition(bool isAll, IReadOnlyList<Condition> parts, LocalizedText text, SourcePosition position)
            : base(text, position)
        {
            IsAll = isAll;
            Parts = parts;
        }

        public bool IsAll { get; }
        public IReadOnlyList<Condition> Parts { get; }
    }

    public enum ComparisonOperator { Equals, NotEquals, Less, LessOrEqual, Greater, GreaterOrEqual, In }

    /// <summary>Compares an item, or one bit of it, with constants in displayed units.</summary>
    public sealed class ComparisonCondition : Condition
    {
        internal ComparisonCondition(ItemReference item, int? bit, ComparisonOperator comparison,
            IReadOnlyList<ScalarConstant> constants, LocalizedText text, SourcePosition position) : base(text, position)
        {
            Item = item;
            Bit = bit;
            Operator = comparison;
            Constants = constants;
        }

        public ItemReference Item { get; }
        public int? Bit { get; }
        public ComparisonOperator Operator { get; }

        /// <summary>One constant, or several for <see cref="ComparisonOperator.In"/>.</summary>
        public IReadOnlyList<ScalarConstant> Constants { get; }
    }
}
