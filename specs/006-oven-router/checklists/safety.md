# Safety Review: OVEN Protocol through the Router

**Purpose**: review of the new way to the line with Principle I of the [constitution](../../../.specify/memory/constitution.md)
**Reviewed**: 2026-12-31, by Claude (AI) together with the implementation; no independent person has reviewed it yet
**Method**: reading the changed classes and running the tests with real network connections within one computer and simulated devices

The reviews of the [router](../../004-modbus-router/checklists/safety.md) and of the [protocol](../../005-oven-protocol/checklists/safety.md) still
apply. This one is about their combination.

## What can get to the line

- [x] Function 109 takes exactly one intact request frame. Every shortened frame, one changed character at every position, two frames, and
  bytes before or after are refused (`WrongOvenRequestsAreRefusedAndNeverSent`). There is no function for arbitrary data.
- [x] Each function refuses frames of the other protocol, so the router never judges an answer by the wrong rules.
- [x] The frame goes to the line exactly as it came and once; the router has no repetition of its own.
- [x] There is still one way to a write. `ChangeExecutor` calls the driver, and the line gets the frame from there, directly or through the router.

## A write whose result is not known

- [x] Whatever message is the last one before the network breaks, in both directions of the connection, the report agrees with the device, no write is
  sent twice, and none is sent after the report (`ReportAgreesWithTheDeviceWhereverTheConnectionBreaks`).
- [x] A late acknowledgement looks like the answer to the reading after it. The router waits until the line is silent, by its own clock;
  a value that the device did not take is reported as different (`ALateAcknowledgementIsNoProof`).
- [x] A damaged acknowledgement, which is usual with a TPM138, leads to the same reports as with a direct connection, also with an
  echo of the adapter and with disturbances (`GivesTheSameAsADirectConnection`).
- [x] Validity and withdrawal of a request do not depend on the protocol; it is the same code as for Modbus.

## Others at the end of the connection

- [x] An older router refuses the function and sends nothing. The first request is always a read, so this is known before any write
  (`AnOlderRouterIsTold`).
- [x] Converters of other manufacturers are refused by the library for every attempt, also for a saved one, and the dialog does not ask for
  an agreement (`NoConverterIsPossible`, `OvenDoesNotWorkWithAConverter`).
- [x] Key, encryption and "one main program at a time" are unchanged.

## What remains

- **Hardware**: searching, connecting and reading were tried on 2026-12-31 with a real TPM138 behind a router that called over the internet: 246 values,
  the same as with a direct connection, in 36 s; then five writes, each sent once and proved by reading back. A restore and a broken connection were not; the steps are in the [quickstart](../quickstart.md).
- **Older router**: tried with a rebuilt one of the tests, which answers as the published contract demands, not with the old program itself. Step 1
  of the quickstart does that.
