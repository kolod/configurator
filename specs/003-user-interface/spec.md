# Feature Specification: User Interface

**Feature Branch**: `003-user-interface`

**Created**: 2026-12-28

**Status**: Draft

**Input**: User description (translated from Ukrainian): "User interface: opening and saving parameter files;
parameters shown as a tree with a table, where [+] opens the subparameters (sets) if there are any; the columns
show the parameter number, name, value, description and unit; the table shows the value saved in the file in
offline mode, or the present value of the device in online mode, or it can be switched on to [the sentence was
not finished]; the table also has a comparison mode: versions in one file, between files, or a file and the online
device; connection to the device (only Modbus for now): after connecting, everything visible on the screen is
read and shown at once; load from the device to the PC (a file has to be chosen if none is open); load from the PC
to the device (first open a file, then go online, then load from the file)."

Decisions of the user (2026-12-28): the third display mode shows the value of the file and the value of the device
side by side. Offline, values are edited in the memory of the PC, and saving offers to update the last version or to
make a new one. Online, values are edited directly in the device; the file is updated only by the command to load from
the device to the PC, or after a question when going offline.

This feature is the window of the program. It uses the descriptions, versions and archives of
[feature 001](../001-device-file-format/spec.md) and the reading, search, changes and restore of
[feature 002](../002-modbus-rtu/spec.md). Their rules apply unchanged and are only referred to here, except those of the
search, which FR-015a and FR-015c replace, and two rules about measured values, which
FR-022a replaces: that they are not saved, and that a single one can be changed if the description allows it.

"File" below means an archive: one device description and the versions of the values. "Row" means one parameter or
subparameter in the table. "Diagnostic value" means the value of a parameter that can only be read, or that the
description marks as measured; all others are "settings".

## Clarifications

### Session 2026-12-28

- Q: Which decimal separators are accepted in entered numbers, and which one is shown? → A: Both the comma and the point
  are accepted, whatever the regional settings are; numbers are shown by the regional settings.
- Q: Which types of devices does the search of the connection dialog look for? → A: Only the type of one description:
  that of the open file, or the one chosen before the dialog.
- Q: When does the search end if a device has been found? → A: After the first answer on a port, the other addresses are
  tried there with the same speed and frame only, then the next port follows. The search begins with the highest
  supported speed.
- Q: When does the device of the previous session appear in the list with its mark? → A: Only after "Scan", if it
  answers and its identity matches. The search tries the saved settings first; if they are answered, it goes on with the
  other addresses at the same speed, otherwise with the full search.
- Q: Which settings does "Connect" use? → A: Only those of the device chosen in the list. The settings beside the list
  are for the search; "Connect" is not available until a device is chosen.
- Q: How is a device found whose description does not say what to read during a search? → A: By the usual full search,
  which reads the first readable parameter of the description. Every device that answers is listed, with a warning that
  it may have been identified wrongly.
- Q: Are the factory settings of the description tried before the long search, although it begins with the highest speed?
  → A: Yes, once on each port, after the saved settings.

### Session 2026-12-29

- Q: How are several properties of one row shown by colour at the same time? → A: Each has a place of its own: the
  background of the row for a difference between file and device, the text of the value for a difference from the default
  value, the text of number and name for the access.
- Q: Which parameters count as "restricted writing"? → A: Only those with a write condition in the description, whether it
  is fulfilled at the moment or not.
- Q: When does the background show a difference between file and device? → A: Always when there is a connection and an open
  file, whatever the table shows; also for the differences of a comparison.
- Q: Can the user switch the colours off? → A: No, they are always on; the details of the chosen row explain them.
- Q: Which measured values are saved in the file for diagnosis? → A: All that can be read: the record of faults, counters and
  momentary readings, as a snapshot of the time when the version was read.
- Q: Do parameters that can only be read count as differences? → A: Not for the background while online. A comparison has
  two modes: "settings", which leaves them out, and "everything", which counts them like the others.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Look at a parameter file (Priority: P1)

A technician opens a parameter file without any device. They see all parameters as a tree with a table, open a
parameter with sets by [+], choose another version, and find a parameter by its number or name.

