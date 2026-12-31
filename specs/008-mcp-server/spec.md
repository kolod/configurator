# Feature Specification: MCP Server in the Main Program

**Feature Branch**: `008-mcp-server`

**Created**: 2026-12-31

**Status**: Draft

**Input**: User description (translated from Ukrainian): "MCP server in the main program. The user can configure access to the functions: search for available
interfaces, getting data from YAML files, search for devices, reading parameters, writing parameters (asking for the version of the application is always
available). The user can configure the kind of connection: direct, the agent connects to the program itself, or through the bridge. The user enters the parameters
of the chosen kind of connection. The program can generate a key for the client at the user's request. Keys and secret values are not given to the agent. The program makes
a backup before it changes a device or a file. The program writes a log for later analysis: commands of the agent, permitted or refused, answer."

An *agent* is a program with a language model that uses the tools of another program by MCP (Model Context Protocol). The *MCP server* is the part of the main program
that offers these tools. The *bridge* is the program of [feature 007](../007-mcp-bridge/spec.md), which runs at the agent and is called by the MCP server.
*Access* means that an agent can reach the MCP server at all; a *function* is one of the six groups of tools that the user permits one by one. A *proposal* is a list of
changes, in a device or in the open file, that an agent wants and a person has to decide. The *person* is whoever sits at the window of the main program.

```text
 direct:              agent ──► [ main program ] ── device
 through the bridge:  agent ──► bridge ◄── [ main program ] ── device
```

Decisions of the user (2026-12-31): in the parameter file that is open in the window an agent can propose changes of the description (YAML) and of the values (JSON); the folder
`devices` cannot be changed by it; new parameter files (`.dpar`) it can create in a folder named in the settings of the MCP server. It can read and compare the saved versions of the open file.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Let an agent read a device (Priority: P1)

A technician has a device with a fault and an agent on the same computer. The technician permits searching and reading, switches the access on and gives the shown
settings to the agent. The agent finds the interface and the device, reads its parameters together with their meaning, and helps to find the cause. The technician sees all the
time what the agent does and can end it.

**Why this priority**: diagnosis by reading is the main use, changes nothing in the equipment, and everything else builds on it.

**Independent Test**: connect an agent directly to the program with a simulated device, let it find and read the device, and compare the values with those in the window; the
simulated device must have received no write request.

**Acceptance Scenarios**:

1. **Given** the program started for the first time, **When** the technician looks at the access of agents, **Then** it is off, no function is permitted, and no port is open.
2. **Given** access is on without any function, **When** the agent asks for the version of the program, **Then** it gets it, and every other tool is refused with the name of the function that is missing.
3. **Given** searching and reading are permitted, **When** the agent looks for interfaces and devices and reads parameters, **Then** it gets names, values, units and
   limits as the window shows them, and for each value that could not be read the cause.
4. **Given** a parameter that the description marks as secret, **When** the agent reads it, **Then** it learns that the value is hidden, but not the value.
5. **Given** an agent at work, **When** the technician presses "Stop access", **Then** the agent is disconnected and nothing more is sent to the device for it.
6. **Given** a program without the key, **When** it connects, **Then** it is refused and learns nothing about devices or files.

---

### User Story 2 - Change parameters proposed by an agent (Priority: P2)

The agent has found a wrong setting and proposes a change with its reason. The technician sees the device, every change with its present and new value and the reason of the agent, and
confirms or refuses. Before writing, the program saves the present values.

**Why this priority**: it completes the diagnosis, but is of use only after the first story and carries the greatest risk.

**Independent Test**: let an agent propose changes to a simulated device; confirm, refuse, ignore and withdraw them; compare the registers of the device, the backup and what the agent was told.

**Acceptance Scenarios**:

