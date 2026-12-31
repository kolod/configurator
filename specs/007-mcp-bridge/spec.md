# Feature Specification: MCP Bridge

**Feature Branch**: `007-mcp-bridge`

**Created**: 2026-12-31

**Status**: Draft

**Input**: User description (translated from Ukrainian): "An intermediate server for MCP connections. The server opens a port for the reverse
connection of the MCP server (including a UPnP request for NAT), provides end-to-end encryption of the data stream to the MCP server, generates the
needed keys, opens a port for the agent on a local IP, provides end-to-end encryption of the data stream to the agent, and generates the settings
for the agent. The implementation is similar to the other applications of the project."

Decisions of the user (2026-12-31): the MCP server will be part of the main program and is a separate feature; this one makes the bridge and the documented way of
calling it. The connections to the MCP server and to the agent are two protected sections, between which the bridge has the messages in readable form in its memory only.

MCP (Model Context Protocol) is the published protocol by which an *agent*, a program with a language model, uses the tools of another program.
The *MCP server* is the program that offers these tools, here for work with a device; it runs at the place of the device. The *bridge* is the new
program of this feature. It runs at the place of the agent, waits for the call of the MCP server, and passes the exchange between the two on.
It is not called "relay", because this word already means a kind of device in this project.

The *outer port* is the network port of the bridge that the MCP server calls. The *agent port* is the one that the agent connects to. The
*internet router* is the device that joins the local network to the internet; it is not the router program of
[feature 004](../004-modbus-router/spec.md). *Port forwarding* is its rule that passes a port of the public address on to the bridge.

```text
 at the agent                                             at the device
 agent ──► agent port [ bridge ] outer port ◄── internet router ◄── MCP server ── device
```

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Use a distant MCP server from an agent (Priority: P1)

A technician works with an agent at a desk. The device and the MCP server are at another place whose network cannot be reached from outside. The
technician starts the bridge, tells the person at the device the address and the key, and the MCP server calls. The technician gives the settings that the
bridge shows to the agent, and the agent uses the tools as if the MCP server ran on the same computer.

**Why this priority**: it is the purpose of the feature. In a local network, by a VPN, or with a port opened by hand it is useful without the other stories.

**Independent Test**: on one computer, connect a simulated MCP server and a simulated agent to the bridge, and compare every message with that of a direct
connection of the two.

**Acceptance Scenarios**:

1. **Given** the bridge started for the first time, **When** the technician looks at it, **Then** no port is open, and a new key and new access data for the agent are ready.
2. **Given** a waiting bridge, **When** an MCP server with the right key calls, **Then** its name and address are shown, and the agent can list and use its tools.
3. **Given** both sides are connected, **When** the agent uses a tool, **Then** the MCP server receives the request once and unchanged, and the agent its answer unchanged.
4. **Given** a waiting bridge, **When** something with a wrong key or none calls the outer port, **Then** it is refused, learns nothing about the agent, and the
   waiting goes on.
5. **Given** no MCP server is connected, **When** the agent connects, **Then** it is told this cause and does not wait without end.
6. **Given** a program on the same computer or network without the access data, **When** it connects to the agent port, **Then** it is refused, and nothing reaches
   the MCP server.

---

### User Story 2 - Take over the settings for the agent (Priority: P1)

The technician does not know how an agent is set up. The bridge writes the finished settings, which only have to be copied or saved.

**Why this priority**: address, access data and trust in the encryption have to agree exactly; written by hand they are the most probable cause of failure.

**Independent Test**: take the generated settings over into a supported agent without changing anything, and use a tool.

**Acceptance Scenarios**:

1. **Given** the agent port is chosen, **When** the technician copies the settings, **Then** a supported agent connects with them without further changes.
2. **Given** the settings are shown, **When** the technician looks at them, **Then** the access data are hidden until they are asked for, and a note says that the settings are secret.
3. **Given** the technician makes new access data, **When** an agent uses the old settings, **Then** it is refused.
4. **Given** the bridge is started again without changes, **When** the agent connects, **Then** the settings taken over before are still valid.

---

### User Story 3 - Be reached from the internet (Priority: P2)

The technician sits behind the internet router of a home or small office. On request the bridge asks it for port forwarding, and shows the public address to
pass on.

**Why this priority**: without it the technician has to set up the internet router by hand, but the first two stories work without it.

**Independent Test**: use a simulated internet router that agrees, refuses, does not answer, or forwards another port, and compare what the bridge shows; then once
with a real one and a call over the internet.

**Acceptance Scenarios**:

