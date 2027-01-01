using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Values;

namespace Configurator.Core.Communication
{
    /// <summary>The only place that writes to a device (research R-9, R-11 and R-12).</summary>
    public static class ChangeExecutor
    {
        /// <summary>
        /// Carries out a plan and stops at the first failure. Nothing is undone. A cancellation takes effect before the
        /// next request, also before a value is read back; the result of that item is unknown then.
        /// </summary>
        /// <param name="archive">
        /// Receives the copy of the present values before a restore or the changes of an agent. Null only for single changes, or when the user has
        /// declined the copy before a restore; then it is not used.
        /// </param>
        /// <exception cref="ArgumentException">The archive is missing, or given for single changes.</exception>
        /// <exception cref="InvalidOperationException">The confirmation was used already, or the session is busy.</exception>
        public static ChangeReport Execute(Confirmation confirmation, ArchiveTarget archive = null, IProgress<OperationProgress> progress = null,
            CancellationToken token = default(CancellationToken))
        {
            if (confirmation == null)
                throw new ArgumentNullException(nameof(confirmation));
            var needsArchive = confirmation.Plan.Kind != ChangeKind.Change && !confirmation.IsCopyDeclined;
            if (needsArchive && archive == null)
                throw new ArgumentException("There is no archive for the copy of the present values.", nameof(archive));
            if (confirmation.Plan.Kind == ChangeKind.Change && archive != null)
                throw new ArgumentException("Single changes do not read what a copy needs.", nameof(archive));
            using (confirmation.Plan.Session.Enter())
            {
                if (!confirmation.TryUse())
                    throw new InvalidOperationException("The confirmation was used already.");
                // Without this decision there is no confirmation.
                confirmation.Plan.Session.IsConverterAccepted = true;
                return new Execution(confirmation, needsArchive ? archive : null, progress, token).Run();
            }
        }

        private sealed class Execution : IProgress<OperationProgress>
        {
            private readonly ArchiveTarget _archive;
            private readonly Confirmation _confirmation;
            private readonly ChangePlan _plan;
            private readonly DeviceSession _session;
            private readonly IProgress<OperationProgress> _progress;
            private readonly CancellationToken _token;
            private readonly ConditionEvaluator _evaluator;
            private readonly List<WriteResult> _results = new List<WriteResult>();

            private ChangeEnd _end = ChangeEnd.Finished;
            private Item _stoppedAt;
            private LocalizedText _condition;
            private PortFailure _portFailure;
            private Reconnection _reconnection;
            private int _done;

            private StepsState _unlock;
            private StepsState _commit;
            private ExchangeResult _stepAnswer;
            private ParameterArchive _saved;
            private IReadOnlyList<Problem> _copyProblems = new Problem[0];
            private Exception _copyError;
            private bool _isCompared;
            private readonly List<VersionDifference> _differences = new List<VersionDifference>();

            public Execution(Confirmation confirmation, ArchiveTarget archive, IProgress<OperationProgress> progress, CancellationToken token)
            {
                _confirmation = confirmation;
                _archive = archive;
                _plan = confirmation.Plan;
                _session = _plan.Session;
                _progress = progress;
                _token = token;
                _evaluator = new ConditionEvaluator(_plan.Description);
                _unlock = _plan.Unlock.Count == 0 ? StepsState.NotNeeded : StepsState.NotSent;
                _commit = _plan.Commit.Count == 0 ? StepsState.NotNeeded : StepsState.NotSent;
            }

            public ChangeReport Run()
            {
                var passwords = _confirmation.TakePasswords();
                CheckNothingChanged();
                SaveCopy();
                if (IsGoingOn && _plan.Unlock.Count > 0)
                    _unlock = Send(_plan.Unlock, passwords, ChangeEnd.UnlockFailed);

                // Communication settings come last, because the device may stop answering at once.
                var ordinary = _plan.Writes.TakeWhile(w => !w.Item.Flags.HasFlag(ItemFlags.Communication)).ToList();
                WriteAll(ordinary);
                if (ordinary.Count > 0)
                {
                    Commit();
                    CompareAll();
                }

                if (ordinary.Count < _plan.Writes.Count)
                {
                    WriteAll(_plan.Writes.Skip(ordinary.Count));
                    if (_reconnection != Reconnection.Now)
                        Commit();
                    if (_commit == StepsState.Done && !IsGoingOn || _commit == StepsState.Done && _reconnection == Reconnection.Now)
                        _commit = StepsState.OnlyBeforeCommunication;
                }

                var isWritten = _results.Any(r => r.State != WriteState.NotAttempted && r.State != WriteState.Refused);
                return new ChangeReport(_plan, _end, _results, _stoppedAt, _condition, _portFailure, _reconnection)
                {
                    Unlock = _unlock, Commit = _commit, StepAnswer = _stepAnswer, Archive = _saved, CopyNumber = _saved?.Versions.Last().Number,
                    CopyProblems = _copyProblems, CopyError = _copyError, Differences = _differences, IsCompared = _isCompared,
                    IsRestartNeeded = _plan.Kind != ChangeKind.Change && _plan.Description.Restore.Restart && isWritten
                };
            }