**Why this priority**: every other function is shown in this table. Alone it is already useful for reading a
backup in the office.

**Independent Test**: open a file with several versions and with parameters with and without subparameters, and
compare the shown rows with the content of the file.

**Acceptance Scenarios**:

1. **Given** the program without a file, **When** a file is opened, **Then** the table shows the number, name,
   value, unit and description of every parameter of its last version, in the groups and order of the description.
2. **Given** a parameter with four sets, **When** [+] is pressed, **Then** its four subparameters appear below it
   with their own values and units, and [-] hides them again. A parameter without subparameters has no [+].
3. **Given** a file with three versions, **When** another version is chosen, **Then** the table shows its values,
   and the time, comment and completeness of the version are visible.
4. **Given** a value that was not read, or is not in the list of options, **When** it is shown, **Then** the reason
   or the raw value is visible, and it cannot be mistaken for a normal value.
5. **Given** a damaged file or one of a newer format, **When** it is opened, **Then** all problems are listed, and
   the file that was open before stays open.
6. **Given** a file in which one value differs from its default, one parameter is read-only and one has a write condition,
   **When** it is shown, **Then** each of the three is emphasised in its own way, all other rows look as usual, and the
   details of each say what the emphasis means.

---

### User Story 2 - Connect and see the present values (Priority: P2)

A technician connects a converter by a USB to RS-485 adapter and goes online. The rows on the screen are read
first and shown at once; scrolling or opening a parameter reads the rows that come into view.

**Why this priority**: seeing the present values within seconds is the most frequent task on site, and it is safe,
because nothing is written.

**Independent Test**: connect to a simulated device, scroll and open parameters, and compare the shown values with
its registers; the device received only read requests for rows that were visible.

**Acceptance Scenarios**:

1. **Given** an open file with a saved connection, **When** the technician scans, **Then** the saved settings are tried
   first, the device appears with the mark of the previous session, and after it is chosen and connected the visible
   rows show its values.
2. **Given** no open file, **When** the technician connects, **Then** they first choose the description of the
   device.
3. **Given** the online mode, **When** the table is scrolled, filtered or a parameter is opened, **Then** rows that
   have become visible and have no value yet are read before all others.
4. **Given** unknown settings of the device, **When** a search is started, **Then** the current attempt and the
   progress are visible, every device found appears in the list at once, and the search can be stopped.
5. **Given** a device that does not match the description or the file, **When** it is connected, **Then** the
   difference is shown, and loading into the device is not possible where feature 002 forbids it.
6. **Given** the online mode and an open file, **When** the display of both values is switched on, **Then** each
   visible row shows the value of the file and of the device side by side, and rows that differ are marked. **When** only
   the values of the device are shown, **Then** these rows still have the background of a difference, and the details of
   the row tell the value of the file.
7. **Given** the online mode, **When** the cable is unplugged, **Then** the program says that the connection is
   lost, and the values read before are marked as no longer present values.
8. **Given** a description without identification data, **When** the technician scans, **Then** every device that answers
   is listed as "not identified" with the warning that it may be of another type, and the warning stays visible after
   connecting.
9. **Given** three devices on one line and one with factory settings on another, **When** the technician scans, **Then**
   all four are listed, the one with factory settings before the long search begins.

---

### User Story 3 - Load from the device to the PC (Priority: P3)

The technician makes a backup: all parameters are read and saved as a new version in the file.

**Why this priority**: the backup is the purpose of the program; it needs the connection of story 2.

**Independent Test**: load from a simulated device into a new and into an existing file, and compare the saved
version with the registers.

**Acceptance Scenarios**:

1. **Given** an online device and an open file, **When** loading from the device ends, **Then** the technician chooses
   a new version (preselected) or updating the last one, and the file holds all values; the other versions are
   unchanged.
2. **Given** an online device and no open file, **When** loading from the device is started, **Then** the technician
   first chooses a new or an existing file; if they cancel, nothing is read or saved.
3. **Given** loading in progress, **When** it is cancelled or some parameters are refused, **Then** the technician
   sees what is missing and decides whether to save an incomplete version.