1. **Given** port forwarding is chosen and the internet router allows it, **When** the bridge starts to wait, **Then** the public address and port are shown, ready to be copied.
2. **Given** this forwarding, **When** the bridge is stopped or closed, **Then** the forwarding is removed.
3. **Given** an internet router that does not support or refuses the request, **When** the bridge starts to wait, **Then** the cause is told, the bridge waits all the same, and it
   shows the port that has to be forwarded by hand.
4. **Given** the internet router itself has no public address, **When** the forwarding is set up, **Then** the technician is warned that a call from the internet will not arrive.
5. **Given** port forwarding is not chosen, **When** the bridge starts, **Then** nothing is sent to the internet router, except to remove an unlimited
   forwarding of its own that is left from before (FR-009), and this is told.

---

### User Story 4 - Watch and stop the connection (Priority: P2)

The technician sees at any time who is connected, and can end it at once.

**Why this priority**: an agent works through this connection by itself, so a person must be able to see and stop it.

**Independent Test**: connect and disconnect both sides, break the network, and compare the window with what happened.

**Acceptance Scenarios**:

1. **Given** a running bridge, **When** one of the sides connects or disconnects, **Then** the window shows the state, the address and the time.
2. **Given** a running bridge, **When** requests pass, **Then** their number, the number of answers and failures, and the time of the last one are shown, but not their content.
3. **Given** both sides are connected, **When** the technician presses "Stop", **Then** both connections and both ports are closed, and no further request is passed on.
4. **Given** the MCP server is lost while a request is running, **When** the bridge notices it, **Then** the agent gets a failure that says the result is unknown, and the request is not sent again.

---

### User Story 5 - Run the bridge from the command line (Priority: P3)

A technician starts the same file from a console or a script with all settings as arguments.

**Why this priority**: it does the same as the window for fewer people, but makes tests and automation simple.

**Independent Test**: start the bridge by a script, use a tool through it, end it, and check the messages and the exit code.

**Acceptance Scenarios**:

1. **Given** a console, **When** the bridge is started with its arguments, **Then** it works without a window and writes every change of its state as a line of text.
2. **Given** a wrong or missing argument, **When** it is started, **Then** it opens nothing, names the mistake, and ends with an exit code other than zero.
3. **Given** a console, **When** the settings for the agent are asked for, **Then** they are written in a form that can be saved as a file.
4. **Given** a running bridge, **When** it is interrupted from the keyboard, **Then** it closes both ports, removes the port forwarding and ends.

### Edge Cases

- The bridge is killed or the computer loses power, so that the port forwarding cannot be removed.
- The public address or the address of the computer changes while the bridge waits.
- There are several network adapters, a VPN, or more than one internet router.
- The internet router already forwards the wanted port to another computer, or gives another port than the wanted one.
- Something in the local network pretends to be the internet router and gives false answers.
- The outer port is open to the whole internet and is searched and attacked all the time.
- A second MCP server with the right key calls while one is connected, or the same one calls again because it noticed a broken connection earlier than the bridge.
- The agent gives up a request while the MCP server is still working on it.
- The connection to the MCP server breaks after a request to write into the device was passed on.
- The MCP server sends messages without being asked, or an answer in many parts over minutes.
- The computer goes to sleep while both sides are connected.
- Several sessions of an agent use the bridge at the same time.
- A web page opened on the computer of the agent tries to reach the agent port.
- The agent does not accept the encryption because it does not know the certificate of the bridge.
- The agent port or the outer port is in use, or the firewall blocks it and the person has no administrator rights.
- Bridge and MCP server have different versions.

## Requirements *(mandatory)*

### Functional Requirements

**Connection of the MCP server**

- **FR-001**: The bridge MUST wait for the call of an MCP server on an outer port that the user can choose; a default MUST be proposed that differs from that of the router
  program. The bridge MUST NOT call the MCP server.
- **FR-002**: The outer port MUST be opened only by an explicit command of the user, and closed when the bridge is stopped.
- **FR-003**: While waiting, the bridge MUST show the addresses under which it can be reached, local and, if known, public, in a form that can be copied and read out by phone.
- **FR-004**: One MCP server MUST be served at a time. Another one MUST be refused with the reason, unless the present connection is found to be lost.
- **FR-005**: The way in which an MCP server calls the bridge MUST be documented completely, with a version number, so that the calling side can be made independently of the bridge. A version that does
  not fit MUST be reported as such on both sides.
