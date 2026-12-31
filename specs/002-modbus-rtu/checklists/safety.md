# Safety Review: Modbus RTU Communication

**Purpose**: review of the write paths with Principle I of the [constitution](../../../.specify/memory/constitution.md)
**Reviewed**: 2026-12-28, phases 1 to 7, by Claude (AI) together with the implementation; no independent person has reviewed it yet
**Method**: reading `ChangePlanner`, `ChangePlan`, `Confirmation`, `ChangeExecutor`, `DeviceSession` and `ModbusMaster`, and breaking
the rules in temporary copies: each of 84 changes made at least one test fail, and the unchanged copy passed

## Principle I

- [x] Reading, backup, comparison and search write nothing: only `ChangeExecutor` calls the writing methods, and the simulated device
  counts writes. A description cannot ask for a write in order to read.
- [x] A write needs a `Confirmation`, which only `ChangePlan.Confirm` makes, and which works once and in its session
  (`NoOtherPublicWayToAWrite`, `ConfirmationWorksOnce`). The plan has the device, the interface, the address and every change with the
  present and the new value.
- [x] A known mismatch of the model or of the firmware range blocks. An unknown identity needs "model confirmed", another serial number
  or firmware needs "other device accepted". The identity is read again just before the first write.
- [x] Every value is checked against type, range, step and options, together with the other planned values. Invalid values are excluded
  with the reason, never corrected.
- [x] Read-only items are never written. Dangerous, communication and device-specific items are restored only when chosen explicitly, and
  secret items never.
- [x] A condition such as "stopped" is read immediately before each write. False stops the operation; unknown stops it unless the user
  accepted it for this item.
- [x] Only registers of the plan are written: chosen items, and in a restore the unlocking and commit steps of the description, which the
  plan shows.
- [x] The present values are saved before a restore. Without a saved copy nothing is written, unless the user declined it.
- [x] Every value is read back. A missing or damaged answer and an unreadable item give "unknown", never "written".
- [x] A write is sent once. The first failure ends the operation, and the report names the item, the cause, and the state of every item.
  A cancellation between any two requests gives the same report.

## Input registers and coils (added 2026-12-31, by Claude (AI), not reviewed by an independent person)

- [x] Functions 01 and 04 only read. The only function that writes is still 06, and only holding registers (`RegisterCodec.CanWrite`); there is no code that
  switches a coil.
- [x] A value of one area is never taken for the same number of another one: areas are read separately (`AreasAreNeverReadTogether`), and an answer must have the function of
  the request (`AnswerOfAnotherAreaIsNotAccepted`, `ALateAnswerIsNotTakenForAnotherArea`).
- [x] An echo cannot pass for an answer (`NoAnswerWithCoilsIsAsLongAsItsRequest`, `EveryReadIsRepeatedAndSkipsAnEcho`).

## What remains

These points cannot be closed by this library or are left to later features.

- **Showing**: the library offers the target, the changes, the exclusions and the additional steps as data. The user interface has to show
  them before it calls `Confirm`.
- **Descriptions**: a register that starts, stops or resets the equipment is recognized only if the description marks it. A description
  with a missing mark or a wrong limit is as dangerous as before; hence `verified`.
- **Time between check and write**: the equipment can start between the reading of the condition and the write, a few hundredths of a
  second later. Modbus has no way to exclude it.
- **After a stop**: values that were written stay, and a device that was unlocked stays unlocked. The report tells both.
- **Handlers**: an exception thrown by a handler of `FrameRecord.Added` or by `IProgress` ends the operation without a report. The user
  interface must not let one escape; [device-api.md](../contracts/device-api.md) says so.
- **Hardware**: nothing was tried with a real adapter or device. The hardware checklist of Principle VII is due before a release.
