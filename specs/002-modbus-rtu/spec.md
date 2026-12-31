# Feature Specification: Modbus RTU Communication

**Feature Branch**: `002-modbus-rtu`

**Created**: 2026-12-28

**Status**: Draft

**Input**: User description (translated from Ukrainian): "Modbus RTU communication module with functions
03 and 06"

Decisions of the user (2026-12-28): restoring a whole version is part of this feature; the feature is
delivered as a library, without a window or a command line tool. Restoring to a
replacement device of the same model is allowed after a separate confirmation, and its versions continue the same
archive.

Function 03 reads holding registers; function 06 writes one holding register. Since 2026-12-31 functions 04 and 01 read
input registers and coils, because a real device, the TPM138, gives its measured values and the state of its outputs only there. The descriptions, value
versions and archives of [feature 001](../001-device-file-format/spec.md) are used as they are, with
two additions to the formats: how a device reports a refusal (FR-022) and a further reason for a missing value
(FR-012).

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Read all parameters of a device (Priority: P1)

A technician connects a frequency converter through a USB to RS-485 adapter, chooses its description,
the port and the connection settings, and reads all parameters. The result is a version that can be saved
in an archive. Nothing is written to the device.

**Why this priority**: a backup is the first thing needed on site, and it is safe for the equipment.

**Independent Test**: read a simulated device with known registers; every value equals the register, and
the device received only read requests.

**Acceptance Scenarios**:

1. **Given** a connected device and its description, **When** all parameters are read, **Then** the
   version holds the exact device value of every readable parameter, the time, the device identity and
   the connection settings, and is marked complete.
2. **Given** a device that refuses one parameter, **When** all parameters are read, **Then** the others
   are read, the refused one is recorded with its reason, and the version is marked incomplete.
3. **Given** a device that refuses a request for several registers, **When** it is read, **Then** the
   parameters of that request are read one at a time, and only those that are refused alone are
   recorded as refused.
4. **Given** a reading in progress, **When** the technician cancels it, **Then** it stops before the next
   request, and the parameters not read are recorded as cancelled.
5. **Given** the cable is unplugged during reading, **When** the device stops answering, **Then** reading
   ends soon with a clear message, instead of waiting for every remaining parameter.

---

### User Story 2 - Change a parameter safely (Priority: P2)

A technician changes one or more parameters. They see the device and the list of changes with the current
and new values, confirm, and get a definite result for every parameter.

**Why this priority**: it is the purpose of parametrising, but it can damage equipment, so it relies on
the reading of story 1.

**Independent Test**: write to a simulated device that accepts, refuses, ignores or answers wrongly, and
check the reported result and the registers for each case.

**Acceptance Scenarios**:

1. **Given** a confirmed change, **When** the device accepts it, **Then** the value is read back,
   compared, and reported as written.
2. **Given** a change without confirmation, or a device that does not match the description, **When**
   writing is attempted, **Then** no write request is sent.
3. **Given** a parameter that may be changed only while stopped and a device that is running, **When**
   writing is attempted, **Then** the write is refused with the text of the condition.
4. **Given** a device that answers a write with other content than was sent, **When** the answer
   arrives, **Then** the write is not reported as successful, and the reason given by the device is
   shown if the description explains it.
5. **Given** no answer to a write, **When** the time runs out, **Then** the parameter is read back; if
   that also fails, the result is reported as unknown.
6. **Given** several changes of which the third fails, **When** they are written, **Then** writing stops,
   and the report lists which parameters were written, which failed and which were not attempted.

---

### User Story 3 - Restore a saved version (Priority: P3)

A technician replaces a failed frequency converter by a new one of the same model, or returns a changed device
to a known state. They choose a version from the archive; the program shows what differs, saves the present
values, writes the differences in the right order and proves the result.

**Why this priority**: it is the purpose of a backup. It uses reading (story 1) and writing (story 2).

**Independent Test**: back up a simulated device, change its values, restore the version and read again: all
restorable values are equal to the version, and the archive holds the values from before the restore.

**Acceptance Scenarios**:

1. **Given** a version and a matching device, **When** a restore is prepared, **Then** the list shows only the
   parameters that differ, those excluded with the reason, and those the version has no value for; nothing
   is written yet.
2. **Given** a confirmed restore, **When** it starts, **Then** the present values are first saved in the archive
   as a new version; if that fails, nothing is written.
3. **Given** a description with an order of writing, **When** the restore runs, **Then** parameters that limit
   others or set their scale are written first, as the description says.
