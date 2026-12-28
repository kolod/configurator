using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Descriptions;

namespace Configurator.Core.Values
{
    public enum ConditionState { False, True, Unknown }

    public sealed class ConditionResult
    {
        internal ConditionResult(ConditionState state, LocalizedText explanation)
        {
            State = state;
            Explanation = explanation;
        }

        public ConditionState State { get; }

        /// <summary>The explanation of the condition for the user, or null.</summary>
        public LocalizedText Explanation { get; }
    }

    /// <summary>Evaluates conditions. What is not known never makes a condition true (FR-012, FR-013, FR-020).</summary>
    public sealed class ConditionEvaluator
    {
        private readonly DeviceDescription _description;
        private readonly ValueConverter _converter;

        public ConditionEvaluator(DeviceDescription description)
        {
            _description = description;
            _converter = new ValueConverter(description);
        }

        /// <param name="condition">Null means that there is no condition, which is true.</param>
        /// <param name="item">
        /// The item whose condition it is, for references to the same subparameter; without it they are unknown.
        /// </param>
        public ConditionResult Evaluate(Condition condition, IValueLookup values, Item item = null)
        {
            if (condition == null)
                return new ConditionResult(ConditionState.True, null);
            var state = new Evaluation(_description, new ReferencedValues(_converter, values), item).Evaluate(condition);
            return new ConditionResult(state, _description.GetText(condition));
        }

        private sealed class Evaluation
        {
            private readonly DeviceDescription _description;
            private readonly ReferencedValues _values;
            private readonly Item _item;

            // Shared conditions can refer to each other many times, so each is evaluated once.
            private readonly Dictionary<string, ConditionState> _named = new Dictionary<string, ConditionState>();

            public Evaluation(DeviceDescription description, ReferencedValues values, Item item)
            {
                _description = description;
                _values = values;
                _item = item;
            }

            public ConditionState Evaluate(Condition condition)
            {
                switch (condition)
                {
                    case NamedCondition named:
                        if (!_named.TryGetValue(named.Name, out var known))
                        {
                            known = Evaluate(named.Name == NamedCondition.Running
                                ? _description.Running
                                : _description.Conditions[named.Name]);
                            _named.Add(named.Name, known);
                        }

                        return known;
                    case NotCondition not:
                        return Invert(Evaluate(not.Inner));
                    case GroupCondition group:
                        // One such part decides the result, even when others are unknown.
                        var deciding = group.IsAll ? ConditionState.False : ConditionState.True;
                        var states = group.Parts.Select(Evaluate).ToList();
                        return states.Contains(deciding) ? deciding :
                            states.Contains(ConditionState.Unknown) ? ConditionState.Unknown : Invert(deciding);
                    default:
                        return Compare((ComparisonCondition)condition);
                }
            }

            private static ConditionState Invert(ConditionState state) =>
                state == ConditionState.Unknown ? state :
                state == ConditionState.True ? ConditionState.False : ConditionState.True;

            private static ConditionState ToState(bool value) => value ? ConditionState.True : ConditionState.False;

            private ConditionState Compare(ComparisonCondition comparison)
            {
                if (comparison.Item.GetKey(_item) == null)
                    return ConditionState.Unknown;
                var item = _values.FindItem(comparison.Item, _item);
                var raw = _values.FindRaw(item);
                if (raw == null)
                    return ConditionState.Unknown;
                if (comparison.Bit != null)
                    return CompareNumber(comparison, (raw.Integer >> comparison.Bit.Value) & 1, false);
                switch (raw.Kind)
                {
                    case RawValueKind.Boolean:
                        return CompareEquality(comparison, comparison.Constants.Any(c => c.Boolean == raw.Boolean));
                    case RawValueKind.Text:
                        return CompareEquality(comparison, comparison.Constants.Any(c => c.Text == raw.Text));
                    case RawValueKind.Bytes:
                        return ConditionState.Unknown;
                    default:
                        var number = _values.FindNumber(item, out var isSpecial);
                        return number == null
                            ? ConditionState.Unknown
                            : CompareNumber(comparison, number.Value, isSpecial);
                }
            }

            /// <summary>A special value such as "off" can be equal to a number, but is not smaller or larger.</summary>
            private static ConditionState CompareNumber(ComparisonCondition comparison, decimal number, bool isSpecial)
            {
                var constant = comparison.Constants[0].Number;
                switch (comparison.Operator)
                {
                    case ComparisonOperator.Less when !isSpecial:
                        return ToState(number < constant);
                    case ComparisonOperator.LessOrEqual when !isSpecial:
                        return ToState(number <= constant);
                    case ComparisonOperator.Greater when !isSpecial:
                        return ToState(number > constant);
                    case ComparisonOperator.GreaterOrEqual when !isSpecial:
                        return ToState(number >= constant);
                    default:
                        return CompareEquality(comparison, comparison.Constants.Any(c => c.Number == number));
                }
            }

            private static ConditionState CompareEquality(ComparisonCondition comparison, bool isEqual)
            {
                switch (comparison.Operator)
                {
                    case ComparisonOperator.Equals:
                    case ComparisonOperator.In:
                        return ToState(isEqual);
                    case ComparisonOperator.NotEquals:
                        return ToState(!isEqual);
                    default:
                        return ConditionState.Unknown;
                }
            }
        }
    }
}