1. **Given** writing is permitted, **When** the agent proposes changes, **Then** nothing is written, and the window shows the device, the list of changes and that an agent proposed them.
2. **Given** a shown proposal, **When** the technician confirms it, **Then** a backup is saved first, then exactly the confirmed changes are written and read back, and the agent gets the result of each.
3. **Given** a shown proposal, **When** the technician refuses it or does not decide in time, **Then** nothing is written, and the agent learns which of the two happened.
4. **Given** a confirmed proposal, **When** the backup cannot be saved, **Then** nothing is written, and technician and agent are told the cause.
5. **Given** a proposal with a value outside its limits, a read-only or a secret parameter, **When** it arrives, **Then** it is refused as a whole with the reason for each such change, and the technician is not asked.
6. **Given** writing is not permitted, **When** the agent proposes a change, **Then** it is refused at once, and no question appears.

---

### User Story 3 - Work through the bridge (Priority: P2)

The agent runs at another place. The technician at the device chooses "Through the bridge", enters the address and the key that the bridge shows, and switches the access on.

**Why this priority**: it makes remote help possible, for which the bridge was made; a direct connection is enough for the other stories.

**Independent Test**: do the same work once directly and once through the bridge on one computer, and compare answers, requests to the device and log.

**Acceptance Scenarios**:

1. **Given** a waiting bridge, **When** the technician switches the access on with its address and key, **Then** both programs show the connection, and the agent uses the same tools as directly.
2. **Given** a wrong key, an unreachable address or a bridge of a version that does not fit, **When** the access is switched on, **Then** the technician is told which of these it is.
3. **Given** a connection through the bridge, **When** it is lost, **Then** the program shows it and calls again until it succeeds or the access is switched off; an open proposal is withdrawn.

---

### User Story 4 - Check afterwards what the agent did (Priority: P2)

After the work somebody wants to know what the agent asked for, what was permitted, and what it was told.

**Why this priority**: work done by an agent has to be traceable, above all after a fault.

**Independent Test**: carry out a known series of permitted, refused and failed requests and compare it with the log.

**Acceptance Scenarios**:

1. **Given** the agent has worked, **When** the technician opens the log, **Then** every request is there with its time, tool, arguments, decision with its reason, and answer.
2. **Given** a confirmed proposal, **When** the log is read, **Then** it shows the changes, the decision of the person, the backup made and the result of each write.
3. **Given** requests that concern secret values, **When** the log is searched, **Then** neither these values nor any key is in it.

---

### User Story 5 - Get help with files (Priority: P3)

An engineer adds a new kind of device. The agent reads the existing descriptions, creates a new parameter file with a draft of the description from the manual that the engineer gave it, and later proposes corrections
in the open file. A technician lets the agent compare the saved versions of a device to find what was changed since it last worked.

**Why this priority**: it speeds up adding new devices, but can also be done with the files alone.

**Independent Test**: without any device, let the agent read descriptions and versions, create a file and propose changes of the open one; compare the files, the backups and the folder `devices` with what was confirmed.

**Acceptance Scenarios**:

1. **Given** the data of files are permitted, **When** the agent asks for the known descriptions, **Then** it gets those that the program itself offers, and the content of the one it chooses.
2. **Given** a description with mistakes, **When** the agent asks for it, **Then** it gets the problems with their line and column, as the window shows them.
3. **Given** the agent asks for any other file of the computer, **When** the request arrives, **Then** it is refused.
4. **Given** an open file with several versions, **When** the agent compares two of them, **Then** it gets the same differences as the window shows, without secret values.
5. **Given** changing files is permitted, **When** the agent proposes a change of the open file and the person confirms it, **Then** the former file is kept as a backup before the change is saved.
6. **Given** changing files is permitted, **When** the agent creates a parameter file, **Then** it appears in the folder of the settings, no existing file is overwritten, and the window tells its name.
7. **Given** a new or changed description with mistakes, **When** the agent hands it over, **Then** nothing is saved, and the agent gets every problem with its line and column.
8. **Given** a proposed description that takes a protection away, for example the mark "secret", **When** it is shown, **Then** this change stands out and needs a choice of its own.

### Edge Cases

