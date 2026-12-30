# Contract: Library Surface for Devices

Signatures are indicative; names and responsibilities are binding. Every operation is a blocking method with a `CancellationToken`;
long ones report `IProgress<OperationProgress>` (done, total, current item or attempt).

| Member | Responsibility |
|--------|----------------|
| `SerialAdapters.GetPresent()` | present ports of this computer as `AdapterInfo`; those of a router have an `AdapterInfo.Route` |
| `ConnectionAttempt.Manual(definition, settings, adapter)` | public way to make an attempt from settings entered by the user; the constructor stays internal |
| `SessionOptions(timeoutMs, repetitions)` | timeout and repetition of readings; missing values come from the description and the defaults |
| `DeviceSession.Open(description, attempt, options)` | opens the port and reads the identification items; a failure is a result with its code, not an exception |
| `session.Identity`, `session.Compare(savedIdentity)` | what the device tells; `IdentityResult` of feature 001 |
| `session.Frames` | frame record and an event for new frames |
| `DeviceFinder.Find(request, found, progress, token)` | tells `found` about every device that gives a valid answer or a refusal, at once; then `SearchResult`: the end reason, the numbers of devices and attempts and the ports that could not be used. No session stays open; the types are described in the [surface for the window](../../003-user-interface/contracts/workspace-api.md) |
| `DeviceReader.ReadAll(session, created, program)` | `ReadOutcome` with a draft version of everything that can be read, the volatile items last |
| `DeviceReader.Read(session, items)` | `ItemValues`: some items, also volatile ones, for conditions and screens |
| `ChangePlanner.PlanChanges(session, newValues)` | plan for values chosen by the user; volatile items are excluded here too |
| `ChangePlanner.PlanRestore(session, version, created, program, include)` | plan for a version; reads all present values, also the volatile ones, which are also the copy (`created` and `program` are saved with it); `include` names marked items chosen explicitly |
| `ChangePlanner.WithIncluded(plan, include)` | the same restore with another choice of marked items, made from the values that the plan has read, without a request |
| `plan.NeededDecisions`, `plan.Blocks` | what the user must decide; why nothing can be written |
| `plan.Writes`, `plan.Exclusions`, `plan.EqualCount` | what is written, with present and new values; what is not and why; how many values are equal already |
| `plan.Unlock`, `plan.Commit` | the additional writes of a restore, to be shown before the confirmation |
| `plan.PresentValues`, `plan.PlannedValues` | lookups for showing present and new values, because a planned value may be the scale of another one |
| `plan.Confirm(decisions)` | `ConfirmResult`: `Confirmation`, or the missing decisions; a blocked plan throws |
| `plan.ReadPassword(step, text)` | the entered text as the value of an unlocking step that asks, or null if it cannot be sent |
| `ChangeExecutor.Execute(confirmation, archive)` | carries out the plan and returns `ChangeReport` (end, result of every item, unlocking, commit, copy, whether everything was read again, differences, reconnection, restart); `archive` receives the copy and may be missing only for single changes or with "copy declined" |
| `DeviceText.Get(code, language)` | localized text of every result code, exclusion, block, decision, write result and report |

- Through a router or converter ([feature 004](../../004-modbus-router/contracts/routes-api.md)) everything here works in the same way. The
  line is opened by its `AdapterInfo`, not by the name of a port. `PortFailureKind` has two more values: `ConnectionLost` and
  `RouterStopped`; a write without a result is then unknown, as after every port error.
- With a foreign converter the first write in each connection needs one more decision, `ConverterAccepted`. The report tells with
  `IsThroughMemory` that values were read back through a translating converter, which may answer from its memory.
- Errors of the device, line and port are results. Exceptions are for wrong use: a disposed session, a second call at the same time, a used
  confirmation.
- Handlers of progress and of `Frames.Added` are called by the working thread between requests and must not throw: the exception would
  end the operation without its report.
- `ConnectionAttempt.Manual` refuses settings of another interface type, address 0 and addresses above 247. Values outside the search
  ranges of the description are allowed, because the user may know better.
- A search opens a port once and changes its speed and frame in place. A port that cannot be used, or is removed, is left out with its
  failure; if an adapter refuses only some settings, the others are still tried. A device found may be a wrong one: `FoundDevice.Kind` and, after connecting, `Compare` tell.
- `ChangeReport` is returned also after a cancellation, a lost device and a failed copy.
- The writing method of the master is internal and called only by `ChangeExecutor`.
- The copy is saved with the origin `before-restore`. If the present values were read incompletely, "incomplete copy accepted" is a needed
  decision. `archive` may hold versions of the device that was replaced.
- Passwords are passed in `Decisions` and are not kept after `Execute`.