4. **Given** no open file, **When** an existing file of another device type is chosen, **Then** it is refused with the
   reason before anything is read.
5. **Given** values that were read, **When** saving them fails, **Then** they are not lost and can be saved elsewhere.

---

### User Story 4 - Compare (Priority: P4)

The technician asks what has been changed since the last visit. They compare the saved version with the device, two
versions of one file, or versions of two files, and see only the differences.

**Why this priority**: it finds the cause of many faults without writing anything, and it shows what a restore
would change.

**Independent Test**: compare two sources with known differences in each of the three combinations; exactly the
known differences are shown.

**Acceptance Scenarios**:

1. **Given** a file with two versions, **When** they are compared, **Then** both values stand side by side in each
   row, and different rows are marked.
2. **Given** a comparison, **When** "only differences" is chosen, **Then** only the rows that differ remain, together
   with the parameters they belong to.
3. **Given** a second file of the same device type, **When** it is chosen as the other side, **Then** a version of it
   is compared with the open one, and the second file is not changed.
4. **Given** an online device, **When** a version is compared with it, **Then** all needed parameters are read, not
   only the visible ones, and a parameter that is not read yet is never shown as equal.
5. **Given** files of different device types, **When** they are chosen, **Then** the comparison is refused with the
   reason.
6. **Given** two versions between which the device had a new fault, but no setting was changed, **When** they are compared,
   **Then** no difference is counted; **When** the mode "everything" is chosen, **Then** the rows of the record of
   faults are marked as different.

---

### User Story 5 - Load from the PC to the device (Priority: P5)

The technician opens a file, goes online and loads a version into the device. Before anything is written they see the
device and the list of changes, and confirm.

**Why this priority**: it is the purpose of a backup, but it can damage equipment; it relies on all earlier stories.

**Independent Test**: load a version into a simulated device that accepts, refuses or stops answering; the shown
report agrees with its registers.

**Acceptance Scenarios**:

1. **Given** no open file or no connection, **When** the technician looks for this command, **Then** it is not
   available, and the program tells which step is missing.
2. **Given** an open file and an online device, **When** loading into the device is started, **Then** the device, the
   version, all changes with present and new values, the excluded parameters with reasons and the additional steps are
   shown, and nothing is written yet.
3. **Given** this list, **When** the technician confirms, **Then** the present values are saved as a version first,
   the changes are written, and a report shows the result of every parameter.
4. **Given** required decisions, such as another serial number, **When** one of them is not made, **Then** the
   confirmation is not possible, and the missing decision is named.
5. **Given** writing in progress, **When** it is cancelled or fails, **Then** the report lists the written, failed,
   unknown and not attempted parameters, and names the version from which the technician can return.

---

### User Story 6 - Change single values (Priority: P6)

The technician corrects a value in the table instead of loading a whole version. The value is entered in the units of
the manual or chosen from the list of options. Offline the change stays in the memory of the PC until it is saved in
the file; online it goes into the device.

**Why this priority**: it is the purpose of parametrising, but the online part writes to equipment and relies on the
connection, and the offline part on the file.

**Independent Test**: change values offline and check the file after each way of saving; change values of a simulated
device and check its registers, the file before and after going offline, and the requests sent without confirmation.

**Acceptance Scenarios**:

1. **Given** a parameter with limits, **When** a value outside them or between two steps is entered, **Then** it is
   refused with the limits or the nearest valid values, and never rounded.
2. **Given** a read-only parameter, **When** the technician tries to change it, **Then** no entry is possible, and
   the reason is shown.
3. **Given** regional settings with a decimal comma, **When** "5.5" or "5,5" is entered, **Then** both give the same value,
   shown as "5,5"; "1.234,5" is refused.
4. **Given** the offline mode, **When** values are changed, **Then** the rows are marked as changed, the file stays as
   it was, and each change can be taken back until it is saved.
5. **Given** changes of the last version, **When** save is pressed, **Then** the technician chooses between a new
   version (preselected) and updating the last one.