- The person is connected to a device, or reads, writes or compares, when the agent wants to use the same or another device.
- The person disconnects, opens another file or closes the program while the agent reads or a proposal is open.
- The agent proposes again and again, or sends many requests at once.
- The present value of the device changes between the proposal and the confirmation.
- The agent gives up or is disconnected while its proposal is shown, or while confirmed changes are being written.
- The person takes away a function or replaces the key while a request of this function is running.
- The person is not at the computer when a proposal arrives.
- The description needs a write in order to read, or a password of the device.
- The reason given by the agent, or a text read from a device or file, contains instructions, very long text or control characters that try to mislead the person or the agent.
- A proposal contains dangerous parameters or communication settings, after which the device answers no more.
- The device could be read only in part, so that the backup would be incomplete.
- The open file has changes that are not saved, or another program changes it, when the agent proposes a change of it.
- A new description does not fit the versions that are already in the file.
- The agent creates file after file, or names one so that it would lie in another folder.
- The log or the backup cannot be written: full disk, write-protected USB stick, no rights.
- The chosen port is in use, or the firewall blocks it.
- Two programs with access by agents run on one computer.
- A web page opened on the same computer tries to reach the port of the program.
- An older agent or bridge uses another version of the protocol.

## Requirements *(mandatory)*

### Functional Requirements

**Access and functions**

- **FR-001**: Access by agents MUST be off by default and after every start of the program. It MUST be switched on only by an explicit action of the person in the window; the settings MAY be kept.
- **FR-002**: The person MUST be able to permit each of these functions by itself; none is permitted by default: (a) list the interfaces of the computer, (b) get data from files, (c) search for devices, (d) read parameters, (e) write
  parameters, (f) change files.
- **FR-003**: An agent with the right key MUST always be able to ask for the version of the program and which functions are permitted.
- **FR-004**: A request for a function that is not permitted MUST be refused with the name of the function, before anything is read, sent or shown. An agent MUST NOT be able to change permissions, the kind of
  connection or keys.
- **FR-005**: A change of the permissions MUST take effect for the next request without a new connection. Taking away a function MUST also end its running requests and open proposals.
- **FR-006**: While access is on, the main window MUST always show this, and whether an agent is connected, how, and what it is doing. Ending the access MUST be possible at any time with one action and without a question.
- **FR-007**: After the end of the access no further request of the agent MUST reach a device or file. A write that has begun MUST end as after a cancellation by the person (feature 002, FR-023).

**Connection**

- **FR-008**: The person MUST be able to choose between a direct connection and one through the bridge; one kind is active at a time. The settings of both MUST be kept when the choice changes.
- **FR-009**: For the direct connection the person MUST be able to set the network port and the local address; a port MUST be proposed that differs from those of the router and the bridge. By default the port MUST be reachable only from
  the same computer; another local address MUST need a warning, and a public one MUST be refused.
- **FR-010**: For the connection through the bridge the person MUST be able to enter the address, the port and the key that the bridge shows. The program MUST follow the documented
  [exchange with the bridge](../007-mcp-bridge/contracts/bridge-exchange.md) and MUST open no port for it.
- **FR-011**: The network port MUST be open only while access is on with the direct connection. The program MUST NOT ask an internet router for port forwarding.
- **FR-012**: Both kinds of connection MUST be encrypted and authenticated on both sides, with proven methods only, and without a way to switch this off. Requests that a web page sends through a browser MUST be refused.
- **FR-013**: The program MUST generate a random key for the client of the direct connection: the first one when it is needed, a new one at the request of the person. A new key MUST make the old one invalid at once and end its connections. The key for the bridge is made by the bridge.
- **FR-014**: For the direct connection the program MUST offer complete settings for the agent, to copy or to save, for Claude Code and in a general form. The key in them MUST be hidden until the person asks for it.
- **FR-015**: Callers without the right key MUST learn nothing but the refusal, MUST NOT end the access, and MUST NOT be able to keep the right agent out for long.
- **FR-016**: Failures of the connection MUST be told apart: port in use, bridge not reachable, wrong key, bridge busy, version that does not fit, connection lost. A lost connection to the bridge MUST be made again by itself
  while access is on.