            private bool IsGoingOn => _end == ChangeEnd.Finished;

            private void WriteAll(IEnumerable<PlannedWrite> writes)
            {
                foreach (var write in writes)
                {
                    if (IsGoingOn && _reconnection == Reconnection.Now)
                        Stop(ChangeEnd.CommunicationChanged, _results.Last().Write.Item);
                    if (IsGoingOn)
                        CheckCondition(write.Item);
                    var isAttempted = IsGoingOn;
                    _results.Add(isAttempted ? Write(write) : new WriteResult(write, WriteState.NotAttempted));
                    if (isAttempted)
                        Advance(write.Item);
                }
            }

            private void Advance(Item item) =>
                _progress?.Report(new OperationProgress(++_done, _plan.Writes.Count + _plan.Compared.Count, item));

            void IProgress<OperationProgress>.Report(OperationProgress value) => Advance(value.Item);

            private void SaveCopy()
            {
                if (!IsGoingOn || _archive == null)
                    return;
                try
                {
                    var saved = _archive.Save(_plan.Copy);
                    _saved = saved.Value;
                    _copyProblems = saved.Problems;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    _copyError = e;
                }

                if (_saved == null)
                    Stop(ChangeEnd.CopyFailed);
            }

            private void Commit()
            {
                if (!IsGoingOn || _plan.Commit.Count == 0)
                    return;
                var state = Send(_plan.Commit, new RawValue[0], ChangeEnd.CommitFailed);
                _commit = _commit == StepsState.Done && state != StepsState.Done ? StepsState.OnlyBeforeCommunication : state;
            }

            /// <summary>Nothing is read back: such registers often do not hold what was written.</summary>
            private StepsState Send(IReadOnlyList<WriteStep> steps, IReadOnlyList<RawValue> passwords, ChangeEnd failure)
            {
                var asked = 0;
                for (var i = 0; i < steps.Count; i++)
                {
                    var step = steps[i];
                    var answer = _session.WriteStep(step, step.Ask == null ? step.Value : passwords[asked++], _token);
                    if (answer.Kind == ExchangeKind.Success)
                    {
                        _session.Pause(step.PauseAfterMs, _token);
                        continue;
                    }

                    if (answer.Kind == ExchangeKind.Cancelled) // before the request
                    {
                        Stop(ChangeEnd.Cancelled);
                        return i == 0 ? StepsState.NotSent : StepsState.Unknown;
                    }

                    Stop(answer.Kind == ExchangeKind.PortError ? ChangeEnd.PortError : failure);
                    _portFailure = answer.PortFailure;
                    _stepAnswer = answer;
                    return answer.Kind == ExchangeKind.Refused ? StepsState.Refused : StepsState.Unknown;
                }

                return StepsState.Done;
            }

            /// <summary>Writing one item can change others, also after it was read back.</summary>
            private void CompareAll()
            {
                if (!IsGoingOn || _plan.Compared.Count == 0)
                    return;
                var reading = _session.StartReading(_token, this);
                reading.Read(_plan.Compared);
                if (StopAfter(reading))
                    return;
                _isCompared = true;
                foreach (var item in _plan.Description.Items.Intersect(_plan.Compared))
                {
                    var expected = _plan.PlannedValues.Find(item.Key);
                    if (reading.Unread.TryGetValue(item.Key, out var reason))
                        _differences.Add(new VersionDifference(item.Key, item, DifferenceKind.UnreadInSecond, expected, null, reason));
                    else if (!expected.Equals(reading.Values[item.Key]))
                        _differences.Add(new VersionDifference(item.Key, item, DifferenceKind.Different, expected, reading.Values[item.Key], null));
                }

                if (_differences.Count > 0)
                    Stop(ChangeEnd.DifferencesFound, _differences[0].Item);
            }

            private void Stop(ChangeEnd end, Item item = null)
            {
                _end = end;
                _stoppedAt = item;
            }

            /// <summary>The user confirmed a certain device with certain values, maybe minutes ago.</summary>
            private void CheckNothingChanged()
            {
                var description = _plan.Description;
                var items = _plan.Writes.SelectMany(w => ItemDependencies.OfValue(description, w.Item)).Distinct().ToList();
                var reading = _session.StartReading(_token);
                _session.Identify(reading);
                reading.Read(items);
                if (StopAfter(reading))
                    return;
                if (!IsSameDevice())
                {
                    Stop(ChangeEnd.DeviceChanged);
                    return;
                }

                var values = reading.GetResult();
                var planned = _plan.Overlay(values);
                var converter = new ValueConverter(description);
                // A volatile limit may differ, as long as the new value still fits.
                var changed = items.FirstOrDefault(i => !i.Flags.HasFlag(ItemFlags.Volatile) &&
                                                        !Equals(values.Find(i.Key), _plan.PresentValues.Find(i.Key))) ??
                              _plan.Writes.FirstOrDefault(w => converter.Check(w.Item, w.New, planned).Status != InputStatus.Valid)?.Item;
                if (changed != null)
                    Stop(ChangeEnd.ValuesChanged, changed);
            }

