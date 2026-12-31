# Safety Review: OVEN Protocol

**Purpose**: review of the write paths with Principle I of the [constitution](../../../.specify/memory/constitution.md)
**Reviewed**: 2026-12-30, by Claude (AI) together with the implementation; no independent person has reviewed it yet
**Method**: reading the new classes and running the tests with a simulated device that behaves like the TPM138 in the captures

The review of [feature 002](../../002-modbus-rtu/checklists/safety.md) still applies: planning, confirmation, execution and report are the
same code. This one is about what is new.

## Principle I

- [x] There is still one way to a write. `ChangeExecutor` calls `DeviceSession`, this calls the driver of the protocol, and only the
  driver calls its master (`NoOtherPublicWayToAWrite` names every step). None of these classes is public.
- [x] Reading and searching send only frames with the bit of a read request (`EveryValueIsReadFromItsChannel`, `OvenSearchTests`).
- [x] A write is sent once, also after a damaged acknowledgement, which is usual with this device.
- [x] "Written" always means that the device was read afterwards and holds exactly the value sent, including its decimal point. With this
  protocol a damaged or wrong acknowledgement does not prevent that, because the value read back is the proof; an unreadable value
  gives "unknown" and another one "different" (`ResultFollowsWhatTheDeviceHolds`, 14 cases).
- [x] A late acknowledgement looks exactly like the answer to the reading that follows. The program waits until the line is silent; tried
  with delays from 200 to 700 ms around the time limit of 300 ms while the device held another value.
- [x] An echo of the adapter looks exactly like the acknowledgement. Nothing is written before a read has shown whether there is an echo.
- [x] A refusal ends the operation. Its form follows the description of the manufacturer.
- [x] Unlocking and commit steps, which cannot be read back, still need an intact acknowledgement; without it the operation stops.

## Wrong channel, wrong device

- [x] A channel cannot lie outside its device: `index` must be smaller than `addresses.step`, which is checked when the description is read.
- [x] Other addresses than base addresses are refused by the dialog, the search, the connection, and the proposal of a saved connection. Otherwise the
  channels would be shifted, and a value would get to another logic unit.
- [x] The last device must have all its addresses below 256; the calculation cannot wrap around to address 0.

## Wrong value

- [x] A number that the device cannot show is refused with the nearest possible ones; nothing is rounded (`NothingIsRounded`).
- [x] 155 and 155.0 are different in comparisons, versions and the reading after a write.
- [x] Each damaged character of a frame is noticed (`EveryDamageIsNoticed` changes every one to every other value).
- [x] Types whose form for writing is not known (`float32`, `text`) can be described only with `access: read`.
- [x] The frames of all kept parameters are byte for byte those of the manufacturer's program. This comparison found the wrong name of one
  parameter: `DP__`, not `DP_`.

## Routers

Since [feature 006](../../006-oven-router/checklists/safety.md) the router of this project is allowed; the following holds for converters.

- [x] The protocol cannot be combined with a router or converter: the attempt is refused by the library, and the dialog sends nothing.

## What remains

- **Hardware**: this program has written five values to `C.SP` and `HYSt` of logic unit 1 of a real TPM138 on 2026-12-31. Each acknowledgement was damaged,
  each value was read back as sent, and no other setting changed. A restore and the other channels were not tried. The steps are in the [quickstart](../quickstart.md); until then the description
  has `verified: false`.
- **Refusal**: seen since for reading (`rEAd`, code `0B`) and for writes (codes `41`, `42`), in the expected form. If a device refuses in another form, the result is "different" or "unknown" and the operation
  stops as well.
- **Very late acknowledgement**: one that comes after the program has already begun to read cannot be told from an answer. A
  real device needed 47 to 94 ms; the time limit is 300 ms.
- **Network settings** are only read, so the program cannot cut its own connection.