- **FR-017**: The same request MUST have the same effect, answer and log entry with both kinds of connection.

**Interfaces, devices and reading**

- **FR-018**: The agent MUST be able to use the interfaces of this computer and, if a connection through a router is open in the window, this connection. It MUST NOT be able to enter addresses of routers, converters or other computers itself.
- **FR-019**: Search, connection and reading for an agent MUST follow the rules of the features before (002, 003, 005) and MUST NOT write. If a description declares that reading needs a write or a password, the person MUST confirm or enter it in the window;
  the agent MUST NOT get or supply the password.
- **FR-020**: There MUST be one connection to a device at a time, shared by person and agent. If the person is connected, the agent uses this device and MUST NOT disconnect it or change to another. If the agent has connected, the window MUST show the device as if the
  person had done so.
- **FR-021**: The actions of the person MUST have priority. If the person wants to use the device while a request of the agent searches or reads, that request MUST end after the present exchange with the device; a confirmed write MUST NOT be interrupted by this. A request of the agent that cannot be carried out because of them MUST wait for a short, limited time or be refused with this cause.
- **FR-022**: Read values MUST be given with number, name, value, unit, options or limits, and access, and with the exact cause where a value could not be read. The agent MUST learn which device they come from and whether its description is verified.
- **FR-023**: Long operations MUST show their progress in the window, and both the agent and the person MUST be able to cancel them.

**Changes**

- **FR-024**: The function "write parameters" MUST permit only proposals. Every proposal MUST be confirmed by a person in the window of the main program, each by itself; no setting, earlier confirmation or confirmation in the agent MUST replace this.
- **FR-025**: The window MUST show for a proposal everything that is required before any write (device, interface, address, router; parameter, present and new value; warnings), that it comes from an agent, and the reason given by the agent, marked as its
  words. The confirmation MUST NOT be the preselected answer, and MUST NOT be given by a key that the person was just typing.
- **FR-026**: All rules for writing of feature 002 (FR-016 to FR-034) MUST hold. A proposal that breaks one MUST be refused as a whole with every reason and without asking the person. Dangerous parameters and communication settings MUST need an explicit choice of
  the person for each. A secret parameter MUST NOT be part of a proposal.
- **FR-027**: One proposal MUST be open at a time; another one MUST be refused until it is decided. It MUST end without a write if it is refused, withdrawn, not confirmed within 10 minutes, if the device or connection changes, or if the agent is disconnected.
- **FR-028**: If a present value differs at the confirmation from the one shown, nothing MUST be written, and the list MUST be shown again with the new values.
- **FR-029**: The agent MUST be able to learn the state and the final result of its proposal, also if the decision takes longer than the agent waits for one answer. The result MUST tell written, not written and unknown apart for each change.
- **FR-030**: A request MUST lead to at most one proposal and one write, also if the connection breaks or the agent repeats it. A request that arrives with an unknown session MUST NOT be carried out.
- **FR-031**: An agent MUST NOT be able to start, stop or control outputs of the equipment or reset it to factory settings.

**Backup**

- **FR-032**: Before the first write of a confirmed proposal, all present values of the device MUST be read and saved as a new version, marked as made before a change by an agent. This MUST NOT be possible to decline. If it fails, nothing MUST be written.
- **FR-033**: The version MUST go into the open file if that belongs to this device, otherwise, or if the open file has changes that are not saved, into a new file in the folder of FR-036b. The window and the agent MUST be told where it is. Secret values
  are left out of it unless the person agrees (feature 003, FR-025); a proposal cannot change them.
