# Data Model: Modbus RTU Communication

Types of feature 001 are used unchanged unless [format-additions.md](contracts/format-additions.md) says otherwise.

## Entities

| Entity | Fields | Rules |
|--------|--------|-------|
| SessionOptions | timeout, repetitions | timeout 50–60,000 ms, default from the description; repetitions 0–10, default 2 |
| DeviceSession | description, attempt, echo mode, identity, frame record | one user at a time; disposing releases the port |
| ExchangeResult | kind, registers, code, answer bytes | kind: Success, Refused, NoAnswer, InvalidAnswer, PortError, Cancelled |
| PortFailure | NotFound, InUse, AccessDenied, Removed, Other + system code | Windows reports most ports in use as AccessDenied, so its text says that too |
| FrameRecord | time, direction, bytes, hidden | data **and CRC** of secret items and passwords are hidden, because the CRC reveals the data; newest 10,000 frames |
| SearchResult | end (Finished, Cancelled, NoPort, NotSearchable), numbers of devices and attempts, unusable ports, frame record | replaces FindResult; see the [data model of feature 003](../003-user-interface/data-model.md); NoPort: no port could be used at all |
| ReadOutcome | version (draft), end (Finished, Cancelled, DeviceLost, PortError), number unsupported | draft of `ValueVersion`, origin `device` |
| ChangePlan | kind (Change, Restore), device, identity result, steps, exclusions, unlock and commit steps, needed decisions, blocking reasons | immutable; belongs to one session |
| PlannedWrite | item, present value, new value, condition state | present ≠ new; condition state: None, True, Unknown, or FalseUntilWritten (see below) |
| Exclusion | item, reason | see below |
| Decisions | model confirmed, other device accepted, unknown conditions accepted, incomplete copy accepted, copy declined, passwords | each is needed only if the plan asks for it; unknown conditions are accepted for the items the plan names |
| Confirmation | plan, decisions | made only by `ChangePlan.Confirm`; usable once |
| ChangeReport | end, result per item, commit state, number of the saved copy, differences of the final comparison, reconnect needed, restart needed | complete after every kind of end; `end` tells the cause of a stop, including a condition that became false or unknown |

**Exclusion reasons**: ReadOnly, Volatile, Dangerous, Communication, DeviceSpecific, NoValueInVersion, PresentValueUnknown,
NotWritableByFunction06, InvalidValue, UndeterminedValue, ConditionNotMet (with the condition), UnknownItem, Secret. Equal values are counted, not listed as exclusions.
Dangerous, Communication and DeviceSpecific can be chosen explicitly. For single changes naming the item is this choice, and only
ReadOnly, Volatile, PresentValueUnknown, NotWritableByFunction06, InvalidValue, UndeterminedValue, ConditionNotMet and UnknownItem apply. An excluded
value is no limit and no condition for the others, so the rest is checked again after every exclusion.

**Blocking reasons** (no confirmation possible): IdentityMismatch, ReadingInterrupted (the present values were not read to the end), NothingToWrite, UnlockNotPossible, CommitNotPossible, OtherDescription,
EchoModeUnknown.

**Identity**: decided from the single checks of `IdentityResult`, not from its overall state.

| Check | Known difference | Cannot be determined |
|-------|------------------|----------------------|
| `Rule`, `FirmwareRange` (description) | IdentityMismatch | decision "model confirmed" |
| `Model` (restored version) | IdentityMismatch | decision "model confirmed" |
| `Firmware`, `Serial` (restored version) | decision "other device accepted" | shown only |

- Restored items without a present value are excluded: a difference could not be shown to the user.
  Write-only items are an exception: they are planned with "not readable" as the present value.
- OtherDescription: the version has another description identifier. Another revision is allowed, because raw values keep
  their meaning by item; items unknown to the description are listed as UnknownItem.
- ConditionNotMet: the condition is false when it is the turn of the item, that is with the present values and the planned values that are
  written before it. If it is false now and true then, the item is planned as FalseUntilWritten. All are checked again just before the write.
- A value that is equal to the present one is counted, whatever its marks are. Volatile items without a value in the version are not
  mentioned. The reasons that no choice can change (Volatile, ReadOnly, Secret, NoValueInVersion, NotWritableByFunction06) come first.