6. **Given** that updating is chosen and the last version was read from a device, **When** it is about to be replaced,
   **Then** the program warns that this backup will be lost and asks for confirmation.
7. **Given** the online mode, **When** a new value is entered, **Then** the device, the parameter, the present and the
   new value are shown, and after the confirmation the value is written, read back and shown with its result.
8. **Given** a confirmation that is declined, or a refusal by the device, **When** the entry ends, **Then** the row
   shows the value that is in the device.
9. **Given** values changed in the device and not saved in the file, **When** the technician goes offline, **Then** the
   program asks whether to load the values from the device into the file first, to go offline without that, or to stay
   online.

### Edge Cases

- The window is closed while values are written, or with values that are not saved.
- The file is changed, moved or deleted by another program while it is open, or stands on a write-protected disk.
- The table is scrolled quickly through thousands of rows: rows that are not visible any more must not delay the
  visible ones.
- All parameters are opened by one command while online: the visible rows are read, not everything.
- A value depends on another parameter that is not visible (its scale, limit or visibility): that parameter is read
  too, and until then the value is shown as undetermined.
- A parameter is hidden by the visibility condition of the description, and the condition changes or is unknown.
- The device refuses to read a visible parameter: the reason stands in the row, and the row is not asked again and
  again while it is visible.
- The versions compared were made by different revisions of the description, or have parameters it does not know.
- A row is compared that was not read in one of the versions: it is neither equal nor different.
- No description is available at all, neither shipped nor in the folder of the program.
- The adapter is unplugged while the connection settings are being chosen, or during the search.
- A device of another type answers the search for a description without identification data: it is listed as "not
  identified" with the warning, and its values may be shown wrongly.
- The connection is lost after values were changed in the device: they can no longer be read completely.
- A changed value is the scale or the limit of others: their display and validity change too, also while the change is
  not saved.
- "1.234" is entered by somebody who means one thousand two hundred and thirty-four: it is 1.234. The value is shown in the
  regional format in the row, and online also in the confirmation, before it has any effect.
- A file with another revision of the description is opened while online: the same numbers may mean something else.
- The copy before loading into the device cannot be saved, because the disk is full or write-protected.
- Values are changed offline, and then the technician goes online.
- The version that is changed is not the last one, so updating the last one would replace something else.
- A secret value or a password must not appear on the screen by accident.
- A parameter with a write condition differs from the file and from its default value: all three emphases are visible together.
- A row that is emphasised is chosen, or Windows uses a high-contrast theme: the row stays readable, and the details still
  tell the meaning.
- The device refuses a measured value, or a file was saved by an earlier version of the program without them: the version is
  not incomplete because of this, and the row says that there is no value.
- The device had a new fault after the backup: the mode "settings" does not show it as a difference, "everything" does.
- Long German names, Japanese text, a high screen resolution or enlarged text.

## Requirements *(mandatory)*

### Functional Requirements

**Files**

- **FR-001**: The user MUST be able to open a parameter file by a dialog, by dropping it on the window and by passing
  it when the program is started. One file is open at a time; a second one can be chosen only for comparison.
- **FR-002**: A file with problems MUST be handled as feature 001 requires; all its problems MUST be listed with
  their positions and MUST be copyable as text.
- **FR-003**: When saving, the user MUST be able to choose between a new version, which is preselected, and updating
  the last version, and to give a comment. Saving into a new file MUST also be possible. An existing version is never
  edited: updating means that a new version is added and the last one is deleted in one step, so that a failure leaves
  the file as it was. All versions except the last one MUST stay unchanged.
- **FR-004**: Updating the last version MUST be offered only if the values to save were made from it or were read from
  the device. It counts as a deletion and MUST be confirmed; if the replaced version was read from a device or is the
  copy made before a restore, the user MUST be warned that this backup will be lost.
- **FR-005**: The user MUST be able to see the versions of the file with time, origin, comment, device identity and
  completeness, and to choose the one that is shown.
- **FR-006**: Values that are not saved MUST be marked as such, and the program MUST ask before they are lost by
  closing, opening another file, choosing another version or loading from the device. If saving fails, the values MUST
  be kept and the cause shown.

