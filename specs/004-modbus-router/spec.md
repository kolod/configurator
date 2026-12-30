# Feature Specification: Modbus RTU through a Router

**Feature Branch**: `004-modbus-router`

**Created**: 2026-12-29

**Status**: Draft

**Input**: User description (translated from Ukrainian): "Add a new method of connecting Modbus through a repeater. It can be used
for any device that has Modbus RTU. The port can be opened from the program to the router as well as the other way round. A
router program has to be built too (like the main one on .NET Framework 4.8), with a graphical interface and a command line mode,
so that this can be tried at once."

Decisions of the user (2026-12-29): the connection between the two programs is protected by a common key and encrypted. The main
program also works with ready-made converters of other manufacturers, with a limited set of commands. The router of this project
is recognised automatically on connecting; an unprotected connection to it is not supported. Foreign converters are set up only with their own tools;
whether one speaks Modbus TCP or passes on raw Modbus RTU is recognised automatically; and where possible the program shows which router or converter is connected. What common converters do, with the sources, is in [converters.md](converters.md).

The *router* is a program on a computer near the device. It is connected to the device by a serial line and to the main program
by a network, and passes the requests and answers on. The *main program* is the configurator of
[feature 003](../003-user-interface/spec.md). *Line* means a serial port of the router with the devices on it. *Network
connection* means the connection between the two programs; each of them can be the *waiting side*, which opens a network port, or
the *calling side*, which connects to it.

A *foreign converter* is a ready-made device of another manufacturer that joins a serial line to a network. There are two kinds: a
*translating* one speaks Modbus TCP on the network side, and a *transparent* one passes bytes on without understanding them. "Router" alone
always means the program of this project.

All rules for the exchange, reading, writing, restore and search of [feature 002](../002-modbus-rtu/spec.md) and
[feature 003](../003-user-interface/spec.md) apply unchanged unless this document says otherwise.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Work with a device through a router (Priority: P1)

A technician sits at a desk; the frequency converter is in a hall. On a computer beside the converter the router is started with
the serial port to use. In the main program the technician chooses the connection through a router, enters its address, and
then works as if the converter were connected to their own computer: search, read, compare, back up, change, restore.

**Why this priority**: it is the purpose of the feature. It needs no change of device descriptions, so it is useful for every
Modbus RTU device at once.

**Independent Test**: start the router with a simulated device on its line, connect the main program to it, and compare values,
requests to the device and reports with those of a direct connection.

**Acceptance Scenarios**:

1. **Given** a router waiting for a connection and a description with Modbus RTU, **When** the technician enters the address of the router
   and starts the search, **Then** the devices on the lines that the router offers are listed as with a direct connection.
2. **Given** a device found through the router, **When** the technician connects, **Then** the visible rows are read, and the window
   shows the router, its line and the address of the device.
3. **Given** this connection, **When** a version is loaded from the device, **Then** it has the same values as one loaded through a direct
   connection.
4. **Given** this connection, **When** a value is changed or a version is restored, **Then** the confirmation names the router, its line and the
   address of the device, and all safety rules apply as with a direct connection.
5. **Given** a file whose last version was read through a router, **When** the technician connects again, **Then** the same router and
   line are proposed first.
6. **Given** a router with a key, **When** the main program connects with a wrong key or none, **Then** it is refused with this reason, learns
   nothing about the lines, and nothing is sent to a line.
7. **Given** the address of a router, **When** the main program connects, **Then** it recognises the router without being told, and all functions are
   available.

---

### User Story 2 - Let the router call the program (Priority: P2)

The computer beside the device cannot be reached from outside, or nobody there may open a network port. The technician lets the main program
wait for a router. The person beside the device enters the address of the technician in the router, and the router calls.

**Why this priority**: without it many real networks cannot be used; but story 1 is useful alone in a simple network.

**Independent Test**: repeat the test of story 1 with the roles of the waiting and the calling side exchanged.

**Acceptance Scenarios**:

1. **Given** the main program waiting for a router, **When** a router calls, **Then** the technician sees its name and address and
   can search for devices on its lines.
2. **Given** the program is waiting, **When** the technician stops it or closes the dialog without connecting, **Then** the network
   port is closed at once.
3. **Given** a router that calls while the main program is not waiting yet, **When** the program begins to wait, **Then** the router is connected
   without any action on its side.
