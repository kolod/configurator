using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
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
                return Create(session, changes, exclusions, 0, reading.GetResult(), null, null);
            }
        }

        /// <summary>
        /// A plan for returning the device to a version. All present values are read, for the differences and for the
        /// copy that is saved before the first write.
        /// </summary>
        /// <param name="created">The time to save with the copy.</param>
        /// <param name="program">Version of the program, to save with the copy.</param>
        /// <param name="include">Dangerous, device-specific and communication items that the user has chosen explicitly.</param>
        public static ChangePlan PlanRestore(DeviceSession session, ValueVersion version, DateTimeOffset created, string program,
            IEnumerable<ItemKey> include = null, IProgress<OperationProgress> progress = null, CancellationToken token = default(CancellationToken))
        {
            if (session == null)
                throw new ArgumentNullException(nameof(session));
            if (version == null)
                throw new ArgumentNullException(nameof(version));
            if (program == null)
                throw new ArgumentNullException(nameof(program));

            using (session.Enter())
            {
                var description = session.Description;
                if (version.DescriptionId != description.Device.Id)
                {
                    // The same number may mean something else there.
                    var nothing = new ItemValues(new Dictionary<ItemKey, RawValue>(), new Dictionary<ItemKey, UnreadReason>(), ReadEnd.Finished, null);
                    return Create(session, new Dictionary<Item, RawValue>(), new List<Exclusion>(), 0, nothing, version, null);
                }

                var needed = DeviceReader.GetKept(description).Concat(description.Items.Where(i => version.Find(i.Key) != null)
                    .SelectMany(i => ItemDependencies.OfValue(description, i).Concat(ItemDependencies.OfCondition(description, i)))).Distinct().ToList();
                var reading = session.StartReading(token, progress, needed.Union(session.GetIdentificationItems()).Count());
                session.Identify(reading);
                reading.Read(needed);
                var present = reading.GetResult();
                return CreateRestore(session, version, include, present,
                    DeviceReader.CreateVersion(session, present, created, ValueOrigin.BeforeRestore, program));
            }
        }

        /// <summary>
        /// The same plan with another choice of dangerous, device-specific and communication items. It is made from the
        /// values that the first plan has read, so the device is not asked (research R-15 of feature 003). That is safe,
        /// because <see cref="ChangeExecutor"/> compares the device and all planned items again before the first write.
        /// </summary>
        /// <param name="plan">A plan of <see cref="PlanRestore"/>; it can still be used.</param>
        /// <param name="include">All items that the user has chosen explicitly, not only further ones.</param>
        public static ChangePlan WithIncluded(ChangePlan plan, IEnumerable<ItemKey> include)
        {
            if (plan == null)
                throw new ArgumentNullException(nameof(plan));
            if (plan.Kind != ChangeKind.Restore)
                throw new ArgumentException("Single changes have been chosen explicitly already.", nameof(plan));
            // Without a copy nothing was read, because the version belongs to another description.
            return plan.Copy == null ? plan : CreateRestore(plan.Session, plan.Version, include, plan.Present, plan.Copy);
        }

        private static ChangePlan CreateRestore(DeviceSession session, ValueVersion version, IEnumerable<ItemKey> include, ItemValues present, ValueVersion copy)
        {
            var description = session.Description;
            var chosen = new HashSet<ItemKey>(include ?? new ItemKey[0]);
            var changes = new Dictionary<Item, RawValue>();
            var exclusions = version.Values.Keys.Where(k => description.Find(k) == null)
                .Select(k => new Exclusion(k, null, ExclusionReason.UnknownItem)).ToList();
            var equalCount = 0;
            foreach (var item in description.Items)
            {
                var value = version.Find(item.Key);
                if (value == null && item.Flags.HasFlag(ItemFlags.Volatile))
                    continue;
                var reason = FindReason(session, item, value, chosen);
                if (reason == null)
                    changes.Add(item, value);
                else if (value != null && value.Equals(present.Find(item.Key)))
                    equalCount++;
                else
                    exclusions.Add(new Exclusion(item.Key, item, reason.Value));
            }

            return Create(session, changes, exclusions, equalCount, present, version, copy);
        }

        /// <summary>Why an item is not restored, whatever its present value is; null when it can be.</summary>
        private static ExclusionReason? FindReason(DeviceSession session, Item item, RawValue value, HashSet<ItemKey> chosen)
        {
            if (item.Flags.HasFlag(ItemFlags.Volatile))
                return ExclusionReason.Volatile;
            if (item.Access == Access.Read)
                return ExclusionReason.ReadOnly;
            if (item.Flags.HasFlag(ItemFlags.Secret))
                return ExclusionReason.Secret;
            if (value == null)
                return ExclusionReason.NoValueInVersion;
            if (!session.CanWrite(item))
                return ExclusionReason.NotWritableByFunction06;
            if (chosen.Contains(item.Key))
                return null;
            return item.Flags.HasFlag(ItemFlags.Dangerous) ? ExclusionReason.Dangerous :
                item.Flags.HasFlag(ItemFlags.Communication) ? ExclusionReason.Communication :
                item.Flags.HasFlag(ItemFlags.DeviceSpecific) ? ExclusionReason.DeviceSpecific : (ExclusionReason?)null;
        }

        /// <param name="version">Null for single changes.</param>
        private static ChangePlan Create(DeviceSession session, Dictionary<Item, RawValue> changes, List<Exclusion> exclusions,
            int equalCount, ItemValues present, ValueVersion version, ValueVersion copy)
        {
            var description = session.Description;
            var equal = new List<Item>();
            foreach (var change in changes.ToList())
            {
                var value = present.Find(change.Key.Key);
                if (value == null && change.Key.Access != Access.Write)
                    exclusions.Add(new Exclusion(change.Key.Key, change.Key, ExclusionReason.PresentValueUnknown));
                else if (change.Value.Equals(value))
                    equal.Add(change.Key);
                else
                    continue;
                changes.Remove(change.Key);
            }

            var order = description.Items.Select((item, index) => (item, index)).ToDictionary(p => p.item, p => p.index);
            var sorted = changes.Keys.OrderBy(i => i.Flags.HasFlag(ItemFlags.Communication)) // they may end the connection
                .ThenBy(i => i.Order).ThenBy(i => order[i]).ToList();
            var writes = Check(description, sorted, changes, exclusions, present);
            return new ChangePlan(version == null ? ChangeKind.Change : ChangeKind.Restore, session, session.Compare(version?.Device), writes,
                exclusions.OrderBy(e => e.Item == null ? -1 : order[e.Item]).ToList(), equal, equalCount + equal.Count, present, version, copy);
        }

        /// <summary>
        /// The changes whose values are valid together, and whose conditions are not false when it is their turn. An
        /// excluded value is not going to be the limit or the condition of another one, so the rest is checked again
        /// after every exclusion.
        /// </summary>
        /// <param name="sorted">The items of the changes in the order of writing.</param>
        private static IReadOnlyList<PlannedWrite> Check(DeviceDescription description, IReadOnlyList<Item> sorted, Dictionary<Item, RawValue> changes,
            List<Exclusion> exclusions, IValueLookup present)
        {
            var converter = new ValueConverter(description);
            var evaluator = new ConditionEvaluator(description);
            while (true)
            {
                var planned = new OverlaidValues(present, changes.ToDictionary(c => c.Key.Key, c => c.Value));
                var writes = new List<PlannedWrite>();
                var written = new Dictionary<ItemKey, RawValue>();
                var valuesThen = new OverlaidValues(present, written);
                foreach (var item in sorted.Where(changes.ContainsKey))
                {
                    var value = changes[item];
                    var input = converter.Check(item, value, planned);
                    var condition = evaluator.Evaluate(item.WriteIf, valuesThen, item);
                    if (input.Status == InputStatus.Valid && condition.State != ConditionState.False)
                    {
                        var isFalseNow = evaluator.Evaluate(item.WriteIf, present, item).State == ConditionState.False;
                        writes.Add(new PlannedWrite(item, present.Find(item.Key), value,
                            item.WriteIf == null ? PlannedCondition.None : condition.State == ConditionState.Unknown ? PlannedCondition.Unknown :
                            isFalseNow ? PlannedCondition.FalseUntilWritten : PlannedCondition.True, condition.Explanation));
                        written.Add(item.Key, value);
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