**Table**

- **FR-007**: Parameters MUST be shown as a tree with columns: number, name, value, unit, description. Groups of the
  description and parameters with subparameters can be opened and closed, each alone or all together.
- **FR-008**: Values MUST be shown as the description defines: conversion, decimal places, option texts, special
  names. The raw value, except that of a secret, and the full description of the chosen row MUST be available to the user.
- **FR-009**: A missing, unknown, undetermined or hidden (secret) value MUST be distinguishable from a normal one by
  text or a sign, not only by colour. Secret values MUST be masked in the table, the
  details, the lists of changes, the reports and while they are entered; there they are named only as "changed".
- **FR-009a**: The table MUST emphasise three properties of a row by colour, each in a place of its own, so that none
  hides another: a value that differs between the file and the connected device by the background of the whole row; a
  value that differs from the default value of the description by the colour and weight of the text of the value; the
  access by the colour of the text of number and name, with one colour for read-only, one for restricted writing, and
  the usual one for parameters that can be read and written. Restricted writing means that the description has a write
  condition for the parameter; the colour does not depend on whether the condition is fulfilled at the moment, and the
  condition is told in the details of the row.
- **FR-009b**: With a connection and an open file the background of FR-009a MUST be shown whether the table shows one value
  or both; if only the value of the device is visible, the details of the row MUST tell the value of the file. Only values
  that were read for the visible rows anyway are compared; this MUST NOT cause further requests. Diagnostic values MUST NOT
  have this background, except in a comparison in the mode "everything", so that they do not distract from the settings. Rows that differ in a comparison have the same
  background, by the rules of its mode (FR-027a). A row that is not comparable has none. After a lost
  connection the emphasis stays as long as the old values are shown.
- **FR-009c**: A value MUST be compared with its default by device value, each shown value for itself, and an entry that
  is not saved like any other value. There MUST be no emphasis if the description has no default, if the value is unknown,
  if it is a diagnostic value, or if it is secret, because this would tell something about it. Closed parameters and groups are not emphasised for values below them,
  except for the number of differences (FR-027).
- **FR-009d**: The emphases MUST always be on. The details of the chosen row MUST name in words every emphasis that
  the row has. They MUST NOT replace any sign or text of FR-009 and FR-027.
- **FR-010**: The user MUST be able to find rows by a part of the number, name or description, and to reach every
  function by the keyboard.
- **FR-011**: Parameters whose visibility condition is false MUST be hidden, with the possibility to show them.
- **FR-012**: The window MUST always show which source the values come from: the file and version, or the device with
  its model, port and address; and whether the description was verified on real hardware.
- **FR-013**: In offline mode the table MUST show the values of the chosen version with the changes not yet saved; in
  online mode the present values of the device. In online mode with an open file the user MUST be able to switch on
  both: the value of the file and the value of the device side by side, with the differing rows marked. This display
  always follows the mode "settings" of FR-027a and reads only visible rows, as FR-016 says; a complete comparison is made by FR-030.

**Connection**

- **FR-014**: The connection dialog MUST have a list of the devices found, the choice of the protocol with its settings,
  and the commands "Scan", "Connect" and "Close". "Connect" MUST connect to the device chosen in the list, and MUST NOT
  be available without one. The settings MUST apply only to the search: port, speed, frame and address are each either
  left open, which is preselected, or given, and then only this value is tried, also instead of a saved one; timeout
  and number of repetitions can be changed as well. Only Modbus RTU is offered; if the description has no such
  interface, the user MUST be told.
- **FR-015**: Without an open file, the user MUST choose a description from the shipped ones, those in the folder of
  the program, or a description file. This is done before the connection dialog; the search looks only for devices of
  this description, or of that of the open file.
- **FR-015a**: The search MUST list every device it finds, as soon as it answers, and MUST NOT end with the first
  one. A device that answers but contradicts the description MUST be listed too, marked as another type. The saved
  settings of the previous session are tried first, if there are any, then once on each port the factory settings of
  the description; an answer counts as the first one on that port. Otherwise, on each port the speeds of the
  description are tried from the highest to the lowest. After the first answer on a port, only the remaining
  addresses are tried there, with the speed and frame of that answer; then the next port follows. The user MUST be
  able to stop the search at any time; the devices found so far stay in the list. This replaces the search order and
  the end at the first device of features 001 and 002.