4. **Given** a connection made in this direction, **When** the technician works with the device, **Then** everything behaves as in
   story 1.

---

### User Story 3 - Run the router with a window (Priority: P2)

A person beside the device, who may know nothing about parameters, copies one file to the computer, starts it, chooses the serial
port and either the network port to wait on or the address to call. The window shows whether the main program is connected and
whether the device answers.

**Why this priority**: the first story needs a router that can be started; the window is what most people will use.

**Independent Test**: start the file from an empty folder on a computer without other software, make a connection, unplug and
plug in the adapter and the network, and compare what the window shows with what happened.

**Acceptance Scenarios**:

1. **Given** the router started for the first time, **When** the person looks at the window, **Then** the serial ports present, the
   addresses of the computer and the choice between waiting and calling are visible, and nothing is open yet.
2. **Given** a running router, **When** a main program connects or disconnects, **Then** the window shows its address and the
   present state.
3. **Given** a running router, **When** requests pass, **Then** the window shows the number of requests, answers and missing answers and the
   settings of the line in use.
4. **Given** the network port is in use or the serial port cannot be opened, **When** the person starts the router, **Then** the
   cause is told in their language.
5. **Given** a running router, **When** the person stops it or closes the window, **Then** both ports are released, and if a main
   program is connected, a question is asked first.

---

### User Story 4 - Run the router from the command line (Priority: P3)

A technician starts the same router file from a console or a script, with all settings as arguments, for a quick test or on a
computer that nobody operates.

**Why this priority**: it does the same as the window, for fewer people, but makes testing and automation simple.

**Independent Test**: start the router by a script in both directions, make a backup with the main program, end the router, and check
its messages and its exit code.

**Acceptance Scenarios**:

1. **Given** a console, **When** the router is started with a serial port and a network port or an address to call, **Then** it works without a window
   and writes every change of its state as a line of text.
2. **Given** a wrong or missing argument, **When** it is started, **Then** it opens nothing, names the mistake, and ends with an exit code other than zero.
3. **Given** a running router, **When** it is interrupted from the keyboard, **Then** it finishes the present request, releases both ports and
   ends.
4. **Given** a console, **When** the help or the list of serial ports is asked for, **Then** it is written, and nothing is opened.

---

### User Story 5 - Use a converter of another manufacturer (Priority: P3)

A serial-to-network converter is already mounted beside the device. The technician enters its address in the main program. The program finds that it is not
the router of this project, says what is not available, and the technician works with the device with the settings that the converter has.

**Why this priority**: it saves a computer beside the device where a converter exists, but the first four stories do not need it.

**Independent Test**: repeat the reading, change and restore of story 1 against a simulated translating and a simulated transparent converter, each
as the waiting and as the calling side, and check that they receive nothing but requests of ordinary Modbus.

**Acceptance Scenarios**:

1. **Given** the address of a foreign converter, **When** the technician connects, **Then** the program says that it is not a router of this project, that the
   connection is not protected, and which functions are missing, and goes on only after the technician agrees.
2. **Given** a foreign converter of either kind, **When** the search is started, **Then** the program finds out the kind by itself, and only the addresses of devices are searched, because speed and frame are set in the
   converter.
3. **Given** a device found in this way, **When** it is read, changed or restored, **Then** the values and the safety rules are the same as with a direct
   connection.
4. **Given** the main program waiting, **When** a foreign converter calls and first sends its own greeting or signs of life, **Then** these are not taken for answers,
   and the work goes on.
5. **Given** a router that was used before, **When** the program calls it and something else answers under its address, **Then** the program does not take it silently for a foreign
   converter, but warns that the router was expected.
6. **Given** a foreign converter that tells its manufacturer and model, **When** the technician connects, **Then** both are shown; **given** one that tells nothing, **Then** it is
   shown as an unknown converter with its address.
7. **Given** the main program waiting with a key entered, **When** something that is not a router calls, **Then** it is refused without a question, and the waiting goes on.

### Edge Cases

