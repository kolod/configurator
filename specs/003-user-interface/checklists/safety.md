# Safety Review: User Interface

**Purpose**: review of the write paths with Principle I of the [constitution](../../../.specify/memory/constitution.md)
**Reviewed**: 2026-12-28, phases 1 to 9, by Claude (AI) together with the implementation; no independent person has reviewed it yet
**Method**: reading `Workspace`, `DeviceWorker`, `MainForm`, `WritePlanDialog`, `ChangeValueDialog` and the changes of this feature in
`ChangePlanner`, `ChangePlan` and `ChangeExecutor`; inspecting the references of the built program; and breaking the rules in a temporary
copy. The first run of 55 violations showed three gaps in the tests (see below); now each of them makes at least one test fail, and the
unchanged copy passes

The review of the library is in [002](../../002-modbus-rtu/checklists/safety.md). This one covers what the window adds: who can start a
write, what the user sees before, and what happens at the end.

## Principle I

- [x] **Reading does not write.** Connecting, showing, comparing and loading from the device send only function 03. Planning a change or a
  restore writes nothing either (`NothingIsWrittenBeforeTheConfirmation`).
- [x] **One way to a write.** `DeviceWorker.Execute` is the only caller of `ChangeExecutor` and needs a `Confirmation`. The program is not in
  `InternalsVisibleTo` and refers neither to the session nor to the executor (`TheProgramUsesOnlyPublicMembersOfTheLibrary`).
- [x] **Shown before the first byte.** Both dialogs name the device, the port and the address, and every parameter with the present and
  the new value. A restore also shows what is left out and why, and the unlocking and commit steps.
- [x] **Explicit confirmation.** Nothing is ticked in advance, "Write" is disabled until every needed decision is made, and "Cancel" is
  preselected, also for Enter and Esc (`NothingIsDecidedInAdvance`, `EnterAndEscWriteNothing`, `EveryNeededDecisionIsTicked`).
  A consent to a condition is dropped when the parameters it was given for change.
- [x] **Only what was confirmed.** A confirmation works only in its connection and, for a restore, for the chosen version. An online entry
  never writes by itself: each one has its own question. Changes that are not saved cannot be loaded into the device.
- [x] **The right device.** A known mismatch blocks. An unknown identity has to be confirmed. After "connect again" another device empties
  the values shown. A file with another description, even with one other byte, ends the connection, after a question.
- [x] **Valid values.** Entries are checked against type, limits, step and options, never rounded, and a refused one stays in the editor
  with the reason. A limit that another parameter holds is read again for the plan.
- [x] **Read-only and marked parameters.** Read-only ones cannot be edited. Dangerous, communication and device-specific ones are left out
  of a restore until the user includes them; a single change of one shows its mark. Secret values are never restored.
- [x] **Running equipment.** The condition is read immediately before each write by the library. If it cannot be read, the dialog asks.
- [x] **No side effects.** The window has no command that starts, stops or resets a device. Unlocking and commit steps come from the
  description and are shown.
- [x] **Copy first.** A restore saves the present values in the open file. "Do not save the present values first" is not ticked, and without
  a saved copy nothing is written.
- [x] **Results.** Every value is read back. The report has every parameter, also after a failure, a loss or a cancellation. A single
  change needs no dialog if it succeeded; every other result is shown in one.
- [x] **Cancellation.** Esc and "Cancel" work between any two requests. Closing the window or disconnecting while writing finishes the
  present request, shows the report and only then releases the port.
- [x] **Nothing is forgotten.** What was changed singly in the device and not loaded is named before disconnecting, closing, opening
  another file, and after a loss.

## Gaps found by breaking the rules

All three were gaps in the tests, not in the program. Tests were added or corrected.

- After a cancelled loading, the changed values that had not been read could have been forgotten.
- A large file read on the thread of the window would not have been noticed: the measurement saw no pause at all.
- Some violations made tests wait for ever instead of failing.

## What remains

- **Task manager**: if the program is ended there, writing stops after the present request at the latest, and there is no report. Values
  written before stay; the copy of the present values is in the file.
- **Descriptions**: a missing mark or a wrong limit in a description is as dangerous as before. The status line and the choice of a
  description show "not verified".
- **Confirming without reading**: the dialogs show everything, but no program can make sure that it is read.
- **Hardware**: nothing was tried with a real adapter or device. The checks "By hand" in the [quickstart](../quickstart.md) are due before
  a release (T066).
