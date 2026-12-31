# Research: Modbus RTU Communication

"Capture" means the private USB captures of the manufacturer's program with a real converter (38400 8N1).
"Manual" is the MICNO KE300X/KE300B user manual.

## R-1 Serial port

**Decision**: a small class over Win32: `CreateFile` (exclusive, synchronous), `SetCommState`, `SetCommTimeouts`,
`ReadFile`, `WriteFile`, `PurgeComm`, in a `SafeFileHandle`. Read timeouts: `ReadIntervalTimeout` and
`ReadTotalTimeoutMultiplier` = `MAXDWORD`, constant = 50 ms, so a read returns as soon as any byte is there and
waits at most 50 ms otherwise. A write timeout is set too. All DCB flags are set explicitly; DTR and RTS are on,
flow control is off.

**Rationale**: `System.IO.Ports.SerialPort` runs a background thread and is widely reported to hang in `Close` or
to throw from the finalizer when a USB adapter is unplugged; .NET Framework 4.7.1 improved only the exceptions of
that thread. The synchronous handle has no thread; removal shows as an error of the next call. The constitution
allows P/Invoke.

**Alternatives**: `SerialPort` with `BaseStream` (same thread and finalizer); overlapped input and output (needed only for
reading and writing at once, which Modbus RTU never does).

**Open until hardware is used**: a driver that ignores this combination of timeouts would return early; the loop then
waits 1 ms between empty reads, so it stays correct.

## R-2 End of an answer

**Decision**: the length is computed from the request and the first bytes: function 03: 5 + 2 × registers; function
06: 8; exception: 5. The answer is complete when that many bytes with a correct CRC are there; otherwise waiting goes
on until the timeout. The silent interval is kept before each request, not used to detect the end.

**Rationale**: USB adapters deliver bytes in packets several milliseconds apart, so Windows programs cannot see the 1.5 and
3.5 character gaps. The interval before a request is 3.5 characters, or 1.75 ms above 19200 bit/s, as in the
specification, and at least `pauseMs`.

**Alternatives**: end by silence: slower and wrong for split packets.

## R-3 Late answers

**Decision**: input is discarded before each request. A repetition sends the same request, so a late answer to it is still
right. After an exchange in which any attempt had no valid answer, the line is drained for one more timeout before a
*different* request.

**Rationale**: an answer to a read (functions 01, 03 and 04) does not contain the register number. Without the rule, a late answer of
one parameter could be taken for the value of the next.

## R-4 Echo of the request

**Decision**: whether the adapter returns the request is found out by the first exchange with function 03 that has a
valid answer or a refusal, and is kept for the session. Until then the master refuses to write, and a plan is blocked. In echo mode the bytes of the request must come first and
are removed.

**Rationale**: the correct answer to function 06 is identical to the request. Without knowing the mode, an echo would
look like a successful write to a silent device. Reading back is a second protection.

## R-5 Non-standard refusal

**Decision**: an optional `errorAnswer: { register, codes }` of the `modbus-rtu` interface. An answer with function 06 and that
register is a refusal with a named code, for reads and writes. Without the field it is an unexpected answer.

**Rationale**: capture: `01 06 F0 00 00 01 7B 0A` is answered by `01 06 80 01 00 06 71 C8`; the manual lists codes 0 to 8 for
address 8001. The behaviour is data of the device, so it belongs in the description (Principle III).

## R-6 Joint reading

**Decision**: items without gaps between their registers are joined up to `maxRegisters`; a value is never split; items on the
same register share it; a secret item is read alone. After a refusal of a joint request its items are read one by one, and
the following blocks stay joined. After silence the first item is tried alone: if it is answered, the device ignores joint requests,
and the rest of the reading is done one by one; if not, the silence counts towards a lost device.

**Rationale**: the capture shows single reads of parameters and one joint read of 8 monitoring registers, so joint reading
of parameters is probable but not proven; the fallback covers it. Each request costs about 60 to 110 ms in the capture,
mostly pauses.

## R-7 Parameters that cannot be reached

**Decision**: a new reason `unsupported` for items in areas that the program does not read (since R-17 only `discrete`). Such a version is incomplete.

**Rationale**: `rejected` would blame the device, and silence would break "marked as incomplete".

## R-8 Confirmation

**Decision**: `ChangePlanner` creates an immutable plan; `plan.Confirm(decisions)` gives a one-time `Confirmation`; the executor
accepts nothing else. Decisions that the plan demands (unknown identity, other device than the saved one, unknown condition, incomplete or no copy, passwords) are
explicit; if one is missing, `Confirm` fails and names it.

**Rationale**: the safety rule cannot be forgotten by a later screen.

## R-9 Order of a restore

