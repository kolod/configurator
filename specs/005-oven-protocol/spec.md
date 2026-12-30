# Feature Specification: OVEN Protocol

**Feature Branch**: `005-oven-protocol`

**Created**: 2026-12-30

**Status**: Draft

**Input**: User description (translated from Ukrainian): "we can begin the implementation of the OVEN protocol"; before that:
support of the OVEN (AQTECK) protocol, first on a direct serial port, with the TPM138 as the first device.

Devices of OVEN, sold in Ukraine as AQTECK, have a protocol of their own. Over Modbus a TPM138 gives only the setpoint, the
hysteresis and the present values; sensor types, filters, corrections, delays, output characteristics and alarm settings are
reachable only with the OVEN protocol. In it a parameter has a name of up to four characters instead of a register, and a
number carries its own decimal point.

Reading, changing, restoring, searching, archives and the window of features [001](../001-device-file-format/spec.md),
[002](../002-modbus-rtu/spec.md) and [003](../003-user-interface/spec.md) apply unchanged unless this document says otherwise.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Back up all settings of a device (Priority: P1)

A technician connects a TPM138 with factory settings through a USB to RS-485 adapter, chooses its description and reads all
parameters. The result is a version with every setting of the device. Nothing is written to it.

**Why this priority**: a complete backup is not possible today, and reading is safe for the equipment.

**Independent Test**: read a simulated device that holds the values captured from a real one; every value is equal, and the
device received only read requests.

**Acceptance Scenarios**:

1. **Given** a connected device at address 0, **When** all parameters are read, **Then** every readable parameter has its value,
   and model and firmware of the device are part of the version.
2. **Given** a setpoint shown as 155.0 on the device, **When** it is read, **Then** the program shows 155.0 and not 155, and the
   version keeps the decimal point.
3. **Given** a device with eight channels, **When** it is read, **Then** the parameters of each channel come from that channel.
4. **Given** damaged, foreign or missing answers, **When** the device is read, **Then** no wrong value is reported, and every
   missing value has its reason.

---

### User Story 2 - Change and restore settings (Priority: P2)

The technician changes single values or restores a saved version, with the same confirmations, checks and reports as over
Modbus.

**Why this priority**: it is the purpose of a backup, and relies on story 1.

**Independent Test**: back up a simulated device, change all writable parameters, restore the version, read again: all values
are equal, including their decimal points.

**Acceptance Scenarios**:

1. **Given** a confirmed change, **When** the device stores it and its acknowledgement is damaged, as a real TPM138 does when a
   value really changes, **Then** the value is read back, and is reported as written only if the device holds it.
2. **Given** the entry `155.0`, **When** it is written, **Then** the device holds 155 with one decimal place; the entry `155` gives
   no decimal place.
3. **Given** the entry `1234.5` for a parameter with four digits, **When** it is entered, **Then** it is refused, because the
   device cannot show it, and the nearest possible values are offered.
4. **Given** a device that refuses a write, or does not hold the value afterwards, **When** a restore runs, **Then** it stops with
   the report of feature 002.

---

### User Story 3 - Find the device (Priority: P3)

The technician does not know the settings of the device. The search finds it once, although it occupies eight addresses.

**Why this priority**: saves time, but the settings can also be read at the front panel.

**Independent Test**: a simulated device with eight channels at address 16 is found exactly once, at address 16.

**Acceptance Scenarios**:

1. **Given** a device with factory settings, **When** a search starts, **Then** it is found in the first attempt, at address 0.
2. **Given** a device that uses the addresses 16 to 23, **When** the search runs, **Then** only possible base addresses are tried.
3. **Given** an entered address that cannot be a base address, such as 17, **When** the technician wants to search,
   **Then** it is refused with the possible addresses, because the channels would be confused.

### Edge Cases

- The device is set to Modbus: it does not answer, and the program says that nothing answered.
- The adapter returns an echo of the request; the acknowledgement of a write looks exactly like it.
- A late acknowledgement of a write looks exactly like the answer to reading the same parameter.
- A measured value of a switched-off sensor comes as an error code instead of a number.
- The device sends a value in fewer bytes than it was written with; zero has a decimal point too.
- A base address near 255, so that the last channels would get no valid address.
- The OVEN protocol is chosen together with a router or converter.