- The network connection breaks after a write request was sent to the router and before the answer came back.
- The network is slow or stands still for some seconds, and an answer arrives after its request was given up.
- The main program ends without closing the connection, or its computer goes to sleep.
- A request reaches the router after a long delay, when the main program has already reported it as failed.
- A second main program connects to a router that is in use, or a second router calls.
- The serial adapter is unplugged from the router and plugged in again, perhaps as another port.
- The router has several serial ports, and the search is made on all of them.
- Router and main program run on the same computer.
- The router and the main program are of different versions.
- Something that is neither of the two programs connects to the open network port and sends anything.
- The computer that waits blocks incoming connections, and the person has no administrator rights.
- A write changes the communication settings of the device.
- The router is closed while a restore is running.
- A foreign converter answers from its own memory instead of asking the device, so that a value read back after a write is an old one.
- A foreign converter gives no sign when the device is silent, or passes an answer on after its request was given up.
- Another program uses the same foreign converter at the same time, and its answers arrive too.
- A foreign converter discards the unusual refusals of some devices, so that a refused request looks like a silent device.
- No device answers behind a foreign converter, so that its kind cannot be recognised, or the converter was set to the other kind since the last connection.

## Requirements *(mandatory)*

### Functional Requirements

**Connection in the main program**

- **FR-001**: The main program MUST offer the connection through a router for every description with a Modbus RTU interface, beside the direct
  one, without any change of the description. Files made before this feature MUST work with it too.
- **FR-002**: The user MUST be able to choose whether the main program calls a router or foreign converter, by its name or address and its network
  port, or waits for one on a network port. A default network port MUST be proposed in both programs, the same in both, and the usual port
  of Modbus TCP for a translating converter.
- **FR-003**: While waiting, the main program MUST show the addresses under which it can be reached. It MUST open a network port only by
  an explicit command of the user, and MUST close it when waiting is stopped, when a router or converter is connected, and at the end of the connection dialog.
  While a search or "connect again" that the user started needs another call, the port MAY be opened again under the same conditions: the addresses are shown,
  and the user can stop it. A foreign converter whose kind is still being found out MUST then call from the same address; others are refused.
- **FR-004**: Through a router the user MUST be able to use everything that a direct connection offers: search over all or one of its
  lines, speeds, frames and addresses, reading, comparing, loading, changing, restoring and the record of frames.
- **FR-005**: The main program MUST choose speed and frame of the line, as with its own port, so that the search and devices with any
  settings work. The router MUST NOT need to know anything about the device.
- **FR-006**: Everywhere the program names the connected device, in particular before every write, it MUST name the router and its line as well as
  the address of the device.
- **FR-007**: A version loaded through a router or converter MUST keep how it was connected, including the kind (FR-021), so that this connection can be proposed again. The
  program MUST also remember the last router and the chosen direction in its settings. Older files MUST stay readable.
- **FR-008**: Failures MUST be told apart: router not reachable, wrong key, in use, of a version that does not fit, network
  connection lost, serial port of the router not usable, and device not answering.

**Passing on**

- **FR-009**: The router MUST pass on the requests of the main program and the answers of the device unchanged, and MUST keep the pauses that
  Modbus RTU requires on the line, whatever the delay of the network is.
- **FR-010**: The router MUST NOT send anything to the line on its own, and MUST NOT repeat a request.
- **FR-011**: One request MUST lead to at most one transmission on the line. If the network connection breaks before the
  result of a write is known, the result MUST be reported as unknown, never as failed or successful, and the write MUST
  NOT be sent again without a new confirmation.
- **FR-012**: A request that has not begun on the line when the network connection ends or when the main program gives it up MUST NOT be sent
  any more. An answer MUST only be taken for its own request, however late it arrives.
- **FR-013**: The time for the network MUST NOT count as time in which the device has to answer: a slow network MUST NOT make a device
  look silent, and a lost network connection MUST NOT be reported as a silent device. If the router itself does not tell the result of a request in time, this is a lost connection.
- **FR-014**: A lost network connection MUST be noticed by both sides, also when no request is running. The main program then behaves as
  after a lost direct connection, and "connect again" uses the same router and direction. The router MUST release the line and be ready for a new
  connection; if it is the calling side, it MUST call again by itself until it is stopped.
- **FR-015**: A router MUST serve one main program at a time. Another one MUST be refused with the reason, and MUST NOT disturb the present one.
- **FR-016**: The router MUST offer only the serial ports that the person at the router has chosen. It MUST open a port only while a main program uses it.

**Protection**

- **FR-017**: Whoever reaches the network port can change the parameters of the equipment. The connection between the two programs MUST therefore be protected:
  both programs MUST have the same key, each MUST prove to the other that it has it, and everything exchanged afterwards MUST be encrypted and protected
  against changes and repetition. An unprotected connection between the two programs MUST NOT be possible in any way, neither by a setting nor
  as a way out after a failure. Only known, proven methods MUST be used, no own ones.