            private bool IsSameDevice()
            {
                var (now, before) = (_session.Identity, _plan.Device);
                return now.Model == before.Model && now.Firmware == before.Firmware && now.Serial == before.Serial &&
                       _session.Compare(null).Checks.Select(c => (c.State, c.Actual))
                           .SequenceEqual(_plan.Identity.Checks.Where(c => c.Rule != null || c.Property == IdentityProperty.FirmwareRange)
                               .Select(c => (c.State, c.Actual)));
            }

            private void CheckCondition(Item item)
            {
                if (item.WriteIf == null)
                    return;
                var reading = _session.StartReading(_token);
                reading.Read(ItemDependencies.OfCondition(_plan.Description, item));
                if (StopAfter(reading))
                {
                    _stoppedAt = item;
                    return;
                }

                var condition = _evaluator.Evaluate(item.WriteIf, reading.GetResult(), item);
                if (condition.State == ConditionState.True ||
                    (condition.State == ConditionState.Unknown && _confirmation.IsUnknownConditionAccepted(item)))
                    return;
                Stop(condition.State == ConditionState.False ? ChangeEnd.ConditionFalse : ChangeEnd.ConditionUnknown, item);
                _condition = condition.Explanation;
            }

            /// <summary>True when the reading ended early, and so the operation too.</summary>
            private bool StopAfter(ItemReading reading)
            {
                switch (reading.End)
                {
                    case ReadEnd.Finished:
                        return false;
                    case ReadEnd.Cancelled:
                        Stop(ChangeEnd.Cancelled);
                        break;
                    case ReadEnd.PortError:
                        Stop(ChangeEnd.PortError);
                        _portFailure = reading.LastFailure.PortFailure;
                        break;
                    default:
                        Stop(ChangeEnd.DeviceLost);
                        break;
                }

                return true;
            }

            private WriteResult Write(PlannedWrite write)
            {
                var item = write.Item;
                var answer = _session.Write(item, write.New, _token);
                switch (answer.Kind)
                {
                    case ExchangeKind.Cancelled: // before the request
                        Stop(ChangeEnd.Cancelled, item);
                        return new WriteResult(write, WriteState.NotAttempted);
                    case ExchangeKind.Refused:
                        Stop(ChangeEnd.WriteFailed, item);
                        return new WriteResult(write, WriteState.Refused, answer);
                    case ExchangeKind.PortError:
                        Stop(ChangeEnd.PortError, item);
                        _portFailure = answer.PortFailure;
                        return new WriteResult(write, WriteState.Unknown, answer);
                }

                _session.Pause(item.PauseAfterMs, _token);
                var reading = _session.StartReading(_token);
                reading.Read(new[] { item }); // sends nothing for a write-only item
                var held = reading.GetResult().Find(item.Key);
                var isCommunication = item.Flags.HasFlag(ItemFlags.Communication);
                if (isCommunication)
                    _reconnection = reading.IsAnswered ? Reconnection.Later : Reconnection.Now;

                var state = GetState(write, answer, reading, held, isCommunication);
                if (state != WriteState.Written && state != WriteState.NotVerified)
                {
                    if (!StopAfter(reading))
                        Stop(ChangeEnd.WriteFailed);
                    _stoppedAt = item;
                }

                return new WriteResult(write, state, answer, held);
            }

            private WriteState GetState(PlannedWrite write, ExchangeResult answer, ItemReading reading, RawValue held, bool isCommunication)
            {
                // What a converter tells afterwards may come from its memory (FR-021e of feature 004).
                if (answer.Kind == ExchangeKind.InvalidAnswer && !_session.IsProvedByReading || answer.Kind == ExchangeKind.NoAnswer && _plan.Attempt.Adapter.IsConverter)
                    return WriteState.Unknown;
                if (held != null)
                    return held.Equals(write.New) ? WriteState.Written : WriteState.Different;
                if (answer.Kind != ExchangeKind.Success)
                    return WriteState.Unknown;
                // An accepted communication setting often ends the connection.
                var isSilent = reading.End == ReadEnd.Finished && !reading.IsAnswered;
                return write.Item.Access == Access.Write || (isCommunication && isSilent) ? WriteState.NotVerified : WriteState.Unknown;
            }
        }
    }
}
