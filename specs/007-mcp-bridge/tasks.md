---

description: "Task list for the MCP bridge"
---

# Tasks: MCP Bridge

**Input**: Design documents from `/specs/007-mcp-bridge/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: Included, because FR-036 and Principle VII of the constitution require them. Tests are written before the code of their phase and must fail first.

**Organization**: Tasks are grouped by user story.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: the user story of [spec.md](spec.md)
- `Core/` means `src/Configurator.Core/`, `Router/` means `src/Configurator.Router/`, `Bridge/` means `src/Configurator.Bridge/`, `Tests/` means `tests/Configurator.Core.Tests/`,
  `BridgeTests/` means `tests/Configurator.Bridge.Tests/`
- Every task that adds a visible text adds it in all six languages to the tables of its project (FR-035). Texts for agents are English only
- Tests with network connections use only the local computer and free ports, short times given from outside, and no fixed waiting. The four test projects run at the same time
- Fields are cited as `Entity.field` of the table in [data-model.md](data-model.md)

---

## Phase 1: Setup

- [X] T001 Create `Bridge/Configurator.Bridge.csproj` (console program `ConfiguratorBridge.exe`, `net48`, embedded libraries and linked files as in `Router/Configurator.Router.csproj`, also `ConsoleEnd.cs`, `NativeMethods.cs` and `QuestionForm.cs` of the router), `Bridge/app.manifest` like that of the router, `Bridge/Program.cs` that only writes the help, and `Bridge/Resources/App*.resx`; add it to `Configurator.slnx` (FR-031)
- [X] T002 Create `BridgeTests/Configurator.Bridge.Tests.csproj` like `tests/Configurator.Router.Tests/Configurator.Router.Tests.csproj`, with the needed `InternalsVisibleTo`; add it to `Configurator.slnx` and as a fourth entry of the matrix to `.github/workflows/ci.yml`; first tests in `BridgeTests/SingleFileTests.cs`: one file under 5 MB, no path of the build folder in it (depends on T001)

**Checkpoint**: the solution builds without warnings; three programs, each a single file.

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: common parts taken out of the router, and the protected outer port

### Common parts

- [X] T003 Take the key container out of `Core/Routing/RouterCertificate.cs` into `Core/Routing/KeyContainer.cs`, with the prefix as a parameter, so that programs remove only their own leftovers; all tests of `Tests/Routing/` stay unchanged and pass (research R-2, R-11)
- [X] T004 Take the time limit and the check of the strength out of `Core/Routing/ProtectedStream.cs` into `Core/Routing/Protection.cs`, make the user name in `Core/Routing/Scram.cs` a parameter, and let `Core/Routing/RouteWaiter.cs` listen on one given address too; existing tests unchanged, a new test for the address in `Tests/Routing/RouteWaiterTests.cs` (research R-7, R-10, R-11)

### Outer port

- [X] T005 [P] Tests of the messages in `Tests/Bridging/BridgeMessageTests.cs`: every kind of [contracts/bridge-exchange.md](contracts/bridge-exchange.md) byte by byte, longest and wrong lengths, unknown kinds below and from `80`, control characters in fields, random bytes (FR-005, FR-018)
- [X] T006 [P] Create the simulated MCP server `Tests/Bridging/SimulatedServer.cs`, written from the contract alone: its own message code, calls and signs of life, with settings to be slow, silent, wrong or of another version (FR-006, FR-036)
- [X] T007 [P] Tests of the protection in `Tests/Bridging/BridgeProtectionTests.cs`: wrong key, other version, somebody in between with another certificate, a router key exchange tried at the outer port, time limit, nothing but TLS before the proof, two bridges in one process, no key container left (FR-005, FR-013, FR-017)
- [X] T008 [P] Implement `Core/Bridging/BridgeFailure.cs` and `Core/Bridging/BridgeStatus.cs` with the states of [data-model.md](data-model.md), and `Core/Bridging/BridgeTimes.cs` for the times given from outside
- [X] T009 Implement `Core/Bridging/BridgeMessage.cs` (depends on T005)
- [X] T010 Implement `Core/Bridging/BridgeStream.cs`: TLS 1.2 at once, hello, proof, who I am, accepted or refused; `ServerConnection.name` and `ServerConnection.version` as in [data-model.md](data-model.md) (depends on T003, T004, T006, T007, T009)

**Checkpoint**: the router works as before; a simulated MCP server can prove the key at the bridge.

---

## Phase 3: User Story 1 - Use a distant MCP server from an agent (Priority: P1) 🎯 MVP

**Goal**: an agent uses the tools of an MCP server that has called the bridge

**Independent Test**: simulated agent and simulated MCP server exchange the same bytes through the bridge as directly, and every cut connection ends with the right failure

### Tests for User Story 1

- [X] T011 [P] [US1] Create the simulated agent `Tests/Bridging/SimulatedAgent.cs` and the assembly `Tests/Bridging/LocalBridge.cs` of server, bridge and agent, with `Tests/Routing/SimulatedNetwork.cs` between them on either side (FR-036)
- [X] T012 [P] [US1] Tests of HTTP in `Tests/Bridging/HttpTests.cs`: length and chunks, several requests in one connection, `Expect: 100-continue`, contradictory lengths, double fields, line breaks in fields, limits of head, body and time (research R-3)
- [X] T013 [P] [US1] Tests of the checks in `Tests/Bridging/AgentPortTests.cs`: every line and the order of the first table of [contracts/agent-port.md](contracts/agent-port.md), nothing at the MCP server, the token never passed on, TLS older than 1.2 refused, refusal of addresses that are not local, places taken by connections without a token, idle connections (FR-014, FR-018, FR-019, FR-021)
- [X] T014 [P] [US1] Tests of passing on in `Tests/Bridging/PassingOnTests.cs`: with and without sessions, event streams part by part, the standing GET stream, several agents of which one is slow, agent gone, 33rd call, the comparison with a direct connection, and the time added by the bridge (FR-022, FR-023, SC-002, SC-003)
- [X] T015 [P] [US1] Tests of the certificate in `Tests/Bridging/BridgeCertificateTests.cs`: no authority, no key usage, only the wanted addresses, the same after encrypting and reading again, new for another address, no container left (FR-028, research R-1, R-2)
- [X] T016 [P] [US1] Tests of the outer port in `Tests/Bridging/ServerReceiverTests.cs`: second server while the first lives and while it is silent, 40 silent callers, a steady stream of new ones, limit for one address, random and long data, the waiting goes on (FR-001, FR-004, FR-018, SC-006)
- [X] T017 [P] [US1] Tests of a cut connection in `Tests/Bridging/CutBridgeTests.cs`: either side cut before and after every message, silence at rest and during a call, a jump of the clock, a new call afterwards; no call twice, the failures of [contracts/agent-port.md](contracts/agent-port.md) with the right `id` (FR-024, FR-025, SC-004, SC-005)

### Implementation for User Story 1

- [X] T018 [P] [US1] Implement `Core/Bridging/HttpReader.cs` and `Core/Bridging/HttpWriter.cs` (depends on T012)
- [X] T019 [P] [US1] Implement `Core/Bridging/BridgeCertificate.cs` per [data-model.md](data-model.md) `BridgeIdentity.certificate`, `BridgeIdentity.private key` and `BridgeIdentity.addresses in it`, and `Core/Bridging/AgentToken.cs` per `AgentToken.32 random bytes`, with comparison in constant time (depends on T003, T015)
- [X] T020 [P] [US1] Implement `Core/Bridging/ServerReceiver.cs` and `Core/Bridging/ServerConnection.cs` with calls per [data-model.md](data-model.md) `Call.number`, `Call.method`, `Call.fields`, `Call.body`, `Call.state` and the section "State of a call", signs of life and farewell (depends on T010, T016)
- [X] T021 [US1] Implement `Core/Bridging/AgentAccess.cs` (the checks in their order, `AgentAddress.IPv4 address` of [data-model.md](data-model.md)) and `Core/Bridging/AgentListener.cs` (depends on T004, T013, T018, T019)
- [X] T022 [US1] Implement `Core/Bridging/BridgeHost.cs`, which opens both ports or none, joins calls and requests, counts, and answers 503 without a server (FR-002, FR-024, FR-029, FR-030) (depends on T008, T011, T014, T020, T021)
- [X] T023 [US1] Handle the loss of either side in `Core/Bridging/BridgeHost.cs` and `Core/Bridging/ServerConnection.cs`: signs of life, waiting again, unknown results, answers held back until complete, the last event of a begun stream with the `id` of the request (FR-024, FR-025, research R-5) (depends on T022, T017)
- [X] T024 [US1] Test in `Tests/Bridging/BridgeSecrecyTests.cs` that recorded traffic of both sides, state and exceptions contain neither key, token nor content (FR-020, FR-030, SC-007) (depends on T023)

**Checkpoint**: MVP in the tests. An agent uses a simulated MCP server.

---

## Phase 4: User Story 2 - Take over the settings for the agent (Priority: P1)

**Goal**: finished settings, with which Claude Code connects

**Independent Test**: a test and the real Claude Code connect with nothing but the generated settings

- [X] T025 [P] [US2] Tests of the settings file in `Tests/Bridging/BridgeSettingsTests.cs`: unusable values, secrets only encrypted, file of another user or damaged, not writable, equal ports, the public certificate file (FR-020, FR-028, FR-031)
- [X] T026 [P] [US2] Tests of the generated settings in `Tests/Bridging/AgentSettingsTests.cs`: a client that reads only them connects; escaped paths; not valid after a new token; still valid after a restart (FR-026 to FR-028)
- [X] T027 [P] [US2] Tests of `--start` and `--agent-settings` in `Tests/Bridging/BridgeCommandLineTests.cs` (FR-033)
- [X] T028 [US2] Implement `Core/Bridging/BridgeSettings.cs` per [data-model.md](data-model.md) `BridgeSettings.name`, `BridgeSettings.outer port`, `BridgeSettings.agent address`, `BridgeSettings.agent port`, `BridgeSettings.forwarding wanted`, `BridgeSettings.key`, `BridgeSettings.token`, `BridgeSettings.identity`, `BridgeSettings.forwarding left behind`, `BridgeSettings.language` and `BridgeSettings.window`, with `ConfiguratorBridge.pem` (depends on T019, T025)
- [X] T029 [US2] Implement `Core/Bridging/AgentSettings.cs` for Claude Code and in general form as in [contracts/agent-port.md](contracts/agent-port.md) (depends on T026, T028)
- [X] T030 [US2] Implement a first command line with `--start` and `--agent-settings` in `Core/Bridging/BridgeCommandLine.cs`, `Bridge/CommandLine.cs` and `Bridge/Program.cs` (depends on T023, T027, T029)
- [X] T031 [US2] Create `BridgeTests/TestProgram.cs`, which starts the simulated MCP server with one harmless, also slow, tool, and carry out "By hand, as soon as the agent port works" of [quickstart.md](quickstart.md) with Claude Code. The connection is checked with a configuration folder of its own; steps that use a model or an account need the consent of the **user**. Record the results there and correct research R-1 and R-5 and [contracts/agent-port.md](contracts/agent-port.md) if necessary (depends on T030)

**Checkpoint**: a real agent works through the bridge. Window and UPnP are only built after this.

---

## Phase 5: User Story 4 - Watch and stop the connection (Priority: P2)

**Goal**: the window, with the state of both sides and a "Stop" that acts at once. It comes before story 3, which has the same priority, because that one shows its results here

**Independent Test**: connect, disconnect and cut both sides and compare the window with what happened

- [X] T032 [P] [US4] Tests of stopping in `Tests/Bridging/StopTests.cs`: ports free, farewell, nothing passed on afterwards; a new key or token ends the connections with the old one (FR-002, FR-016, SC-008)
- [X] T033 [P] [US4] Tests of the window in `BridgeTests/BridgeFormTests.cs`: nothing open at the start, settings disabled while running, states, numbers without contents, hidden token, copying, questions with "Cancel" preselected, "Stop" without a question (FR-003, FR-032, FR-034, US1 scenario 1, US2 scenario 2)
- [X] T034 [US4] Complete `Core/Bridging/BridgeHost.cs` and `Core/Bridging/ServerConnection.cs` for stopping, replaced secrets and `BridgeStatus.agent sessions`, `BridgeStatus.time of the last request` and `BridgeStatus.last refusal` of [data-model.md](data-model.md) (depends on T023, T032)
- [X] T035 [US4] Implement `Bridge/BridgeForm.cs` and `Bridge/StatusText.cs` as in [contracts/bridge-program.md](contracts/bridge-program.md), without the parts for UPnP, and show it from `Bridge/Program.cs` without arguments (depends on T028, T033, T034)
- [X] T036 [US4] Implement `Bridge/AgentSettingsForm.cs` with both kinds, "Show", "Copy" and "Save…" (depends on T029, T033, T035)
- [X] T037 [US4] Tests of the layout in `BridgeTests/LayoutTests.cs` and of the texts in `BridgeTests/BridgeTextTests.cs`: six languages, normal and double font size, no text outside the tables (FR-035) (depends on T036)

**Checkpoint**: the bridge can be used by others in a local network or with a port forwarded by hand.

---

## Phase 6: User Story 3 - Be reached from the internet (Priority: P2)

**Goal**: port forwarding by UPnP on request, with the public address to pass on

**Independent Test**: simulated internet router with all its answers; then a real one

- [X] T038 [US3] Check research R-6 **with the user** at a real internet router by a small trial program outside the repository: search, public address, and, only after consent, one forwarding of short duration, its error codes and its removal. Compare the error codes with the UPnP specification and correct `specs/007-mcp-bridge/research.md`
- [X] T039 [P] [US3] Create the simulated internet router `Tests/Bridging/SimulatedInternetRouter.cs`: search and SOAP on the local computer, with every answer named in the scenario of [quickstart.md](quickstart.md) (depends on T038)
- [X] T040 [US3] Tests in `Tests/Bridging/PortForwardingTests.cs`: all these answers, renewal, change of address, removal at the end and at the next start, foreign entries untouched, only the outer port, no connection to another host, nothing sent if not chosen, except to remove an unlimited entry left behind, which is told, the waiting goes on (FR-007 to FR-012, SC-008, SC-009) (depends on T039)
- [X] T041 [US3] Implement `Core/Bridging/InternetRouter.cs`: search, description and SOAP, with the limits for untrusted answers (FR-012) (depends on T040)
- [X] T042 [US3] Implement `Core/Bridging/PortForwarding.cs` per [data-model.md](data-model.md) `Forwarding.public address`, `Forwarding.public port`, `Forwarding.end`, `Forwarding.limited or not`, `Forwarding.state` and `Forwarding.failure`, and connect it with `Core/Bridging/BridgeHost.cs` (depends on T034, T041)
- [X] T043 [US3] Add choice, question, public address and failures with advice to `Bridge/BridgeForm.cs` and `Bridge/StatusText.cs`, with tests in `BridgeTests/BridgeFormTests.cs` and `BridgeTests/LayoutTests.cs` (US3 scenarios 1 to 5) (depends on T037, T042)

**Checkpoint**: a call over the internet needs no setting by hand where the internet router allows it.

---

## Phase 7: User Story 5 - Run the bridge from the command line (Priority: P3)

**Goal**: everything of the window by arguments

**Independent Test**: a script starts the bridge, uses a tool, ends it, and checks output and exit code

- [ ] T044 [P] [US5] Tests of the arguments in `Tests/Bridging/BridgeCommandLineTests.cs`: each one, mistakes, secrets as arguments refused and not repeated, the warnings for `--forward` and `--agent-address`, addresses and `--show-key` (FR-003, FR-007, FR-020, FR-021, FR-033)
- [ ] T045 [P] [US5] Tests of the program in a process of its own in `BridgeTests/ConsoleTests.cs`: output, encoding, exit codes, nothing opened after a mistake, Ctrl+C with ports and forwarding released, end by force and new start (US5, SC-008)
- [ ] T046 [US5] Complete `Core/Bridging/BridgeCommandLine.cs` and `Bridge/CommandLine.cs` as in [contracts/bridge-program.md](contracts/bridge-program.md), with the warnings (depends on T030, T042, T044, T045)

---

## Phase 8: Polish & Cross-Cutting Concerns

- [ ] T047 [P] Describe the third program in `README.md`: purpose, the first use, what is not checked yet, that whoever controls the computer of the bridge can read the messages (FR-015), and that an agent sends what it reads to the provider of its language model; say in `specs/004-modbus-router/research.md` R-16 which parts moved
- [ ] T048 [P] Compare the three files of [contracts/](contracts/) with the program, `bridge-exchange.md` byte by byte
- [ ] T049 Break the rules of FR-002, FR-004, FR-008 to FR-025, FR-029 and FR-030 in a temporary copy of `Core/` and `Bridge/` and confirm that a test fails for each; record the result in [data-model.md](data-model.md) (depends on T046)
- [ ] T050 Review the feature with Principles I and IV of the constitution, above all both open ports, and write the result to `specs/007-mcp-bridge/checklists/safety.md` (depends on T046)
- [ ] T051 Run the automatic scenarios of `specs/007-mcp-bridge/quickstart.md` as 32-bit and 64-bit processes, record the result there, and confirm that `git status`, the embedded files and all three programs contain nothing private (depends on T047 to T050)
- [ ] T052 Carry out "By hand, before a release" of `specs/007-mcp-bridge/quickstart.md` **with the user**, including SC-001, and record the results there

---

## Dependencies & Execution Order

```text
Setup ─> Foundational ─> US1 ─> US2 ─> US4 ─> US3 ─> US5 ─> Polish ─> T052 (release)
```

- US2 needs the ports of US1. US4 needs the settings of US2. US3 needs the window of US4 only for T043; T038 to T041 can begin after Phase 2. US5 needs the forwarding (T042).
- T003 and T004 are the only tasks that touch the router. They are finished when all its tests pass as they were.
- T031, T038 and T052 need the user, at least in part. T031 should come early: a failure changes the design of the agent port.

Tasks that share files are not parallel: `BridgeHost.cs` (T022, T023, T034, T042), `ServerConnection.cs` (T020, T023, T034), `BridgeCommandLine.cs` and `Bridge/CommandLine.cs` (T030, T046), `BridgeCommandLineTests.cs` (T027, T044), `Bridge/Program.cs` (T001, T030, T035), `BridgeForm.cs`, `StatusText.cs` and
`BridgeFormTests.cs` (T033, T035, T043), `LayoutTests.cs` (T037, T043), all `*.resx` (every task with texts).

## Parallel Examples

- **Foundational**: T005 to T008 together, beside T003 and then T004
- **US1**: T011 to T017 together; then T018, T019, T020 together
- **US2**: T025, T026, T027 together
- **US4**: T032, T033 together
- **US3**: T038, then T039, beside the work on US4
- **US5**: T044, T045 together
- **Polish**: T047, T048 together

## Implementation Strategy

1. **MVP**: phases 1 to 4. Story 1 alone works only in the tests; with story 2 a real agent can be used on one computer. Decide after T031 whether the design holds.
2. **US4**, then **US3**, make the bridge ready for other people; **US5** completes automation.
3. The bridge is useful for real work only with the MCP server in the main program, a later feature. It can be specified as soon as phase 2 has proved `bridge-exchange.md`.
4. After each phase: all tests pass, new windows are in the layout tests, then a commit when the user asks for it.