- "copy declined" is never in the needed decisions: it takes the place of the archive, and of "incomplete copy accepted".
- EchoModeUnknown: no request of this session has had a valid answer or a refusal yet (R-4).

## Item access

| Item | Read | Write |
|------|------|-------|
| 16-bit integer, `bits16` in `holding` | yes | yes |
| 32-bit, `float32`, text | yes, in one request | no |
| bool in a register, 8-bit | yes | no: the rest of the register would be rewritten |
| any in `input` | yes, with function 04, otherwise as in `holding` | no |
| bool in `coil` | yes, with function 01 | no |
| bool in `discrete` | no: `unsupported` | no |

Items of different areas are never read in one request, and a secret register hides only the same number of its own area.

A text or value longer than `maxRegisters` cannot be read in one request and is `unsupported` as well.

## States of an execution

```text
plan ──Confirm──> confirmation ──Execute──> recheck ──> copy ──> unlock ──> write items ──> commit
                                              │          │         │            │             │
                                              └──────────┴─────────┴── stop ────┘        final comparison
                                                                        │                     │
                                                                        │          communication settings, commit
                                                                        └──────> report <─────┘
```

- Before the first item is written, every stop leaves the parameters unchanged; an unlocking step may have been sent, and the
  report says so.
- The states of unlocking and commit are NotNeeded, NotSent, Done, Refused, Unknown and OnlyBeforeCommunication (commit was carried out after
  the ordinary values, but not after the communication settings).
- Differences found by the final comparison stop the operation, so communication settings are not written then.
- A stop while writing items: the commit step is **not** sent, and the report says so.
- Unlocking, commit, the copy and the final comparison belong to a restore; a single change does without them.
- The recheck covers identity, the planned items and the items that hold their limits and scales. A volatile one may differ as long as the
  new values are still valid.
- After a communication setting `reconnect needed` is Now (the device does not answer any more) or Later (it still answers with the old
  settings).
- A cancellation takes effect before the next request, whichever it is. A request that was sent is finished first. If the read back
  of an item is cancelled, its result is `unknown`, except after a refusal, which needs no read back.

## Reading

1. Identification items, then all items except volatile, write-only and unsupported ones, in blocks (R-6), and after these the volatile
   ones in blocks of their own. The copy before a restore is read in the same way and holds them too.
2. Every request without an answer after all repetitions counts. After 3 in a row the reading ends as DeviceLost, and the rest is
   `timeout`. Any valid answer or refusal starts the count again. If the third one asks for a volatile item, the request that was answered
   last, but none for a secret, is repeated once before; an answer starts the count again.
3. After a joint request without an answer its first item is read alone. If that is answered, the other items are read alone too, and
   no more joint requests are made in this reading. If not, all items of the block are `timeout`; those of a block of volatile items
   only if the device does not answer the check of step 2 either, otherwise they are read alone.
4. An invalid answer after all repetitions: `invalid-response`. After an invalid answer to a joint request its items are read alone,
   because a refusal in a form that the description does not explain looks like this. A port error ends the reading; the rest is `timeout`.

## Safety rules and their tests

| Rule | Where enforced | Test |
|------|----------------|------|
| Reading never writes | `DeviceReader`, `DeviceFinder` have no access to the write method | simulated device counts writes |
| No write without confirmation | `ChangeExecutor.Execute(Confirmation)` | no other public path to a write (reflection test) |
| Identity mismatch blocks | plan and recheck | device exchanged between plan and execution; other model than the version |
| Other serial number or firmware needs a decision | plan | replacement device without the decision |
| No write while the echo mode is unknown | plan and master | write as the first request of a session |
| Condition before each write | plan and executor | equipment runs at planning; starts, or its state becomes unreadable, after the third write |
| Values never corrected | planner | out of range, between steps |
| Read-only and marked items excluded | planner | every flag |
| Copy before a restore | executor | archive that cannot be written |
| Read back | executor | device that limits the value |
| A write is never repeated | master | silent device receives exactly one request |
| Stop at the first failure | executor | every row of R-11 |
| No commands as a side effect | only plan steps are written | list of all registers written |
| Passwords nowhere | frame record, report, archive | search for the bytes and the text |