- **FR-015b**: Opening the connection dialog MUST NOT send anything to a device. A device found by the search whose
  identity matches the previous session MUST be marked in the list, by a sign and a text, not only by colour. The
  identity matches if the serial numbers are equal or, if there is none on both sides, if the model, speed, frame and
  address are equal. If its identity cannot be read, it MUST NOT be marked. The previous session is the connection saved
  in the open file; without one, the last successful connection, also from an earlier run of the program.
- **FR-015c**: If the description has no identification data, that is no rule that confirms the type of the device,
  the same search MUST be offered, and MUST read only the parameter that the description names as harmless for this
  purpose or, without one, its first readable parameter; for a device that answers also what the description names as
  model, firmware and serial number. This replaces the rule of feature 001 that no search is offered then. Every
  device that answers, except that of the previous session (FR-015b), MUST be listed as "not identified", with the
  warning that it may be of another type. The warning MUST be shown again when such a device is chosen for connecting, and MUST stay visible while it is
  connected. It does not replace the confirmation of the model that feature 002 requires before writing.
- **FR-016**: After connecting, the program MUST read the visible rows at once and show each value as soon as it is
  known. Rows that come into view MUST be read before anything else; rows that have left the view before being asked
  MUST NOT be read. A row that is waiting for its value MUST be recognisable.
- **FR-017**: A value MUST be read once when its row becomes visible. The user MUST be able to read the visible rows
  again by a command. After a value was written, the shown rows that depend on it MUST be read again. Continuous
  repeated reading is not offered.
- **FR-018**: The result of comparing the device with the description and with the file MUST be shown after
  connecting. Going online MUST NOT write anything to the device.
- **FR-019**: The user MUST be able to disconnect at any time. A running operation is cancelled first; if it was writing, its
  report is shown. After a lost connection the program MUST offer to
  connect again, and MUST mark the values read before as old.
- **FR-020**: The user MUST be able to open the record of exchanged frames, and to copy it.

- **FR-021**: The connection belongs to the description that was used for connecting. If a file is opened while
  online, the connection MUST be kept only if the description in the file is identical byte for byte; otherwise the
  user MUST be asked, and going on disconnects the device first. FR-038 applies to this as well.

**From the device to the PC**

- **FR-022**: Loading from the device MUST read all parameters, also those not visible, show the progress, be
  cancellable, and end with saving in the open file as FR-003 says.
- **FR-022a**: Diagnostic values MUST be read and saved too, as far as the device gives them: the record of faults,
  counters and momentary readings. They are a snapshot of the time of reading, and the details of the row MUST say so.
  One that cannot be read MUST be recorded with its reason. If the description marks it as measured, this MUST NOT make the
  version incomplete, because it is not needed for loading into the device; but the user MUST be told before saving how many
  measured values could not be read, and MUST be asked as in FR-024 if the reading was cancelled or interrupted among them. They MUST never be written into a device, and cannot be edited. A version made from another one by editing
  keeps them. Secret ones follow FR-025. This replaces the rule of feature 001 that measured values are not saved.
- **FR-023**: If no file is open, the user MUST choose a new or an existing file before reading starts. The file
  chosen becomes the open file, if FR-021 allows it.
- **FR-024**: Before an incomplete version is saved, the missing parameters MUST be shown with their reasons, and the
  user MUST decide. A version MUST NOT be saved into a file of another device type.
- **FR-025**: Secret values MUST be saved only with the consent of the user for this saving. If the last version holds secret
  values and is updated without this consent, the user MUST be told that they will be lost.

**Comparison**

- **FR-026**: The user MUST be able to compare: two versions of the open file; a version of the open file and one of a
  second file; a version of either file and the connected device.