- **FR-006**: The calling side in the main program is not part of this feature. The bridge MUST be complete and testable with a simulated MCP server that follows the
  documentation of FR-005 only.

**Port forwarding**

- **FR-007**: If the user chooses it, the bridge MUST ask the internet router by UPnP to forward a port to the outer port. This MUST NOT be chosen by default, and the user MUST be told that the port can then be
  reached from the whole internet.
- **FR-008**: Only the outer port MUST ever be forwarded, never the agent port.
- **FR-009**: The forwarding MUST be limited in time and renewed while the bridge waits, so that it ends by itself if the bridge does not end properly. If the internet router allows only unlimited
  forwarding, the user MUST be told, and the bridge MUST remove what it left behind at its next start and tell the user so, also if forwarding is not chosen any more.
- **FR-010**: The bridge MUST remove its forwarding when it is stopped, and MUST NOT change or remove a forwarding that it did not make.
- **FR-011**: If the forwarding fails or cannot be of use (no support, refused, port taken, no public address), the bridge MUST tell the cause and what can be done, and MUST go on waiting.
- **FR-012**: Answers of the internet router MUST be treated as untrusted. They MUST NOT lead to connections outside the local network, and MUST NOT weaken the protection of the connection.

**Protection**

- **FR-013**: The connection between bridge and MCP server MUST be encrypted and protected against changes and repetition, and each side MUST prove to the other that it has the same key before anything else
  is told. The key MUST have the same form as that of the router program, and MUST NOT be sent over the network.
- **FR-014**: The connection between agent and bridge MUST be encrypted too, also within one computer. The agent MUST be able to check that it speaks with this bridge, and MUST prove
  its right by its access data.
- **FR-015**: The two connections MUST be two separately protected sections. Between them the messages MAY be readable only in the memory of the bridge and only as long as passing on needs it; they MUST NOT
  leave it in any other way (FR-030). The documentation MUST say that whoever controls the computer of the bridge can read them.
- **FR-016**: The bridge MUST generate all keys, certificates and access data itself, at random and long enough that they cannot be guessed. The key of the MCP server and the access data of the agent MUST be
  independent of each other, and the user MUST be able to replace each of them; connections with the old one MUST then be ended.
- **FR-017**: An unprotected connection MUST NOT be possible on either side, neither by a setting nor as a way out after a failure. Only known, proven methods MUST be used, no own ones.
- **FR-018**: Whatever arrives at one of the ports without the right key or access data MUST be refused, MUST NOT reach the other side, and MUST NOT end the waiting or the program. Guessing MUST be slowed down, and
  callers without a proof MUST NOT be able to keep the right one out for long.
- **FR-019**: Requests that a web page sends to the agent port through a browser MUST be refused.
- **FR-020**: Keys and access data MUST NOT appear in messages, in the display of states or in the list of running programs. The window MAY show the key in its own field and
  the access data after "Show", and the command line MAY write them out when they are asked for or new. They MAY be kept in the settings of the bridge.

**Connection of the agent**

- **FR-021**: The agent port MUST be reachable only from the same computer by default. The user MAY choose another local address of the computer after a warning; a public address MUST be refused.
- **FR-022**: Agents MUST be able to connect by the network transport that the published MCP specification defines, without an additional program.
- **FR-023**: The bridge MUST pass on requests, answers, unasked messages and partial answers unchanged and in their order, and MUST NOT add, repeat or answer requests to tools by itself. The answer to a
  request MUST reach only the session that made it.
- **FR-024**: If no MCP server is connected or the connection is lost, the agent MUST get a failure with the cause. If a request was already passed on, the failure MUST say that its result is unknown,
  also when a part of the answer has already arrived. A standing stream for unasked messages is not a request; it is only ended.
- **FR-025**: A lost connection to the MCP server MUST be noticed also when no request is running. The bridge MUST then wait again under the same conditions, and the agent MUST be able to go on after the
  MCP server has called again, without new settings.

**Settings for the agent**

- **FR-026**: The bridge MUST generate complete settings for the agent: address, access data, and what the agent needs to trust the encryption. The user MUST be able to copy them and to save them to a chosen file.
- **FR-027**: Settings MUST be offered for Claude Code, and in a general form with the single values for other agents. The bridge MUST NOT change files of an agent by itself.
- **FR-028**: The settings MUST stay valid after a restart of the bridge until the user changes the address or port or replaces the access data. If they
  lose their validity in another way, because the program was moved, belongs to another user of Windows, or the computer has another address, the bridge MUST say so.

**Safety of the equipment**

