# Contract: Library Surface for Devices

Signatures are indicative; names and responsibilities are binding. Every operation is a blocking method with a `CancellationToken`;
long ones report `IProgress<OperationProgress>` (done, total, current item or attempt).

| Member | Responsibility |
|--------|----------------|
| `SerialAdapters.GetPresent()` | present ports as `AdapterInfo` |
| `DeviceSession.Open(description, attempt, options)` | opens the port and reads the identification items; a failure is a result with its code, not an exception |
| `session.Identity`, `session.Compare(savedIdentity)` | what the device tells; `IdentityResult` of feature 001 |
| `session.Frames` | frame record and an event for new frames |
| `DeviceFinder.Find(description, savedConnection, adapters)` | first attempt with a valid answer, as an open session, or the end reason |
| `DeviceReader.ReadAll(session, created, program)` | `ReadOutcome` with a draft version |
| `DeviceReader.Read(session, items)` | some items, also volatile ones, for conditions and screens |
| `ChangePlanner.PlanChanges(session, newValues)` | plan for values chosen by the user |
| `ChangePlanner.PlanRestore(session, version, include)` | plan for a version; reads all present values; `include` names marked items chosen explicitly |
| `plan.NeededDecisions`, `plan.Blocks` | what the user must decide; why nothing can be written |
| `plan.Confirm(decisions)` | `Confirmation`, or the missing decisions |
| `ChangeExecutor.Execute(confirmation, archive)` | carries out the plan and returns `ChangeReport`; `archive` receives the copy and may be missing only for single changes or with "copy declined" |
| `DeviceText.Get(code, language)` | localized text of every result code, exclusion, block and decision |

- Errors of the device, line and port are results. Exceptions are for wrong use: a disposed session, a second call at the same time, a used
  confirmation.
- `ChangeReport` is returned also after a cancellation, a lost device and a failed copy.
- The writing method of the master is internal and called only by `ChangeExecutor`.
- The copy is saved with the origin `before-restore`. If the present values were read incompletely, this is a needed decision.
- Passwords are passed in `Decisions` and are not kept after `Execute`.