- **FR-017a**: The router MUST propose a random key that can be read out by phone, and MUST refuse keys that are too short to be safe. The key itself MUST NOT be sent over the network
  or appear in an archive, a record, a message or a report. The router MAY keep it in its settings; the main program MUST keep it only if the user
  chooses so. On the command line it MUST be possible to give the key without making it visible in the list of running programs.
- **FR-017b**: Before the key is proved, the router MUST tell nothing but that it is a router and which version of the exchange it speaks. Guessing keys MUST be slowed
  down.
- **FR-018**: Whatever arrives at the open network port of the router, or at that of the main program while it waits for a router, and does not come from the other program of a suitable version and with the right
  key MUST be refused, MUST NOT cause anything on the line, and MUST NOT end the waiting or the program.
- **FR-019**: Both programs MUST make network connections only to the address that the user gave, and MUST NOT look for others or pass on
  anything else than this exchange.

**Kinds of routers**

- **FR-020**: The exchange between the main program and the router MUST be an extension of Modbus TCP in the places that its specification leaves free for this. It MUST be
  documented completely, with a version number, so that another router, also a small device, can be made later.
- **FR-020a**: On connecting, in both directions, the main program MUST find out by itself whether the other side is a router of this project, and its version. This MUST NOT write
  anything to a device or change anything in it, even if a foreign converter passes the question on to the line as it is.
- **FR-020b**: Where possible the program MUST show which router or converter is connected: name and version for a router; for a foreign converter the manufacturer, model and version, or the greeting,
  if it tells them. This MUST be marked as told by the converter. If it tells nothing, it MUST be shown as an unknown converter with its address; the program MUST NOT guess.
- **FR-021**: If the other side is not a router, the main program MUST be able to use it as a foreign converter, translating or transparent (raw Modbus RTU), in both directions. It MUST recognise the kind by
  itself from the answers of the devices, only with requests that read. A kind that is known from the last connection MUST be tried first. As long as no device has answered, the
  kind MUST be shown as not known, and nothing MUST be written.
- **FR-021a**: Before the first use of a foreign converter the user MUST be told, and MUST agree, that the connection is neither protected nor encrypted. If a router or a key was
  expected, the program MUST NOT go on with a foreign converter without a separate warning. While the program waits and a key was entered, only a router
  with this key is accepted: anything else that calls MUST be refused without a question, so that nobody can be led to agree to a stranger. To wait for a foreign converter
  the key is left empty.
- **FR-021b**: To a foreign converter, apart from the recognition (FR-020a), only the requests MUST be sent that a direct connection sends to the device. These functions MUST be shown as not available: the list of
  lines, the choice and search of speed and frame, and the exact cause of a missing answer. Reading, comparing, changing and restoring MUST be available with all their safety
  rules.
- **FR-021c**: Because a foreign converter may answer from its own memory, the user MUST be warned of this before the first write, with the advice to switch it off in the converter. The
  report of a write through a translating converter MUST say that the value read back was not certainly read from the device.
- **FR-021d**: Before a write that changes the communication settings of a device behind a foreign converter, the user MUST be told that the converter must then be changed by hand and
  that the device is not reachable until then.
- **FR-021e**: Greetings and signs of life that a foreign converter sends on its own MUST NOT be taken for answers. An answer that arrives late or belongs to another program MUST NOT be taken for the answer to
  a later request, also where the converter does not mark answers. A write whose answer is missing or unclear MUST be reported as unknown.
- **FR-021f**: Foreign converters MUST be used as they are set; the program MUST NOT change their settings. Where a setting has to be changed, the program
  MUST refer the user to the converter's own tools.

**The router program**

- **FR-022**: The router MUST be a separate program in a single file that runs without installation and administrator rights on the same versions of Windows as the
  main program. Its settings MUST stay in a file beside it; failing to write them MUST NOT be fatal.
- **FR-023**: Its window MUST let the person choose the serial ports to offer, the direction, the address, the network port and the key, and start and stop the router. It MUST show the
  addresses of the computer, the state of the network connection and of the line, the connected main program, and the number of requests, answers and
  missing answers.