**Decision**: (1) read identity, the present values of the planned items and the values of their limits and scales again; any change since the plan stops before
writing; (2) save the copy; (3) unlock; (4) write items by `order`, then file order, each with its condition read just before
and its value read back after; a condition that is false, or unknown without an accepted decision for that item, stops before the write; (5) commit; (6) read all restorable items of the version, also those that were equal before, and compare; (7) communication settings,
if chosen, and commit again if the device still answers.

**Rationale**: the user may look at the plan for minutes. The check is made once at the beginning, because writing one parameter
can legitimately change others (manual: the unit of time changes the times). Communication settings come after the comparison,
because the device may stop answering at once.

**Alternatives**: writing everything as the manufacturer's program does (320 writes in 49 s): wears the memory and hides
what changed.

## R-10 Limits during a restore

**Decision**: values are checked against the present values overlaid with all planned values. An item whose write condition is
false at its turn (present values and those written before it) is excluded as ConditionNotMet, so that a mode that the same plan switches off
does not stop the restore in the middle. A value that is invalid or cannot be
decided is excluded and listed. An intermediate state that the device refuses stops the restore; the order in the description
is the means to avoid it (the capture shows seven limiting parameters written first).

## R-11 Result of a write

| Answer | Read back | Result |
|--------|-----------|--------|
| repeats address and value | equal | written |
| repeats address and value | other value | different |
| repeats address and value | no value | unknown |
| repeats address and value | write-only item | not verified |
| exception or `errorAnswer` | not needed | refused, with code |
| none | equal | written |
| none | other value | different |
| none | no value | unknown |
| anything else | any | unknown, with the content of the answer and the value held |

"No value" includes a cancellation before the read back. Everything except written and not verified stops the operation.

## R-12 Communication settings

**Decision**: written last. If the device stops answering afterwards, the result is "not verified", the rest is not attempted, and
the report asks to connect again with the new settings.

**Rationale**: descriptions do not say which parameter is the speed, and devices differ in when it takes effect. FR-025 allows
telling the user.

## R-13 Threads and time

**Decision**: blocking methods with `CancellationToken` and `IProgress<T>`; the caller chooses the thread. A session is used by one thread
at a time and refuses a second call. A request that was sent is finished (at most one timeout) before a cancellation takes effect;
no further request follows, not even a read back, as Principle I requires cancellation between any two requests. Time comes from an
internal clock interface, virtual in tests.

## R-14 List of adapters

**Decision**: SetupAPI, class "Ports", present devices: `PortName`, friendly name, hardware identifiers, device instance. A USB serial number
is accepted only if the last part of the instance contains no `&` (Windows makes such parts up). FTDI instances
(`FTDIBUS\VID_0403+PID_6001+A10XYZ12A\0000`) carry it in the third part, with a channel letter that is removed. For a composite device
(`MI_xx`) the parent is asked. Bluetooth and built-in ports have no identifiers.

**Rationale**: WMI is slow and may be disabled. The CH340 of the capture reports no serial number, so the search is
the normal case for it.

## R-15 Tests without publishing private data

**Decision**: the repository contains a fictional converter with about 350 parameters, frames from the manual, and single captured
frames without user data. A further test replays the private capture and values if `devices/GMTCNT/` exists on the computer, and is
shown as skipped otherwise.

## R-16 Restoring to a replacement device

**Decision**: a known difference of the description's rules, the firmware range or the saved model blocks; a different serial
number or firmware needs its own decision. The copy goes to the same archive with the identity of the new device.

**Rationale**: replacing a failed device is the main use of a backup, and the new one always has another serial number. The
constitution blocks a mismatch with the description. A different model blocks too, because one description may cover several
power ratings. A separate archive would split the history of one place in the installation.

## R-17 Input registers and coils

**Decision** (2026-12-31): functions 04 and 01 are used for reading, chosen by the `area` of the address. Coils are asked for in groups of at most 16.

**Rationale**: a TPM138 gives its measured values, their error codes and the state of its outputs only with these functions. The rules for late
answers, repetition and secret values are those of function 03, because these answers do not name their register either. The answer about 17 to 24
coils has 8 bytes like its request, and with an address from 0x0300 to 0x03FF also the same form, so an echo could pass for an answer.

**Limits seen on the device**: it answers function 01 with 0 also for coils that do not exist, so "off" proves nothing about the presence of an output.

**Rejected**:
- *Function 05 (write a coil)*: in a TPM138 it switches outputs, which FR-026 forbids; its command to change to the OVEN protocol is refused by the device.
- *Function 02*: no device at hand needs it (Principle VIII).
- *Function 16*: the TPM138 does not write with it, but answers with its name and version. Using that to identify the model would be a special rule
  for one device.