4. **Given** a device that refuses the tenth parameter, **When** the restore runs, **Then** it stops, the report
   lists nine written, one refused and the rest not attempted, and the technician can prepare a new restore of what
   still differs.
5. **Given** a finished restore, **When** the last value is written, **Then** all restored parameters are read once
   more, and any that differ from the version are listed, even if they were right just after writing.
6. **Given** a device that needs unlocking and a command to keep the values, **When** the restore runs, **Then** the
   password is asked from the user, both steps are shown before confirmation, and the password is stored nowhere.
7. **Given** a replacement device of the same model with another serial number or firmware that the description
   allows, **When** a restore is prepared, **Then** the difference is shown, and the restore is possible only after a
   separate confirmation that this is another device.

---

### User Story 4 - Find and recognise the device (Priority: P4)

The technician does not know the speed, frame or address of the device, or Windows gave the adapter another
port number. The program finds the device by the saved connection or by the search of the description.

*Since [feature 003](../003-user-interface/spec.md) (FR-015a to FR-015c) the search does not end at the first device, goes
through the speeds from the highest to the lowest after the saved and the factory settings, and is offered
without identification data too. Scenario 2 and FR-035 apply in this form.*

**Why this priority**: it saves time, but the settings can also be entered by hand.

**Independent Test**: give a simulated device non-factory settings; the search finds it with the attempts
in the defined order and only the declared read requests.

**Acceptance Scenarios**:

1. **Given** an archive with a saved connection and the same adapter on another port, **When** connecting,
   **Then** the device is found at the first attempt.
2. **Given** no usable saved connection, **When** a search is started, **Then** factory settings are tried
   first, then the remaining combinations in the order of the description.
3. **Given** a search in progress, **When** it runs, **Then** the current attempt and progress are visible
   and it can be cancelled at any time.
4. **Given** a device that answers but differs from the description or from the saved identity, **When**
   it is found, **Then** the difference is reported and FR-017 decides whether writing is possible.

### Edge Cases

- Damaged, truncated, late or foreign answers (another address or function) and noise before an answer.
- The adapter returns an echo of the sent request, as some RS-485 adapters do.
- A late answer to an earlier request must not be taken for the answer to the next one.
- Two devices with the same address answer together: the answers are damaged and reported as such.
- The port is used by another program, does not exist, or disappears during the exchange.
- The device answers a refused write not with a standard exception but with function 06, another address
  and an error code (seen on a real frequency converter).
- The written value is stored but reads back differently, because the device limited or rounded it.
- A value of two registers changes between two requests: such a value is always read in one request.
- A gap between parameter addresses holds registers that the device refuses to read.
- The write changes the speed, frame or address of the connection in use: the device no longer answers with
  the old settings.
- Writing one parameter changes others (e.g. the unit of time): values read earlier are out of date.
- The restored version is incomplete, was made by another revision of the description, or comes from a device
  with other firmware.
- The restore is interrupted by a lost connection or a cancellation after a part of the values was written.
- An intermediate state is refused although the final one is valid, e.g. a frequency above the present maximum
  that the restore is going to raise.
- The equipment is started from its terminals while a restore is running.
- The state of the equipment can be read when a change is prepared, but not any more while it is written.
- A device does not refuse a joint request, but stays silent.
- The description has parameters that the program cannot reach (discrete inputs).
- The same number is a holding register, an input register and a coil, each with another value.

## Requirements *(mandatory)*

### Functional Requirements

**Connection**

- **FR-001**: The user MUST be able to choose a serial port from those present, with the adapter identity
  (serial number, hardware identifiers) where the system knows it, and to set speed, parity, stop bits,
  device address, timeout and number of repetitions. Defaults MUST come from the description.
- **FR-002**: The port MUST be held only while connected and MUST be released after an error, a
  cancellation or closing of the program.
- **FR-003**: Port errors (absent, in use, access denied, removed) MUST be reported as different causes in
  understandable localized messages.

**Exchange**

- **FR-004**: Requests MUST follow the Modbus RTU specification: frame, checksum, silent interval between
  frames, and one request at a time. The pause and request size of the description MUST be respected.
- **FR-005**: An answer MUST be accepted only if its address, function, length and checksum fit the
  request. An echo of the request MUST be recognised and skipped.
- **FR-006**: The results MUST be told apart: success, refusal by the device (with its code), no answer,
  invalid answer, port error, cancelled.
- **FR-007**: A read without a valid answer MUST be repeated, by default twice, except during the search
  (FR-035), which makes one request per attempt except with the saved and the factory settings. A refusal MUST NOT be repeated. A write MUST NOT be repeated automatically.