- **FR-024**: Started with arguments, the same file MUST work without a window. Everything that can be set in the window MUST have an argument; help and a list of the
  serial ports MUST be available. Changes of the state MUST be written as text, and the exit code MUST tell success, wrong arguments and
  failure apart.
- **FR-025**: The router MUST NOT show or save the content of requests and answers, because it cannot know which of them are secret. The record
  of frames stays in the main program, which hides secret values.
- **FR-026**: Stopping the router MUST let the present request finish, release all ports, and tell the main program, so that its report is correct. In the
  window a question MUST be asked first if a main program is connected.
- **FR-027**: The router MUST have all texts in the six languages of the main program, chosen in the same way. Messages of the command line follow the same
  rule; names of arguments and exit codes do not depend on the language.

**Verification**

- **FR-028**: Both directions MUST be testable without hardware, with a simulated device on the line, simulated foreign converters of both kinds with the properties named
  in the edge cases, and a network that delays, splits and breaks the
  exchange at any point.
- **FR-029**: Both programs MUST be usable together on one computer, so that the whole way can be tried at once with one serial adapter.

### Key Entities

- **Router**: name, address, version, and the lines that it offers.
- **Line**: a serial port of the router with the identity of its adapter, and the speed and frame in use.
- **Router connection**: direction (the main program calls or waits), address, network port, kind (router, translating or transparent converter), router and line; it is part of the connection saved with a version. The key is never part of it.
- **Key**: the common secret of a main program and a router.
- **Foreign converter**: address, network port, the recognised kind, and what it tells about itself; everything else is unknown to the program.
- **Settings of the router**: name, offered serial ports, direction, address, network port, key, language.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A backup of the same device through a router has 100% of the values and reasons of a backup through a direct connection, in both directions.
- **SC-002**: In a local network, loading all parameters (about 350) through a router takes at most 25% longer than directly.
- **SC-003**: With a network delay of 300 ms in each direction, all functions work without a wrong "device does not answer".
- **SC-004**: In tests that break the network connection at every point of a restore, no write reaches the device twice, none reaches it after the
  report, and the report agrees with the registers of the device in 100% of the cases.
- **SC-005**: A person who has not seen the router before gets a connection within 3 minutes after copying the file, with the address or network port told by
  phone.
- **SC-006**: A lost network connection is reported on both sides within 10 seconds.
- **SC-007**: In tests with foreign, damaged and random data at the open network port, nothing is sent to the line, and a suitable program can still connect
  afterwards.
- **SC-008**: After either program is ended, all its serial and network ports can be used by others within 2 seconds.
- **SC-009**: In 100% of the connections in the tests the router is recognised as such and a foreign converter is not, within 3 seconds and without asking the user. The kind of a foreign
  converter is recognised without asking in 100% of the tests in which a device answers.
- **SC-010**: Through simulated foreign converters of both kinds and in both directions, a backup has 100% of the values of a direct one, and no
  late, foreign or remembered answer leads to a write being reported as confirmed by the device.
- **SC-011**: A recording of the network traffic between the two programs contains neither the key nor any value or register address in readable form.

## Assumptions

- "Repeater" and "router" in the description mean the same: the program beside the device. It is called router here, because "relay" already means a
  kind of device in this project.
- The main program and the router can reach each other in at least one direction, for example in a local network, by a VPN, or by a port that the administrator of
  the network has opened. A server between two computers that cannot reach each other is out of scope.
- The user enters addresses; looking for routers in the network is out of scope.
- The router runs only while a person or a script has started it. It is not installed as a Windows service.
- Waiting for a connection may need the consent of the Windows firewall, for which administrator rights can be necessary. The other direction is the way out,
  and both programs say so.
- Only Modbus RTU is passed on. Devices with Modbus TCP of their own are a separate feature; they may work as a translating converter, but this is not promised.
- Other programs cannot use the router: they have no key and would go round the safety rules of the main program.
- Changing the line settings of foreign converters over the network, their virtual serial ports, and connections without a lasting link (UDP) are out of scope. A converter that is present as
  a virtual serial port of Windows works as a direct connection already.
- The main program is the only user of a foreign converter while it works with it, as on a serial line.
- The rule that the program is the only master on the line applies to the line of the router too.
- The second program and the connection to a router chosen by the user are allowed by the constitution since version 1.1.0. Each of the two programs stays a single file.
- The check with a real converter, a real network and Windows 7 is made by hand with the user before a release.