- **FR-029**: The bridge MUST NOT interpret, permit, change or store parameters or requests to tools. What an agent may do, and the confirmation of every write by a person, MUST be decided at the
  MCP server and MUST NOT rely on the bridge.
- **FR-030**: The bridge MUST NOT show or save the content of the messages, because it cannot know what in them is secret.

**The program**

- **FR-031**: The bridge MUST be a separate program in a single file that runs without installation and administrator rights on the same versions of Windows as the other two. Its settings MUST stay in a file beside
  it; failing to write them MUST NOT be fatal.
- **FR-032**: Its window MUST let the user choose both ports, the local address and port forwarding, see and replace the keys, take over the settings for the agent, and start and stop the bridge. It MUST show the state of both
  connections and of the forwarding, and the numbers of requests, answers and failures.
- **FR-033**: Started with arguments, the same file MUST work without a window. Everything that can be set in the window MUST have an argument. Changes of the state MUST be written as text, and the exit code MUST
  tell success, wrong arguments and failure apart.
- **FR-034**: If a side is connected, a question MUST be asked before the window is closed; the command "Stop" MUST act at once.
- **FR-035**: All texts MUST exist in the six languages of the other programs, chosen in the same way. Names of arguments, exit codes and generated settings do not depend on the language.

**Verification**

- **FR-036**: The whole way MUST be testable on one computer without a device and without the internet, with a simulated MCP server, agent and internet router, and a network that delays, splits and breaks the exchange at any point.

### Key Entities

- **Bridge**: name, version, outer port, agent port with its local address, and its state.
- **Key**: the common secret of bridge and MCP server.
- **Access data**: what an agent proves its right with; independent of the key.
- **Identity of the bridge**: what the agent recognises the bridge by; stays the same over restarts.
- **Port forwarding**: public address and port, outer port, end of its validity, and whether the bridge made it.
- **MCP server connection**: name, version and address of the MCP server, time of the connection, state.
- **Settings for the agent**: the generated text for a kind of agent; contains the access data and is therefore secret.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A person who has not seen the bridge before uses the first tool of a waiting MCP server within 5 minutes after copying the file, without writing any settings by hand.
- **SC-002**: Through the bridge 100% of the requests and answers in the tests are the same as with a direct connection.
- **SC-003**: On one computer the bridge adds at most 50 ms to a request in 95% of the cases.
- **SC-004**: In tests that break either connection at every point of an exchange, no request reaches the MCP server twice, and each running one ends with a failure that names the cause.
- **SC-005**: A lost connection is shown within 10 seconds, and after a new call of the MCP server the agent can go on within 5 seconds.
- **SC-006**: In tests with wrong keys and with foreign, damaged and random data at both ports, nothing reaches the other side, and the right MCP server and agent can still connect afterwards within 10 seconds.
- **SC-007**: A recording of the network traffic on both sides contains neither keys, access data nor content of the messages in readable form.
- **SC-008**: After the bridge is stopped, both ports are free and the forwarding is removed within 5 seconds. After it is killed, a forwarding limited in time ends within one hour.
- **SC-009**: Without port forwarding chosen, no data are sent to any address but those of the connected agent and MCP server, except once to remove an unlimited forwarding left from before.

## Assumptions

- The bridge runs at the agent, because the place of the device often cannot be reached from outside. The computer of the agent must be reachable by the MCP server: in the local network, by a VPN, by UPnP, or by a port forwarded by hand.
- If neither side can be reached, for example with a shared public address of the provider on both, the bridge does not help. A public server between them is out of scope.
- The MCP server in the main program follows as a feature of its own, with its tools, the rights of an agent and the confirmation of writes. Until then the bridge is of use only for tests.
  Ready-made MCP servers of others are not supported, because they do not call a bridge.
- The user reads the address and the key to the person at the MCP server; an automatic search is out of scope.
- "Similar to the other applications of the project" means the same platform, single file, window and command line, languages, form of the key and appearance as the router program.
- "Local IP" means this computer by default, and another local address only by choice.
- The bridge runs only while a person or a script has started it; it is not a Windows service.
- Agents that run in a cloud and cannot reach the computer of the user are out of scope. An agent still sends what it reads to the provider of its language model; the bridge cannot protect that, and the documentation says so.
- Windows Firewall may ask for consent before the outer port can be reached, which can need administrator rights; the bridge says so.
- The third program, port forwarding by UPnP and access by agents are allowed by the constitution since version 1.2.0, with the limits named there.
- The check with a real internet router, a real agent and Windows 7 is made by hand with the user before a release.