- **FR-034**: If the backup is incomplete, the person MUST be told what is missing before anything is written and MUST decide again. A parameter whose present value is not in the backup MUST NOT be written.
- **FR-035**: Before a file is changed because of an agent, its former state MUST be kept in full, and the change MUST need a confirmation of the person that shows the file and what changes. A failed backup MUST prevent the change.
- **FR-036**: In files an agent MUST be able to do only two things, both only with the function "change files": propose changes of the parameter file that is open in the window, and create new parameter files. The folder of descriptions and every other
  file MUST NOT be changed by it.
- **FR-036a**: In the open file the agent MUST be able to propose a changed description and changed values. Changed values MUST be added as a new version, marked as made by an agent; an existing version MUST NOT be changed or deleted. A description
  MUST be refused if it has problems or if a version in the file could no longer be read with it. While the file has changes that are not saved, a proposal for it MUST be refused with this cause.
- **FR-036b**: The person MUST be able to choose the folder for new files in the settings of the MCP server; by default it is a folder of its own beside the program. It MUST NOT be the folder of descriptions. The agent MUST give only a name, never a path. An existing file
  MUST NOT be overwritten. Because nothing existing is changed, creating needs no confirmation, but the window MUST show it, and number and size of the files created during one access MUST be limited.
- **FR-036c**: A new file MUST be complete and valid as feature 001 demands, or MUST NOT be created. The agent MUST get all problems with their positions.
- **FR-036d**: A description that an agent has made or changed MUST be marked as not verified and as coming from an agent, and the person MUST see this before writing to a device with it. If a proposed description takes away or weakens a protection (secret,
  dangerous, communication setting, device-specific, read only, write condition, limits, identification), each such change MUST be shown apart and MUST need an explicit choice. If "secret" is taken away, the person
  MUST be told that the values then reach the agent. The same MUST be done when a file created by an agent is opened and the program knows another description of the same kind of device.
- **FR-037**: The program MUST NOT delete backups by itself.

**Data of files and secrets**

- **FR-038**: The agent MUST be able to list and read the device descriptions that the program itself offers: the built-in ones, those in the folder of descriptions and the one of the open file, with the problems found in them. Any other file MUST be out of reach, whatever
  path is given. Default values of secret parameters MUST be left out, also in the text of a description.
- **FR-039**: With the function "get data from files" the agent MUST be able to list and read the versions of the parameter file that is open in the window, and to compare two of them; with "read parameters" also a version with the connected device. Values of
  other files MUST be out of reach, also of those that it has created, until the person opens them.
- **FR-040**: Keys, device passwords and values that the description marks as secret MUST NOT reach an agent in any way: not in answers, messages of failures, proposals, frames or problems of files. The agent MUST be told that something was held back.

**Log**

- **FR-041**: While access is on, the program MUST log every use of a tool by an agent with: time, connection and name of the agent, tool, arguments, permitted or refused with the reason, answer or failure, and duration. Connections, refused callers, changes of permissions,
  decisions of the person, backups and the result of every write MUST be logged too.
- **FR-042**: Keys, passwords and secret values MUST NOT be in the log; it MUST show that something was left out.
- **FR-043**: An entry MUST be written before the action that it permits begins, and completed afterwards, so that also an interrupted action can be recognised. If the log cannot be written, the person MUST be told, and no proposal MUST be accepted or written and no file created.
- **FR-044**: The log MUST be a text file that both people and programs can read, with a documented form, beside the program or in a chosen folder. It MUST be possible to open it from the window. Its size MUST be limited (by default to 100 MB in all, the oldest
  entries go first), and an answer that is shortened MUST be marked as such.
- **FR-045**: The log MUST NOT be offered to agents.

**Program and verification**

- **FR-046**: All other functions of the program MUST work without an agent as before, and the window MUST stay usable while an agent works.
- **FR-047**: Texts that come from an agent MUST be shown as plain text, limited in length and without control characters.
- **FR-048**: Before access is switched on for the first time, the person MUST be told that an agent passes what it reads on to the provider of its language model.
- **FR-049**: All texts of the window MUST exist in the six languages. Names of tools and fields and the form of the log MUST NOT depend on the language.
- **FR-050**: The tools, their arguments, answers and failures MUST be documented with a version. Everything MUST be testable on one computer without hardware, with a simulated device, agent and bridge.