- **FR-027**: The comparison MUST show both values side by side in the same tree, name both sources, mark every row that its mode
  includes (FR-027a) as equal, different, present on one side only or not comparable, and show the number of differences.
  Closed parameters and groups MUST show that they contain differences.
- **FR-027a**: Every comparison of FR-026, of versions, files or with the device, MUST have two modes between which the user can
  change while it is shown: "settings", which is preselected and leaves out the diagnostic values, and "everything". In the
  mode "settings" the rows of diagnostic values still show both values, but have no mark or background, are not counted,
  and are left out by "only differences" and by the next and previous difference. The present mode MUST be visible.
- **FR-028**: The user MUST be able to show only the differences, and to go to the next and the previous one.
- **FR-029**: Values MUST be compared by device value, as feature 001 defines. The second file MUST NOT be changed.
  Only files of the same device type can be compared.
- **FR-030**: Comparison with the device MUST read all compared parameters with progress; the visible rows come first.

**From the PC to the device**

- **FR-031**: Loading into the device MUST be possible only with an open file and a connected device. The chosen
  version is loaded; changes that are not saved MUST be saved first, so that the file shows what was loaded. If the
  command is not available, the missing step MUST be named.
- **FR-032**: Before writing, the program MUST show everything that feature 002 requires to be presented: the device,
  the changes with present and new values, the exclusions with reasons, the additional steps and the required
  decisions. Marked parameters can be included only one by one or by a separate choice for each kind of mark; the list
  MUST then be made again without reading the whole device again. The user MUST be able to decline the copy of the
  present values explicitly; this is never preselected.
- **FR-033**: Writing MUST start only by a confirmation given for exactly the list shown. The confirmation MUST NOT be
  the preselected button, and no required decision may be made in advance by the program.
- **FR-034**: During writing the progress MUST be visible and cancellation possible. Closing the window MUST NOT end the
  program before the present request is finished and the report is shown.
- **FR-035**: After writing, the report MUST show the result of every parameter, the version saved before writing, the
  differences found by the last reading and whether the device has to be restarted, and MUST be copyable as text. If
  the copy could not be saved, the report MUST give the cause and say that nothing was written. The chosen version
  MUST stay chosen, although the copy is now the last one. The table MUST then show values read from the device after
  writing.

**Changing values**

- **FR-036**: In offline mode the user MUST be able to change values of the chosen version in memory. Changed rows MUST
  be marked, and each change and all changes together MUST be revocable until they are saved. The file MUST NOT change
  before saving. The saved version MUST have the origin "edited by hand". Changes MUST be kept when going online.
- **FR-037**: In online mode a value entered in the table MUST be meant for the device. Before it is written, the
  program MUST show the device, the parameter, the present and the new value, all warnings and decisions of feature
  002, and whether the parameter is marked as dangerous, as a communication setting or as device-specific, and MUST
  require a confirmation for each entry. This display SHOULD be short, so that a change without special decisions
  needs only one more action. The result MUST be shown in the row, and the row MUST show the value read back.
- **FR-038**: Changes in the device MUST NOT change the file by themselves. The file is updated by loading from the
  device (FR-022). When the user goes offline, closes the program or opens another file after changing single values
  in the device that were not loaded into the file, the program MUST ask whether to load them first, to go on without
  that, or to stay online.
- **FR-039**: If the connection is lost before that, the user MUST be told which values were changed in the device, and
  MUST be offered to connect again, or to save what was read as an incomplete version.
- **FR-040**: Every entered value MUST be checked by the rules of the description at once. An invalid one MUST be
  refused with the reason, never corrected. In entered numbers the
  comma and the point both separate the decimal places, whatever the regional settings are. A number with more than one
  separator, or with separators of thousands, MUST be refused. Numbers MUST be shown by the regional settings, without
  separators of thousands.

**General**

- **FR-041**: The window MUST stay usable during every reading, writing and search, and while files are opened and
  saved. Commands that are not possible at the time MUST be disabled.
- **FR-042**: All texts MUST be available in English, Ukrainian, German, French, Spanish and Japanese, follow the
  language of the system, or be English if it is another one, and be switchable without a restart. No text may be cut
  off in any of them.