- **FR-008**: Only functions 01, 03 and 04 MUST be used for reading, and only function 06 for writing. Coils MUST NOT be written.
  Broadcast (address 0) MUST NOT be used.

**Reading**

- **FR-009**: Reading MUST NOT send any write request.
- **FR-010**: Neighbouring parameters SHOULD be read together to save time, without reading registers that
  no parameter describes. If a joint request is refused, or stays unanswered while one
  of its parameters alone is answered, its parameters MUST be read separately.
- **FR-011**: All registers of one value MUST be read in one request.
- **FR-012**: Every parameter without a value MUST be recorded with one of the reasons defined by feature
  001, or as not supported if these functions cannot reach it. Write-only parameters MUST NOT be read.
- **FR-013**: If the device stops answering altogether, reading MUST end after 3 read requests in a row
  that stay without an answer after their repetitions; the remaining ones are recorded as not answered.
- **FR-014**: Progress (done and total) MUST be available during reading, and cancellation MUST be possible
  between any two requests.
- **FR-015**: The result MUST be a version as defined by feature 001, with the identity and the connection
  data, ready to be saved or compared.

**Writing**

- **FR-016**: Before writing, the program MUST present the device (model, interface, address) and every
  change (parameter, current value, new value), and MUST require confirmation.
- **FR-017**: Writing MUST be blocked if the device does not match the description, or if its model is known to
  differ from the model of the version to restore. If the match cannot be determined, the user MUST confirm the
  model. If only the serial number or the firmware differs from that version, the user MUST be shown the
  difference and MUST confirm separately that the values are meant for this device.
- **FR-018**: Every value MUST be checked against the description (type, limits, step, options), using the
  values of referenced parameters just read from the device. An invalid value MUST be refused, never
  corrected.
- **FR-019**: Read-only parameters MUST NOT be written. The write condition MUST be evaluated from values
  read immediately before each write; if it cannot be evaluated, the user MUST be warned and decide.
  A parameter whose condition is known to be false when the change is prepared MUST be left out, with the
  text of the condition. If a condition becomes false during writing, or cannot be evaluated any more and the
  user has not accepted this for that parameter, writing MUST stop before that parameter.
- **FR-020**: Changes MUST be written one at a time in the order and with the pauses of the description. A
  write counts as accepted only if the answer repeats the address and value sent.
- **FR-021**: Every written value MUST be read back and compared. The result is: written, refused, differs
  after reading back, or unknown. A write-only parameter is reported as accepted but not verified.
- **FR-022**: A description MUST be able to state how its device reports a refused request (read or
  write) in a non-standard form: the address used in the answer and the texts of the codes. Without it, such an answer
  is reported as unexpected, with its content.
- **FR-023**: A failure or an unknown result MUST stop the remaining writes. The report MUST list written,
  failed and not attempted parameters; a cancellation gives the same report. Cancellation MUST be possible
  between any two requests, also before a value is read back; the result of that parameter is then unknown.
- **FR-024**: Parameters that need more than one write request (32-bit values, texts) or share a register
  with other data (single bits, 8-bit halves) MUST be refused for writing with a clear reason, because
  function 06 cannot change them safely.
- **FR-025**: Parameters marked as communication settings MUST be written last. After that the connection
  MUST be made again with the new settings, or the user MUST be told that they take effect later.
- **FR-026**: Start, stop, output control and factory reset commands MUST NOT be sent.

**Restore**

- **FR-027**: The user MUST be able to restore any version of an archive to a device. All rules for writing
  (FR-016 to FR-026) apply to a restore.
- **FR-028**: Before confirmation, the present values MUST be read, and the restore MUST be prepared as a list of the
  parameters that differ. Equal parameters MUST NOT be written, which also spares the memory of the device.
- **FR-029**: Dangerous, communication and device-specific parameters MUST be excluded unless the user chooses them
  explicitly. Read-only, volatile, secret, not writable (FR-024) and missing values are excluded always. Every
  exclusion MUST be listed with its reason. Volatile (measured) values are shown apart from the others, and a single change of one is
  refused too (changed by FR-022a of [feature 003](../003-user-interface/spec.md)).
- **FR-030**: Before the first write, the present values MUST be saved as a new version with the origin "before
  restore", unless the user explicitly declines. If saving fails or the reading was incomplete, the user MUST
  be told; without a saved copy or an explicit decision nothing is written. The copy of a replacement device is saved
  in the same archive, with the identity of that device.
- **FR-031**: Values MUST be checked against limits as they will be after the restore, so that a consistent
  version is not refused because of the present values. The order of writing MUST be that of the description, and file
  order where it states none.