### Key Entities

- **Access settings**: permitted functions, kind of connection, settings of both kinds, folder for new files and backups, folder for the log.
- **Client key**: what an agent proves its right with at the direct connection; can be replaced.
- **Bridge key**: the common secret with a bridge; entered by the person.
- **Request**: one use of a tool by an agent: tool, arguments, decision, answer.
- **Proposal**: device or file, list of changes with present and new state, reason of the agent, state (open, confirmed, refused, withdrawn, expired), result of each change, backup.
- **Backup**: the state before a change; for a device a version of its values, for a file its former content.
- **Log entry**: what happened, when, by whom, with which decision and result.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A person who knows the program connects an agent on the same computer and gets a first value from a device within 5 minutes.
- **SC-002**: In tests no path leads from an agent to a write without a confirmation in the window for exactly the list written; each of the rules FR-024 to FR-036d has a test that fails if the rule is broken.
- **SC-003**: For every combination of the six permissions, 100% of the requests for functions not permitted are refused and send nothing to a device.
- **SC-004**: In tests with marked secret values and keys, none of them is found in any answer, in the log or in the recorded network traffic.
- **SC-005**: Before 100% of the writes and changes of files in the tests there is a backup from which the former state can be restored completely, as far as the device could be read.
- **SC-005a**: In tests with wrong names, paths and repeated requests no file outside the folder for new files and the open file is created or changed, and no existing version is lost.
- **SC-006**: For a known series of requests the log has exactly one line `request` with the right decision for each, also if the program is ended by force in between.
- **SC-007**: After "Stop access" nothing more is sent for the agent within 2 seconds with default settings, and the network port is free.
- **SC-008**: The values that an agent gets agree in 100% with those in the window, directly and through the bridge.
- **SC-009**: The window reacts to the person within 0.2 seconds while an agent reads or searches.
- **SC-010**: In tests that break the connection at every point of a confirmed change, no change is written twice, and no report contradicts the device.

## Assumptions

- The constitution (1.3.0) permits the access of agents, directly and through the bridge, and names what an agent may do with files; "writing parameters" in the request is therefore understood as proposing, with a confirmation in the window. The same was
  agreed with the user before feature 007.
- An agent counts as disconnected when its session ends: it says so, the access ends, the key is replaced, or the connection to the bridge is lost. Between two requests an agent is silent, also for minutes; that is no end.
- "Interfaces" are the serial ports of the computer. Connections over the network are made by the person.
- "Key for the client" means the direct connection. For the bridge the key comes from the bridge, as its contract demands.
- The user named five functions. Changing files is a sixth one, because permitting to read files must not permit to change them.
- "Changing JSON" means a new version with the changed values: the constitution forbids changing an existing version. A mistake of the agent can so be undone by choosing the version before.
- An agent cannot open a file in the window; the person opens a created file.
- The answer to a request for the version still needs the right key; without it nothing is told.
- Access is switched on again by hand after every start of the program, because starting a program must not open a way to the equipment by itself.
- All agents that have the key have the same rights; separate rights for several agents are out of scope.
- The record of exchanged frames is not offered to agents, because it was not asked for. For the analysis of faults they get the cause of every failed reading. The record can follow later.
- A command-line mode of the main program is out of scope: a confirmation needs the window.
- The log records the work of agents only. It is not a record of process values, which the constitution excludes.
- A secret value that an agent has from somewhere else and writes into a free text, such as its reason, cannot be recognised by the program, because it never reads such values. Keys and tokens are recognised everywhere.
- The log contains names and values of parameters in readable form; whoever gets the file can read them. The documentation says so.
- The program contains no language model and does not connect to one.
- The checks with a real agent, a real device, two computers and Windows 7 are made by hand with the user before a release.
