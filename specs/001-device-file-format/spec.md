# Feature Specification: Device Description and Value File Format

**Feature Branch**: `001-device-file-format`

**Created**: 2026-12-28

**Status**: Draft

**Input**: User description (translated from Ukrainian, condensed): "Draft structure of the YAML and
JSON device files. YAML: connection interfaces (e.g. Modbus, frame format, available speeds, address
range for the search); the list of parameters (number, name, description, default, address of an
extensible interface type, units or list of options, optionally localized texts, access mode: read
only, read and write, write only, write under a condition); optional subparameters (data sets, or the
parameters of a block as in Siemens), shown as a nested table opened with a tree node [+], whose count,
units, options and descriptions may differ; version, name, author; how to display data (data type,
conversion formula between the device and the user representation, number format); limits (fixed
minimum/maximum or a reference to a related parameter). JSON: date and time; adapter data for quick
connection (e.g. serial number, because the COM port number may change), speed, address, with a
fallback to a full search by the YAML data; the list of values (parameter[.subparameter] = value).
Also analyse what is missing and propose it."

A concrete illustration of both files is in [draft-format.md](draft-format.md). This specification is
authoritative where the two differ.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Describe a new device without programming (Priority: P1)

An engineer has the manual of a frequency converter or a relay. They write one text file that states
how to connect to the device and what parameters it has. The application accepts the file, or tells
the engineer exactly what is wrong and where.

**Why this priority**: every other function (editing, backup, restore, comparison) is generated from
the description. Without it there is no product.

**Independent Test**: take a correct description and copies of it with one deliberate mistake each;
the correct one is accepted with all its data, and each mistake is reported with its position.

**Acceptance Scenarios**:

1. **Given** a description with one interface and parameters of every access mode, **When** it is
   loaded, **Then** every parameter is available with its number, texts, address, type, unit or
   options, limits, default and access mode.
2. **Given** a description where a limit refers to a parameter that does not exist, **When** it is
   loaded, **Then** it is refused with a message that names the parameter, the missing reference and
   the line in the file.
3. **Given** a description with several mistakes, **When** it is loaded, **Then** all mistakes that can
   be detected independently are reported together, not only the first.
4. **Given** a description with texts in English and Ukrainian, **When** the user works in German,
   **Then** the English texts are used.

---

### User Story 2 - Show and enter values in the user's units (Priority: P1)