- **FR-032**: Unlocking and commit steps of the description MUST be shown before confirmation and carried out:
  unlocking before the first write, commit after the last one. If communication settings are restored too, commit is
  carried out before them, and again after them if the device still answers. If unlocking fails, nothing else is written. If the restore stops
  early, the user MUST be told whether the commit step was carried out. Passwords MUST be asked each time and
  MUST NOT be saved or shown in the record of frames.
- **FR-033**: After the last write, all restored parameters MUST be read once more and compared with the version;
  differences MUST be reported. If the description requires a restart of the device, the user MUST be told.
- **FR-034**: A stopped restore MUST NOT be undone automatically. The report (FR-023) names the version saved before
  the restore, from which the user can return to the previous state.

**Search and identification**

- **FR-035**: The search MUST use the attempts, their order and the permitted requests defined by feature
  001, as changed by FR-015a and FR-015c of [feature 003](../003-user-interface/spec.md), MUST show progress, and MUST
  be cancellable between any two requests.
- **FR-036**: After connecting, the identity MUST be read and compared with the description and with the
  saved identity, and the result MUST be shown.

**Verification and use**

- **FR-037**: All exchange logic MUST be testable without hardware against a simulated device that can
  delay, damage, refuse and drop answers.
- **FR-038**: The user MUST be able to see the exchanged frames with their times, to find the cause of
  connection problems. Values of parameters marked secret MUST be hidden there.
- **FR-039**: The feature MUST be usable by a later user interface without changes: everything that this
  specification requires to be shown, asked or confirmed MUST be offered as data and decisions, and a write MUST
  be impossible without a confirmation given for exactly the presented list.

### Key Entities

- **Connection**: the port, the adapter identity, the speed, frame and device address in use, the timeout and
  repetitions.
- **Exchange**: one request and its result: success with data, refusal with a code, no answer, invalid answer,
  port error or cancelled.
- **Reading result**: a version of values with the reason for every value that is missing.
- **Change list**: the parameters to write with current and new values, as confirmed by the user.
- **Restore plan**: the version, the differences in the order of writing, the exclusions with reasons, and the
  unlocking and commit steps; it is what the user confirms.
- **Write report**: the result of every change: written, refused, different, unknown, not verified or not
  attempted.
- **Simulated device**: registers and programmable faults, used for tests.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A simulated device filled with the values of a real frequency converter (about 350 parameters) is
  read without a single difference, and the requests and answers agree with frames captured from that converter.
- **SC-002**: With the answer times of the real converter, the same reading takes no longer than with the
  manufacturer's program (about 40 seconds at 38400 bit/s).
- **SC-003**: In tests with damaged, delayed, foreign and missing answers, no wrong value is ever reported as
  read, and no write is reported as successful unless the device holds the value.
- **SC-004**: During reading and searching, the simulated device receives no write requests in 100% of
  the tests.
- **SC-005**: Unplugging the cable is reported within 10 seconds with default settings.
- **SC-006**: A cancellation takes effect within 2 seconds with default settings.
- **SC-007**: A device with factory settings is found in under 5 seconds, and one with a saved connection at
  the first attempt.
- **SC-008**: Every safety rule for writing (FR-016 to FR-034) has at least one test that fails if the rule is
  removed.

- **SC-009**: After backup, change of all writable parameters, restore and a new reading, 100% of the restorable
  values are equal to the backup.
- **SC-010**: A restore interrupted at any point gives a report that agrees with the registers of the simulated
  device, with unknown results named as such.

## Assumptions

- The program is the only master on the line; sharing it with a working controller is not supported.
- One device is connected at a time.
- The program recognises a start, stop, output control or reset command only by the marks of the description. A
  parameter with such an effect has to be marked as dangerous there; it is then written only by explicit choice.
- Functions other than 03 and 06, Modbus TCP and other protocols are separate features. Parameters that
  only other functions reach are recorded as not read, and the user is told how many there are.
- The adapter controls the direction of the RS-485 line itself.
- Repeated reading for continuous monitoring is out of scope by the constitution.
- The captured exchange of a real frequency converter serves as a source of reference frames; the captures
  themselves are private and are not published. Only single frames without user data are used in tests.
- The library alone cannot be tried on a real device by the user. The check on hardware that the constitution
  requires before a release is made with the later user interface; until then descriptions stay unverified.
- What a real program does was seen in the capture of a frequency converter: it writes seven limiting
  parameters first, then all others in order, one register per request about every 0.11 seconds; it does not read
  the state or the written values, and sends a refused write three times. This feature keeps the order, but checks
  the state, reads back, writes only differences and stops at a refusal.