- **FR-043**: The program MUST be one file that runs without installation or administrator rights. It MUST remember the
  language, the window layout and the last connection only in a file next to itself; without write access it MUST work
  without remembering them.
- **FR-044**: An unexpected error MUST be shown with a text that can be copied, and MUST NOT lose values that are not
  saved where this can be avoided.
- **FR-045**: The behaviour described here (modes, order of reading, availability of commands, protection of values not
  saved) MUST be testable automatically with the simulated device, without a window.

### Key Entities

- **Open file**: the archive in use, the chosen version, and the changes that are not saved.
- **Online changes**: the values changed in the device since the last loading from it.
- **Source**: where a set of values comes from: a version of the open file, a version of a second file, or the device.
- **Row**: a group, parameter or subparameter with its value, state (normal, waiting, not read with reason, old,
  masked) and, in a comparison, the second value and the result.
- **Connection**: the settings, the device found and its identity, and the state: offline, connecting, online, lost.
- **Operation**: loading from the device, loading into the device, changing a value, comparison or search, with
  progress, cancellation and a report.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A file with 2,000 parameters and 50 versions is shown within 3 seconds, and scrolling through it has no
  visible delay (under 0.1 seconds).
- **SC-002**: With the answer times of a real frequency converter, the first value appears within 1 second after the
  connection is made, and a screen of 30 rows is complete within 5 seconds.
- **SC-003**: During searching, connecting, showing, comparing and loading from the device, the simulated device receives no write
  request in 100% of the tests.
- **SC-004**: A technician who knows the device makes a first backup into a new file in under 3 minutes without
  instructions, not counting the reading itself.
- **SC-005**: In tests with known differences, each kind of comparison shows exactly those that its mode includes, and no row
  that was not read is shown as equal.
- **SC-006**: No path through the program leads to a write request without the list of changes and its confirmation;
  each required decision has a test that fails if it is left out.
- **SC-007**: In tests that interrupt saving at every step, the file always holds either the old or the new state, and
  no version other than an updated last one ever changes.
- **SC-008**: No tested way of leaving the online mode loses the knowledge of changed values without a question.
- **SC-009**: The window reacts to the user within 0.2 seconds during every operation, also while the device does not
  answer.
- **SC-010**: In all six languages, at normal and at 200% text size, no text is cut off in any window.
- **SC-010a**: Every emphasised text has a contrast of at least 4.5 to 1 with its background, in every combination of the
  emphases; with a high-contrast theme of Windows only the colours of the theme are used, and weight, signs and details
  remain. The emphases send no additional request to the device.
- **SC-010b**: After loading from the simulated device 100% of the readable diagnostic values are in the file. Two versions
  that differ only in diagnostic values show 0 differences in the mode "settings" and exactly these in "everything".
- **SC-011**: The same program file starts and shows a parameter file on Windows 7 SP1, 8.1, 10 and 11.
- **SC-012**: A backup, a comparison and a restore are carried out completely on at least one real frequency
  converter before the first release.

## Assumptions

- The users are technicians who know the device and its manual; there are no user accounts or roles.
- "Load from the device to the PC" is the backup and "load from the PC to the device" the restore of feature 002, with
  all its rules, including the copy of the present values before writing.
- "Everything visible on the screen" means the rows in the visible part of the table; the rest is read when it comes
  into view or by a command that needs all parameters.
- "Direct editing in the device" still asks for a confirmation of each entry, because the constitution allows no write
  without it. "Updating the last version" is a confirmed deletion together with a new version, because the constitution
  forbids changing a version.
- Continuous monitoring is outside the scope of the constitution, so values are read once and again on request. If it
  is wanted, the constitution has to be amended first.
- One device is connected and one file is open at a time.
- Deleting versions other than by FR-003, printing, export to other formats and an editor for descriptions are not
  part of this feature.
- The program contains the descriptions that are published in the project. There are none yet; the description of the
  user's own converter is private and is loaded from a file or an archive.
- How the tree with a table is built, and with what means, is decided in the plan.
- The library of features 001 and 002 may get additions if a requirement here needs them; its safety rules stay.