## Requirements *(mandatory)*

### Functional Requirements

**Exchange**

- **FR-001**: The program MUST exchange requests with devices in the OVEN protocol over a serial port of this computer, with
  addresses of 8 bits from 0 to 255.
- **FR-002**: An answer MUST be accepted only if its frame, checksum, address and parameter fit the request and it is not a
  request itself. An echo MUST be recognised and skipped; before it is known whether there is one, nothing is written.
- **FR-003**: Reads MUST be repeated as in feature 002; a write MUST NOT be repeated.
- **FR-004**: An answer with the error parameter of the protocol instead of the asked one MUST be reported as a refusal with its
  code.
- **FR-005**: The record of frames MUST show the exchange, and MUST hide the values of secret parameters.

**Values**

- **FR-006**: The decimal point that a value carries MUST be read, shown, saved, compared and written together with the value.
  Values that differ only in the decimal point MUST count as different, because the device shows them differently.
- **FR-007**: The number of decimal places entered by the user MUST be the one written, unless the description fixes it.
- **FR-008**: A description MUST be able to limit the number of digits; a number that needs more MUST be refused, never rounded.
- **FR-009**: An error code instead of a measured value MUST be recorded as a refusal, never as a number.
- **FR-010**: An answer that does not fit the data type of the parameter MUST be reported as invalid.

**Writing**

- **FR-011**: All rules of feature 002 for changes and restore (FR-016 to FR-034 there) apply.
- **FR-012**: After a missing or damaged acknowledgement the value MUST be read back after the line has become silent. It is
  reported as written only if the device holds exactly the value sent, as different if it holds another one, and as
  unknown if it cannot be read.

**Description and connection**

- **FR-013**: A description MUST be able to declare an interface with the OVEN protocol and to address a parameter by its name
  and its channel. Errors in names and types that the protocol cannot carry MUST be reported with their position.
- **FR-014**: A description MUST be able to state that a device occupies several addresses, for every serial protocol. The
  search MUST then try base addresses only, and another address MUST be refused everywhere.
- **FR-015**: A parameter whose address would lie outside the protocol MUST NOT be read or written; it is reported as not
  supported.
- **FR-016**: The dialog for connecting MUST show the protocol of the chosen interface and MUST accept address 0 for OVEN, but not
  for Modbus. With a router or converter it MUST say that OVEN works only directly, and MUST NOT send anything.
- **FR-017**: Existing descriptions, archives and settings of the program MUST keep their meaning.

**Device**

- **FR-018**: A description of the TPM138 for the OVEN protocol MUST cover the parameters of table B.1 of its manual. Network
  settings are only read in this feature. It is marked as not verified until writing was checked on the real device.

### Key Entities

- **Parameter address**: a name of one to four characters, some with dots, and the channel counted from 0.
- **Number with decimal point**: a whole number and the count of decimal places; 155 and 155.0 are two values.
- **Base address**: the first of the addresses that a device with several channels occupies.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A simulated device filled from the captured exchange of a real TPM138 is read without a single difference, and
  requests and answers are byte for byte those of the capture.
- **SC-002**: With the answer times of the real device all settings are read in under 30 seconds at 9600 bit/s.
- **SC-003**: After backup, change of all writable parameters, restore and a new reading, 100% of the restorable values are equal,
  with a device that damages the acknowledgement of every changed value.
- **SC-004**: In tests with damaged, delayed, foreign and missing answers no wrong value is reported as read, and no write as
  successful unless the device holds the value.
- **SC-005**: A device with factory settings is found in under 5 seconds, and a device with eight channels exactly once.
- **SC-006**: All tests of the former features pass unchanged in their meaning.

## Assumptions

- Routers and converters come later: the router accepts only Modbus frames, and its rules of safety depend on that.
- Addresses of 11 bits (`A.Len` = 11) and seven data bits (`LEn` = 7) are not supported; both can be changed at the front panel.
- Changing network settings needs a further command (`APLY`) and is left to the front panel.
- The protocol was derived from captures of the manufacturer's program with a TPM138 of 2011 (software 0.05), and checked against
  the names and codes in its manual. How a refusal looks was not seen in a capture.
- Measured values follow the manual; the captures contain none.
- The Modbus description of the TPM138 stays as it is, as a second description for devices set to Modbus.