A technician works with values as they are printed in the manual ("motor current 5.0 A", "control mode:
vector"), although the device stores the current as the whole number 50 and the mode as 2.

**Why this priority**: a wrong conversion or a missed limit writes a wrong value into equipment.

**Independent Test**: for a table of device values and expected displayed texts, convert in both
directions and compare; try values outside the limits and between steps.

**Acceptance Scenarios**:

1. **Given** a current stored in tenths of an ampere, **When** the device value is 50, **Then** "5.0 A"
   is shown, and entering 5.0 gives exactly 50.
2. **Given** a step of 0.1 A, **When** the user enters 5.03, **Then** the value is refused and the
   nearest valid values are named; it is not rounded silently.
3. **Given** a maximum that refers to another parameter with the value 50.00 Hz, **When** the user
   enters 60.00, **Then** it is refused with the name and value of the limiting parameter.
4. **Given** a parameter whose decimal point position is set by another parameter, **When** that
   parameter changes, **Then** the displayed value changes accordingly and the device value does not.
5. **Given** a device value that is not in the list of options, **When** it is shown, **Then** the raw
   value is shown and marked as unknown, and it is kept unchanged when saved.

---

### User Story 3 - Keep the values of one device as versions (Priority: P1)

A service technician saves the values of a device, returns a year later, saves them again, and can open
both versions, even on another computer and without any other file.

**Why this priority**: this is the backup itself.

**Independent Test**: create an archive, add three versions, copy it to a computer that does not have
the description, open it, and compare every value with the original.

**Acceptance Scenarios**:

1. **Given** an archive with one version, **When** new values are saved, **Then** the archive contains
   two versions and the first is unchanged byte for byte.
2. **Given** some parameters could not be read, **When** the version is saved, **Then** each of them is
   recorded with the reason and the version is marked incomplete.
3. **Given** an archive made by a newer, unsupported format version, **When** it is opened, **Then** it
   is refused with a message that says so, and the file is not changed.
4. **Given** the save is interrupted, **When** the archive is opened again, **Then** the previous
   content is intact.
5. **Given** two versions, **When** they are compared, **Then** every parameter that differs is listed
   with both values, including parameters that one of the versions lacks or could not read.

---

### User Story 4 - Parameters with subparameters (Priority: P2)

A converter keeps the motor data for four motors; another device has a block with ten different
settings under one number. The user sees one row that can be expanded into a nested table.

**Why this priority**: common in frequency converters, but simple devices are usable without it.

**Independent Test**: load a description with a parameter without subparameters, one with four uniform
subparameters and one with differing subparameters; check the resulting structure and values.

**Acceptance Scenarios**:

1. **Given** a parameter with four data sets that share the unit and options, **When** it is described,
   **Then** the common properties are written once and apply to all four.
2. **Given** a subparameter with its own unit, options, limits or description, **When** it is loaded,
   **Then** its own property is used instead of the parameter's.
3. **Given** parameters with different numbers of subparameters, **When** values are saved and opened,
   **Then** each value returns to its own parameter and subparameter.

---

### User Story 5 - Quick reconnection data (Priority: P2)

A technician plugs the same USB adapter into another port. The last version already tells which adapter,
speed and device address were used, so the device can be found without a search.

**Why this priority**: saves time at every visit, but a full search gives the same result.

**Independent Test**: save a version with connection data; give the selection logic lists of present
adapters (same adapter on another port, other adapter, none) and check the order of attempts.

**Acceptance Scenarios**:

1. **Given** the saved adapter is present under another port name, **When** connection candidates are
   prepared, **Then** that adapter with the saved speed, frame format and address is the first one.
2. **Given** the saved adapter is absent, or has no serial number and cannot be told apart, **When**
   candidates are prepared, **Then** the full search defined by the description is used. (Since
   [feature 003](../003-user-interface/spec.md) this search begins with the saved settings on every port.)
3. **Given** a device answers at the saved address, **When** its identity differs from the saved one,
   **Then** the mismatch is reported and the device is not treated as the saved one.

---

### Edge Cases

- Parameter numbers that contain dots, hyphens, letters or leading zeros (`P00.01`, `1-20`, `010`) are
  text and are kept exactly; they are never read as numbers.
- Two parameters with the same number, or two writable parameters with the same address: the first is
  an error, the second a warning (some devices do have such aliases).
- References that form a circle (A limits B, B limits A) are allowed for limits, but refused where a
  value is needed to compute another (conversion, visibility). Named conditions that refer to each other
  in a circle are always refused.
- A scale taken from another parameter is unknown, zero, or too fine for the decimal places: the raw
  value is shown and marked, and entering a value is refused with the reason.
- A referenced parameter has not been read: the limit is reported as unknown; it is not treated as
  "no limit".
- The minimum is greater than the maximum after references are resolved: writing is refused.
- Special values outside the normal scale (0 = "off", 9999 = "disabled") are valid even outside the
  limits and are shown by their name.
- Fixed-point, 32-bit and floating-point values with different byte and word orders; not-a-number
  values are stored without loss.
- A write-only parameter has no readable value: it is recorded as such and does not make the version
  incomplete.
- A version contains a parameter that the description does not have: it is kept and shown as unknown.
- The computer clock is wrong or moves backwards: versions keep the order in which they were added.
- Two models of one series answer in the same way to the identification requests: the user is told that
  the model cannot be determined and chooses the description.
- An archive with several descriptions, no description, duplicate or unsafe entry names, or an
  excessive unpacked size is refused.

## Requirements *(mandatory)*

### Functional Requirements

**Description: general**

- **FR-001**: The description MUST be one YAML file that states its format version, a permanent
  identifier of the device type, the revision of the description, the device name and manufacturer,
  the author, and optionally the licence and a change history.
- **FR-002**: The description MUST name its source (manual title and revision), the supported firmware
  versions where known, and whether it was verified on real hardware.
- **FR-003**: Any text shown to the user (names, descriptions, options, units, groups) MUST be
  allowed either as one text or as texts by language. A missing language MUST fall back to English,
  then to the first language present.
- **FR-004**: The description MUST contain only data. It MUST NOT be able to run code.

**Description: connection**

- **FR-005**: The description MUST list one or more interfaces. Each has a type and the settings of that
  type; for Modbus serial: supported speeds, frame formats (data bits, parity, stop bits), the address
  range, factory settings, timeout, pause between requests and the largest permitted request.
- **FR-006**: The search order MUST be defined: factory settings first, then the remaining combinations.
  A search MUST use only the read requests declared for identification, or one declared harmless probe
  read if the device cannot be identified. If neither is declared, no search is offered.
  *Replaced by FR-015a and FR-015c of [feature 003](../003-user-interface/spec.md): the settings of the previous session
  come first, then the factory ones, then the speeds from the highest to the lowest; the search lists every
  device and is offered for every description.*
- **FR-007**: The description MUST state how to identify the device: which values to read and what is
  expected, and where the model, firmware and serial number are read; or state explicitly that the
  device cannot be identified. Firmware versions MUST be compared part by part as numbers (1.10 is newer
  than 1.9).
- **FR-008**: New interface types MUST be addable without changing the meaning of existing
  descriptions. A description that also contains an unknown interface type MUST remain usable through
  the known ones, with a warning.

**Description: parameters**

- **FR-009**: Each parameter MUST have a unique number (text), a name, a data type, an access mode, and
  an address for at least one interface. Description, group, unit, options, limits, step, default and
  display format are optional.
- **FR-010**: The address MUST be given per interface, in the form that the interface type defines (for
  Modbus: register area and zero-based register number; for a protocol that addresses by name: the
  name and index).
- **FR-011**: Data types MUST cover signed and unsigned integers of 8, 16 and 32 bits, 32-bit
  floating point, single bits and bit fields, and fixed-length text, with an explicit byte and word
  order that has a default for the whole device.
- **FR-012**: Access modes MUST be: read only, read and write, write only, and writable under a
  condition. A condition compares other parameters or the device state with constants and can be
  combined with "all" and "any"; it MUST carry a text that explains it to the user.
- **FR-013**: The description MUST be able to define how the "running" state of the equipment is read,
  so that "only while stopped" can be expressed as a condition.
- **FR-014**: A parameter MUST have either a unit or a list of options (value and text), or neither.
  Option lists MUST be definable once and usable by many parameters. A bit field has a text per bit.
- **FR-015**: Named special values MUST be allowed in addition to a numeric scale.
- **FR-016**: Minimum and maximum MUST each be a constant or a reference to another parameter or
  subparameter, expressed in displayed units.
- **FR-017**: Conversion between the device value and the displayed value MUST be defined together with
  the number of decimal places and MUST be linear: displayed = device value × multiplier / divisor +
  offset. The multiplier and divisor MUST NOT be zero, also when they come from another parameter. The scale or the decimal places MUST be allowed
  to come from another parameter. Converting a device value to the displayed value and back MUST give
  the same device value. Arbitrary formulas are not supported.
- **FR-018**: A parameter MUST be markable as: dangerous; communication setting; device-specific (such
  as calibration or serial number); secret (password); and volatile (a measured value). Dangerous,
  communication and device-specific parameters are excluded from a restore by default. Secret values are not
  saved, except with the user's explicit consent. Volatile values are saved for diagnosis, but MUST never be
  written; a missing one does not make a version incomplete (changed by FR-022a of
  [feature 003](../003-user-interface/spec.md)).
- **FR-019**: The description MUST be able to state what restoring needs: order of writing, pause after
  a write, a restart of the device, an unlocking step, and a command that makes the values permanent if
  the device otherwise loses them at power-off. A password for unlocking MUST be asked from the user; only
  a code that the manufacturer publishes in the manual may be written in the description, marked as such.
- **FR-020**: A parameter MUST be able to have a visibility condition of the same form as in FR-012.
  Hidden parameters are still included in a backup.
- **FR-021**: Each model or size whose defaults, limits, options or parameters differ MUST have its own
  complete description with its own identifier; a description MUST NOT contain variants. Where the
  device allows it, the identification rules MUST tell apart the models of one series.

**Description: subparameters**

- **FR-022**: A parameter MAY have subparameters, one level deep, each with its own number and address.
  The number of subparameters MAY differ between parameters.
- **FR-023**: Every property of a parameter except its number MUST be allowed at the parameter level, at
  the subparameter level or both; the subparameter's own property wins.
- **FR-024**: Uniform sets MUST be describable compactly (count, address step), and names of sets (e.g.
  "Motor 1", "Motor 2") MUST be definable once and usable by many parameters.
- **FR-025**: The structure MUST contain everything needed to show a parameter as an expandable row with
  a nested table.

**Values**

- **FR-026**: Each version MUST be one JSON file with: format version, date and time with the UTC offset,
  the origin of the values (read from a device, edited by hand, automatic copy before a restore), an
  optional comment and author, and the program version.
- **FR-027**: Each version MUST name the description (identifier and revision) and the device identity as
  read: model, firmware and serial number, where available.
- **FR-028**: Each version MUST be able to hold the connection data: interface type, adapter identity
  (serial number, hardware identifiers, last port name as a hint only) or network address, speed,
  frame format and device address. Connection data is optional.
- **FR-029**: Values MUST be a flat list of pairs "parameter = value", or "parameter[subparameter] =
  value" for a subparameter, e.g. `P02.01[2]`. The parameter number is text exactly as the manufacturer
  writes it; dots, hyphens and other characters in it have no structural meaning. Square brackets MUST
  NOT be used in parameter or subparameter numbers.
- **FR-030**: The stored value MUST be the device value before conversion, so that a later correction of
  the description does not change old versions.
- **FR-031**: Parameters that could not be read MUST be recorded separately with the reason, and the
  version MUST state whether it is complete.

**Archive and validation**

- **FR-032**: An archive MUST contain exactly one description and one or more versions of one
  device, and MUST be openable without any other file. A replacement device of the same model MAY continue
  the archive; each version carries the identity of the device it was read from. Saving adds a version and never changes an
  existing one.
- **FR-033**: All files MUST be readable in an ordinary text editor and independent of the regional
  settings of the computer.
- **FR-034**: Loading MUST validate required fields, types, uniqueness, references, limits, defaults and
  options, and MUST report each problem with the file, position, parameter and an understandable
  localized message. Unknown fields MUST be reported, so that typing mistakes are not lost.
- **FR-035**: Archives and descriptions MUST be treated as untrusted: limits on size, number of entries
  and nesting MUST apply, and exceeding them MUST give an error, not a failure of the program.
- **FR-036**: Any two sets of values of one device type MUST be comparable parameter by parameter, by device
  value: equal, different, present in only one, or not read in one. The same comparison MUST be usable
  for values just read from a device.

### Key Entities

- **Device description**: a device type; has interfaces, identification rules, groups, shared option
  lists and set names, and parameters.
- **Interface**: one way to connect; has a type and type-specific settings and search ranges.
- **Parameter**: one numbered setting or measured value; has an address per interface, representation,
  limits, access mode and marks.
- **Subparameter**: a data set or a member of a block; inherits from its parameter.
- **Option list**: named values used by one or more parameters.
- **Condition**: comparison of parameters or the device state with constants.
- **Version**: values of one physical device at one moment, with identity, connection data and
  completeness.
- **Archive**: one description and the history of versions of one device and its replacements.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: Three devices of different kinds (a frequency converter with data sets, a simple relay, a
  device with a block structure) can be fully described without any change to the program.
- **SC-002**: 100% of the values of a device with 2,000 values are identical after saving and opening on
  a computer with different regional settings.
- **SC-003**: Every kind of mistake listed in FR-034 is reported with the correct line in a set of
  deliberately damaged descriptions.
- **SC-004**: A person who knows the device manual can add a correct simple parameter in under 2 minutes
  by following an existing example.
- **SC-005**: Opening an archive with 2,000 parameters and 50 versions takes less than 2 seconds on an
  ordinary office computer.
- **SC-006**: No damaged, truncated or malicious file from the test set makes the program stop working,
  and none is opened as if it were valid.

## Assumptions

- This feature covers the files: their structure, loading, checking, conversion of values, and archives.
  Communication with devices, the search itself, restore, and the screens are separate features that use
  what is defined here.
- "CSV" in the first project description meant the JSON value files (confirmed by the user).
- Subparameters have one level. A block whose members themselves have data sets is described as several
  parameters in one group.
- The first interface types are Modbus over a serial line and Modbus over TCP. The OVEN protocol is used
  to check that the structure is extensible, and is not implemented here.
- One archive belongs to one device in use, together with its replacements of the same model; identical devices
  used side by side have separate archives.
- Many low-cost USB adapters have no unique serial number, so quick connection is a convenience and the
  identity of the device is always checked.
- Conversions are linear; devices with non-linear scales can be described only with raw values.
- Descriptions of the models of one series repeat their common parameters; a correction is made in each
  of them. Sharing parts between description files is out of scope.
- Descriptions are written by hand in a text editor; an editor for descriptions is out of scope.
- Descriptions contain plain text help; images and attached manuals are out of scope.
- The file name extension of the archive is chosen during planning.
