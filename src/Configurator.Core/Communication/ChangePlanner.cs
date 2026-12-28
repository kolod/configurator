using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;

namespace Configurator.Core.Communication
{
    /// <summary>Prepares changes. It reads, and nothing here can write.</summary>
    public static class ChangePlanner
    {
        /// <summary>
        /// A plan for values chosen by the user. Naming a dangerous, device-specific or communication item here is the
        /// explicit choice that it needs.
        /// </summary>
        /// <param name="newValues">Raw values, e.g. from <see cref="ValueConverter"/>.</param>
        public static ChangePlan PlanChanges(DeviceSession session, IReadOnlyDictionary<ItemKey, RawValue> newValues,
            IProgress<OperationProgress> progress = null, CancellationToken token = default(CancellationToken))
        {
            if (session == null)
                throw new ArgumentNullException(nameof(session));
            if (newValues == null)
                throw new ArgumentNullException(nameof(newValues));
            if (newValues.Values.Contains(null))
                throw new ArgumentException("A new value is missing.", nameof(newValues));

            using (session.Enter())
            {
                var description = session.Description;
                var exclusions = newValues.Keys.Where(k => description.Find(k) == null)
                    .Select(k => new Exclusion(k, null, ExclusionReason.UnknownItem)).ToList();
                var changes = new Dictionary<Item, RawValue>();
                foreach (var item in description.Items.Where(i => newValues.ContainsKey(i.Key)))
                {
                    if (item.Access == Access.Read)
                        exclusions.Add(new Exclusion(item.Key, item, ExclusionReason.ReadOnly));
                    else if (!session.CanWrite(item))
                        exclusions.Add(new Exclusion(item.Key, item, ExclusionReason.NotWritableByFunction06));
                    else
                        changes.Add(item, newValues[item.Key]);
                }

                var needed = changes.Keys.SelectMany(i =>
                    ItemDependencies.OfValue(description, i).Concat(ItemDependencies.OfCondition(description, i))).Distinct().ToList();
                var reading = session.StartReading(token, progress, needed.Union(session.GetIdentificationItems()).Count());
                session.Identify(reading);
                reading.Read(needed);
                return Create(ChangeKind.Change, session, changes, exclusions, reading.GetResult());
            }
        }

        private static ChangePlan Create(ChangeKind kind, DeviceSession session, Dictionary<Item, RawValue> changes,
            List<Exclusion> exclusions, ItemValues present)
        {
            var description = session.Description;
            var equalCount = 0;
            foreach (var change in changes.ToList())
            {
                var value = present.Find(change.Key.Key);
                if (value == null && change.Key.Access != Access.Write)
                    exclusions.Add(new Exclusion(change.Key.Key, change.Key, ExclusionReason.PresentValueUnknown));
                else if (change.Value.Equals(value))
                    equalCount++;
                else
                    continue;
                changes.Remove(change.Key);
            }

            var order = description.Items.Select((item, index) => (item, index)).ToDictionary(p => p.item, p => p.index);
            var writes = Check(description, changes, exclusions, present)
                .OrderBy(w => w.Item.Flags.HasFlag(ItemFlags.Communication)) // they may end the connection
                .ThenBy(w => w.Item.Order).ThenBy(w => order[w.Item]).ToList();
            return new ChangePlan(kind, session, session.Compare(null), writes,
                exclusions.OrderBy(e => e.Item == null ? -1 : order[e.Item]).ToList(), equalCount, present);
        }

        /// <summary>
        /// The changes whose values are valid and whose conditions can be met. An excluded value is not going to be the
        /// limit or the condition of another one, so the rest is checked again after every exclusion.
        /// </summary>
        private static IReadOnlyList<PlannedWrite> Check(DeviceDescription description, Dictionary<Item, RawValue> changes,
            List<Exclusion> exclusions, IValueLookup present)
        {
            var converter = new ValueConverter(description);
            var evaluator = new ConditionEvaluator(description);
            while (true)
            {
                var planned = new OverlaidValues(present, changes.ToDictionary(c => c.Key.Key, c => c.Value));
                var writes = new List<PlannedWrite>();
                foreach (var change in changes.ToList())
                {
                    var item = change.Key;
                    var input = converter.Check(item, change.Value, planned);
                    var condition = evaluator.Evaluate(item.WriteIf, present, item);
                    var isMetLater = condition.State == ConditionState.False &&
                                     evaluator.Evaluate(item.WriteIf, planned, item).State == ConditionState.True;
                    if (input.Status == InputStatus.Valid && (condition.State != ConditionState.False || isMetLater))
                    {
                        writes.Add(new PlannedWrite(item, present.Find(item.Key), change.Value,
                            item.WriteIf == null ? PlannedCondition.None : isMetLater ? PlannedCondition.FalseUntilWritten :
                            condition.State == ConditionState.True ? PlannedCondition.True : PlannedCondition.Unknown, condition.Explanation));
                        continue;
                    }

                    changes.Remove(item);
                    exclusions.Add(input.Status == InputStatus.Valid
                        ? new Exclusion(item.Key, item, ExclusionReason.ConditionNotMet, condition: condition.Explanation)
                        : new Exclusion(item.Key, item, input.Status == InputStatus.Invalid
                            ? ExclusionReason.InvalidValue
                            : ExclusionReason.UndeterminedValue, input));
                }

                if (writes.Count == planned.ReplacedCount)
                    return writes;
            }
        }
    }
}
