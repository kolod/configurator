# Feature Specification: OVEN Protocol through the Router

**Feature Branch**: `006-oven-router`

**Created**: 2026-12-31

**Status**: Draft

**Input**: User description (translated from Ukrainian): "the router can work with the OVEN protocol through additional, non-standard Modbus
functions which allow to send any data to the line, or wrap the frames of OVEN into functions of Modbus TCP"

Since feature [005](../005-oven-protocol/spec.md) the program works with devices of OVEN (AQTECK) at a serial port of its own computer. Through
the router of feature [004](../004-modbus-router/spec.md) only Modbus RTU goes. A technician at a distance therefore gets only a part
of the settings of a TPM138, and only if somebody switches the device to Modbus at its front panel.

All rules of the features 002, 004 and 005 apply unless this document says otherwise.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Work with an OVEN device through the router (Priority: P1)

A technician starts the router at the computer with the serial port, connects to it from another computer, and searches, reads, saves,
changes and restores the settings of a TPM138 as if the device were connected directly.

**Why this priority**: this is the feature.

**Independent Test**: do the same work with a simulated device directly and through a router; requests, values and reports are equal.

**Acceptance Scenarios**:

1. **Given** an open connection to a router, **When** the technician searches with the description of an OVEN device, **Then** the device is found
   once, at its base address.
2. **Given** a device that damages the acknowledgement of every change, **When** a value is changed, **Then** it is read back and reported as
   written only if the device holds it, and the write was sent once.
3. **Given** a version read through the router, **When** it is restored later through the same router, **Then** the connection is proposed again.
4. **Given** the network breaks at any moment of a restore, **When** the report comes, **Then** it agrees with what the device holds, and nothing
   is written afterwards.

---

### User Story 2 - Understand why it does not work (Priority: P2)

The technician has a router program from before this feature, or a converter of another manufacturer.

**Why this priority**: both are installed far away; a silent failure would look like a broken device.

**Independent Test**: connect to a router without this feature and to a converter; the program names the reason and sends nothing to the line.

**Acceptance Scenarios**:

1. **Given** an older router, **When** an OVEN device is searched for or connected, **Then** the program says that the router program must be
   updated, and nothing reaches the line.
2. **Given** an older router, **When** a Modbus device is used, **Then** everything works as before; the same holds for an older main program with
   a new router.
3. **Given** a converter of another manufacturer answers while OVEN is chosen, **When** the connection is made, **Then** the program does not ask
   for the agreement to use it, and says that this protocol does not work through it.
4. **Given** an open connection to a converter, **When** OVEN is chosen, **Then** searching is impossible, the reason is shown, and closing
   the connection stays possible.

### Edge Cases

- A frame of one protocol comes to the router declared as the other one.
- A frame is damaged, incomplete, or followed by further data.
- The acknowledgement of a write comes after the time for it, while the program already wants to read the value.
- The adapter at the router returns an echo.
- A device of Modbus and one of OVEN are on the same line, one after the other in one connection.
- Address 0 and addresses above 247, which exist only in OVEN.
- A saved connection of an OVEN device names a converter, for example in a file changed by hand.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Searching, reading, changing, restoring and the record of frames MUST work with OVEN devices through the router as directly.
- **FR-002**: The router MUST pass on only one complete, undamaged request frame of the declared protocol to one device, exactly as it is and
  at most once. It MUST refuse everything else without sending. Sending arbitrary data MUST NOT be possible.
- **FR-003**: The rules of feature 004 for validity, withdrawal, late answers, loss of the connection, key and encryption MUST hold for OVEN
  frames too.
- **FR-004**: A router that does not know OVEN MUST be recognised by its refusal. The program MUST say that the router has to be updated, and
  MUST NOT report a silent device or a lost connection.
- **FR-005**: Programs from before this feature MUST keep working with newer ones for Modbus in both directions.
- **FR-006**: OVEN MUST NOT be sent through a converter of another manufacturer. The dialog MUST tell this, and the library MUST refuse it.
- **FR-007**: A connection of an OVEN device through a router MUST be saved and proposed like one of a Modbus device. Older files keep their meaning.
- **FR-008**: The contract of the exchange MUST describe the addition completely, so that others can build a router with it.
- **FR-009**: New texts MUST be there in all six languages.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: The same work directly and through the router gives identical requests to the device, values and reports, also with disturbances.
- **SC-002**: With the network cut before and after every single message of a restore, no report contradicts the device and no write is
  sent twice or later.
- **SC-003**: With an older router no byte of an OVEN frame reaches the line, and the reason is told at the first attempt.
- **SC-004**: All tests of the former features pass; only those that demanded the refusal of a router for OVEN change.

## Assumptions

- Converters of other manufacturers stay excluded. A translating one cannot carry OVEN. A transparent one could, but has no protection, gives no exact
  times, and an OVEN acknowledgement equals its request, so this needs a decision and a review of its own.
- Of the two ways in the request of the user the safer one is taken: whole frames, checked by the router, and no free access to the line.
- Speed and frame are set through the router as for Modbus. Seven data bits stay unsupported, as in feature 005.
- The router program is updated by copying the new file; it does not update itself.
