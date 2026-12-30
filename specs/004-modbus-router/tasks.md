---

description: "Task list for Modbus RTU through a router"
---

# Tasks: Modbus RTU through a Router

**Input**: Design documents from `/specs/004-modbus-router/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: Included, because FR-028 and Principle VII of the constitution require them. Tests are written before the
code of their phase and must fail first.

**Organization**: Tasks are grouped by user story.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: the user story of [spec.md](spec.md)
- `Core/` means `src/Configurator.Core/`, `App/` means `src/Configurator.App/`, `Router/` means `src/Configurator.Router/`,
  `Tests/` means `tests/Configurator.Core.Tests/`, `AppTests/` means `tests/Configurator.App.Tests/`, `RouterTests/` means
  `tests/Configurator.Router.Tests/`
- Every task that adds a visible text adds it in all six languages to the tables of its project (FR-027)
- Tests with network connections use only the local computer and free ports, short times given from outside, and no fixed waiting

---

## Phase 1: Setup

- [X] T001 Create `Router/Configurator.Router.csproj` (console program `ConfiguratorRouter.exe`, `net48`, embedded libraries as in `App/Configurator.App.csproj`, no device descriptions), `Router/app.manifest` with `consoleAllocationPolicy` (research R-13) and, as in `App/app.manifest`, `asInvoker`, the supported versions of Windows and DPI awareness (constitution, Principle IV), the linked files of research R-16, `Router/Resources/App[.uk|.de|.fr|.es|.ja].resx` and a minimal `Router/Program.cs`; add it to `Configurator.slnx`. It is not named in `InternalsVisibleTo` of `Core/Configurator.Core.csproj` (FR-022)
- [X] T002 Create `RouterTests/Configurator.Router.Tests.csproj` with a reference to the simulated lines of `Tests/Communication/` (`InternalsVisibleTo` in `Tests/Configurator.Core.Tests.csproj` and `Router/Configurator.Router.csproj`), add it to `Configurator.slnx` and as a third step to `.github/workflows/ci.yml`; first test in `RouterTests/SingleFileTests.cs`: one file under 5 MB that starts from an empty folder, with `asInvoker` and DPI awareness in its manifest (FR-022) (depends on T001)

**Checkpoint**: the solution builds without warnings, both programs are single files.

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: the division at the line, and the protected connection

### The line

- [X] T003 [P] Tests of the part at the line in `Tests/Communication/SerialLineTests.cs` with `SimulatedDevice` and `VirtualClock`: pauses, one transmission for each request, late answers taken away before another request, echo in all three modes, long answers at low speed, complete answer noticed at once, unplugged adapter (FR-009 to FR-011, "Passing on" in [contracts/router-exchange.md](contracts/router-exchange.md))
- [X] T004 Take the part at the line out of `Core/Communication/Modbus/ModbusMaster.cs` into `Core/Communication/ILine.cs` and `Core/Communication/SerialLine.cs`, with `LineRequest.frame` and `LineResult.status` as in [data-model.md](data-model.md) `LineRequest.frame` and `LineResult.status`; the master keeps repetitions, judging, echo and record. All existing tests pass **without a change of their expectations** (research R-4) (depends on T003)
- [X] T005 Open lines by `AdapterInfo` instead of by a port name in `Core/Communication/DeviceFinder.cs`, `Core/Communication/DeviceSession.cs` and `DeviceAccess` in `Core/Workspaces/DeviceWorker.cs`; add `AdapterInfo.Route` in `Core/Interfaces/ConnectionAttempt.cs`; adapt `Tests/Communication/SimulatedLine.cs` (depends on T004, T010)
- [X] T006 [P] Add `ConnectionLost` and `RouterStopped` to `Core/Communication/Ports/PortFailure.cs` per [data-model.md](data-model.md) `LineResult.port failure` and section "Failures", with their texts in `Core/Communication/DeviceText.cs` and `Core/Resources/Device*.resx` (FR-008)

### The exchange

- [X] T007 [P] Tests of the messages in `Tests/Routing/RouterMessageTests.cs`: every message of [contracts/router-exchange.md](contracts/router-exchange.md) byte by byte, wrong lengths, random bytes; the recognition request contains no valid serial frame at any position, and its first byte is no address and not the broadcast (FR-020, FR-020a, research R-8)
- [X] T008 [P] Tests of the key and the proof in `Tests/Routing/RouterKeyTests.cs` and `Tests/Routing/ScramTests.cs`: check character, letters that are read as digits, `ToString()` without the key; example of RFC 7677, wrong key, other certificate, wrong signature of the router, too few and too many iterations (FR-017, FR-017a, research R-1, R-2)
- [X] T009 [P] Tests of the protected connection in `Tests/Routing/ProtectionTests.cs`: both directions of the network connection, wrong key, somebody in between with a certificate of their own, another version, time limits, two routers in one process at the same time, no key container left after the end and after a killed process (FR-017 to FR-018, research R-3)
- [X] T010 [P] Implement `Core/Routing/Route.cs`, `Core/Routing/RouteIdentity.cs` and `Core/Routing/RouteFailure.cs` per [data-model.md](data-model.md) `Route.direction`, `Route.host`, `Route.network port`, `Route.kind`, `Route.name`, `RouteKind`, `RouteIdentity.kind`, `RouteIdentity.name`, `RouteIdentity.manufacturer`, `RouteIdentity.model`, `RouteIdentity.version` and `RouteIdentity.greeting`, and `RouteFailureKind` with its texts in `Core/Resources/Device*.resx` (FR-008)
- [X] T011 [P] Implement `Core/Routing/RouterMessage.cs` (depends on T007)
- [X] T012 [P] Implement `Core/Routing/RouterKey.cs` per [data-model.md](data-model.md) `RouterKey`, and `Core/Routing/Scram.cs` (depends on T008)
- [X] T013 Implement `Core/Routing/RouterCertificate.cs` with the removal of leftovers, and `Core/Routing/ProtectedStream.cs`: TLS 1.2 with a new server name for each connection, then the proof (research R-1, R-3) (depends on T009, T011, T012)
- [X] T014 [P] Create the simulated network `Tests/Routing/SimulatedNetwork.cs` between two real local connections: delays, splits, holds back, cuts before or after any message, damages, records; clocks and short times as in research R-18 (FR-028)
- [ ] T015 Check TLS on Windows 7 SP1 by hand **with the user**, by a small trial program outside the repository that uses the code of T013; record the result in [quickstart.md](quickstart.md). It blocks nothing, but a failure changes research R-1 before more is built on it (depends on T013)

**Checkpoint**: a direct connection works exactly as before; two ends can make a protected connection.

---

## Phase 3: User Story 1 - Work with a device through a router (Priority: P1) 🎯 MVP

**Goal**: everything that works with a direct connection works through a router that waits

**Independent Test**: the same backup, change and restore directly and through the router give the same requests on the simulated line, values and reports

### Tests for User Story 1

- [X] T016 [P] [US1] Tests of the router in `Tests/Routing/RouterHostTests.cs`: line opened only while used, second main program refused without disturbance, only offered ports, frames that are refused, one transmission for each request, request too late, also after a jump of the clock, or withdrawn, stopping during a request, ports free within 2 s (FR-010 to FR-012, FR-014 to FR-016, FR-026, SC-008)
- [X] T017 [P] [US1] Tests of whole operations in `Tests/Routing/RoutedDeviceTests.cs`: search on several lines, speeds and addresses, backup, change and restore compared with a direct connection; delay of 300 ms; silent device told apart from a lost connection (acceptance scenarios 1 to 4, FR-004, FR-005, FR-013, SC-001, SC-003); time against a direct connection with a line as slow as a real one (SC-002, research R-18)
- [X] T018 [P] [US1] Tests of a cut connection in `Tests/Routing/CutConnectionTests.cs`: a restore with the connection cut before and after every message in turn: no write twice, none after the report, result of the running write unknown, report agrees with the registers; loss noticed at rest and during a request within 10 s; a router that stays "alive" but never tells the result is a lost connection, not a silent device (FR-011, FR-012, FR-014, SC-004, SC-006)
- [X] T019 [P] [US1] Tests of foreign data in `Tests/Routing/ForeignDataTests.cs`: random, damaged, endless and very slow data at the open port of the router; recorded traffic contains no key, value, register or name (FR-018, SC-007, SC-011)
- [X] T020 [P] [US1] Tests of the saved route in `Tests/Archives/RouteJsonTests.cs` and `Tests/Workspaces/ProgramSettingsTests.cs`: written and read again, files without it, every invalid field gives a warning and no proposal, no key in any file, key in the settings only when wanted and unreadable for others (FR-007, research R-15)
- [X] T021 [P] [US1] Tests of the workspace in `Tests/Workspaces/RouteTests.cs`: open and close a route, lines of the router as adapters, search and connect on one route without a new connection, connect again after a loss, going offline closes it, network connections only to the address given, every `RouteFailureKind` (acceptance scenarios 5 to 7, FR-008, FR-014, FR-019, research R-17)
- [X] T022 [P] [US1] Tests of the dialog in `AppTests/RouteDialogTests.cs`: opening, choosing and entering open nothing; mistakes in address, port and key; "Scan" only when connected; names of router and line in every place of "Elsewhere" in [contracts/screens.md](contracts/screens.md), in particular before every write (FR-001, FR-002, FR-006)

### Implementation for User Story 1

- [X] T023 [US1] Implement `Core/Routing/RouterHost.cs`, `Core/Routing/RouterStatus.cs` and `Core/Routing/RouterSettings.cs` with its values, still without a file: waiting on IPv4 and IPv6, recognition, limits before the proof, lines, clock and "valid until", "alive", notice, status without contents; clock and times from outside (research R-18) (FR-009 to FR-018, FR-025) (depends on T004, T010, T013)
- [X] T024 [US1] Implement `Core/Routing/RouteConnection.cs` with the states of [data-model.md](data-model.md) `RouteConnection.state`, calling, recognition, "alive" and reckoning of the clock, and `Core/Routing/RouterLine.cs`; lines per [data-model.md](data-model.md) `RemoteLine`; until T051 anything that is not a router gives `NotARouter` (research R-6, R-7, R-18) (depends on T006, T010, T013)
- [X] T025 [P] [US1] Write and read the route in `Core/Archives/ValueVersion.cs`, `Core/Archives/VersionWriter.cs` and `Core/Archives/VersionReader.cs` per [data-model.md](data-model.md) `connection.route.direction`, `connection.route.kind`, `connection.route.host`, `connection.route.port` and `connection.route.name`, with new problem texts in `Core/Resources/Messages*.resx`; change `specs/001-device-file-format/contracts/values-json.md` at the same time (depends on T010)
- [X] T026 [P] [US1] Keep the last route and, if wanted, the encrypted key in `Core/Workspaces/ProgramSettings.cs` (research R-15) (depends on T010, T012)
- [X] T027 [US1] Add the route to `Core/Workspaces/Workspace.cs`, `Core/Workspaces/DeviceWorker.cs` and `Core/Workspaces/ConnectionRequest.cs` per [contracts/routes-api.md](contracts/routes-api.md): `OpenRoute`, `CloseRoute`, `GetAdapters`, proposal, connecting again (depends on T005, T024, T025, T026)
- [X] T028 [US1] Create `App/Controls/RoutePanel.cs` and put it into `App/Forms/ConnectionDialog.cs` with "Direct" and "Call a router" per [contracts/screens.md](contracts/screens.md), where the converter is named only from T053 on; every state of the dialog in `AppTests/LayoutTests.cs` (depends on T027)
- [X] T029 [US1] Name router and line in `App/Controls/SourceNames.cs`, `App/Controls/PlanGrid.cs`, `App/Forms/MainForm.cs`, `App/Forms/IDialogs.cs`, `App/Forms/ChangeValueDialog.cs`, `App/Forms/WritePlanDialog.cs`, `App/Forms/WriteReportDialog.cs` and `App/Forms/FramesWindow.cs`; tell the kinds of loss apart; remember route and key (FR-006, FR-008) (depends on T028)
- [X] T030 [US1] Make the router usable in its simplest form in `Router/CommandLine.cs`, started by `Router/Program.cs`: `--list`, `--ports`, `--listen` and `--key-file`; without a key file a key for this run is made and written out, but not kept until T045; state as text, end by Ctrl+C (FR-029) (depends on T001, T023)

**Checkpoint**: MVP. Both programs work together on one computer with one adapter (steps 1 to 3 "by hand, at once" in [quickstart.md](quickstart.md)); a trial on the real converter only reads.

---

## Phase 4: User Story 2 - Let the router call the program (Priority: P2)

**Goal**: the same work when only the router can open the connection

**Independent Test**: the tests of story 1 with the roles of the waiting and the calling side exchanged

### Tests for User Story 2

- [X] T031 [P] [US2] Run `Tests/Routing/RoutedDeviceTests.cs`, `Tests/Routing/CutConnectionTests.cs` and `Tests/Routing/ForeignDataTests.cs` in both directions (acceptance scenario 4, SC-001, SC-004, SC-007)
- [X] T032 [P] [US2] Tests in `Tests/Routing/RouteWaiterTests.cs`: port open only while waiting and closed at once by stopping, connecting and closing the dialog; a wrong caller does not end the waiting and, with a key entered, causes no question; the router calls before the program waits, and again after a loss; a second router is refused; port in use; the router calls only the address given (acceptance scenarios 1 to 3, FR-003, FR-014, FR-015, FR-018, FR-019)
- [X] T033 [P] [US2] Tests in `AppTests/RouteDialogTests.cs`: waiting, addresses of this computer, stopping by button, "Close" and Esc; connecting again after a loss brings the dialog, already waiting, and goes on by itself (FR-003)

### Implementation for User Story 2

- [X] T034 [US2] Implement `Core/Routing/RouteWaiter.cs` and waiting in `Core/Routing/RouteConnection.cs` and `Core/Workspaces/Workspace.cs`, with `GetReachableAddresses`; opening the port again only as in [data-model.md](data-model.md) section "State of a route connection" (depends on T024, T027)
- [X] T035 [US2] Let the router call, and call again after the times of [data-model.md](data-model.md) section "State of the router program", in `Core/Routing/RouterHost.cs`; `--call` in `Router/CommandLine.cs` (depends on T023, T030)
- [X] T036 [US2] Add "Wait for a router" to `App/Controls/RoutePanel.cs` and `App/Forms/ConnectionDialog.cs`, with the hint about the firewall, and connecting again through the dialog to `App/Forms/MainForm.cs` (depends on T028, T034)

**Checkpoint**: every test of story 1 passes in both directions.

---

## Phase 5: User Story 3 - Run the router with a window (Priority: P2)

**Goal**: a person without knowledge of parameters can start the router

**Independent Test**: start the file from an empty folder, connect, take away and give back adapter and network, and compare the window with what happened

### Tests for User Story 3

- [X] T037 [P] [US3] Tests of the settings in `Tests/Routing/RouterSettingsTests.cs`: missing, damaged and unwritable file; every field of [data-model.md](data-model.md) `RouterSettings` optional (FR-022)
- [X] T038 [P] [US3] Tests of the window in `RouterTests/RouterFormTests.cs`: nothing open at the start; "Start" only with everything needed; state, line and numbers; port in use; adapter that comes back under another name; question before stopping, "Cancel" preselected; no content of a request anywhere (acceptance scenarios 1 to 5, FR-016, FR-023, FR-025, FR-026)
- [X] T039 [P] [US3] Tests of the texts and layout in `RouterTests/LayoutTests.cs` and `RouterTests/RouterTextTests.cs`: same keys in six languages, no cut text at normal and double font size, no text in the code (FR-027)

### Implementation for User Story 3

- [X] T040 [US3] Load and save the file in `Core/Routing/RouterSettings.cs`, with all fields per [data-model.md](data-model.md) `RouterSettings.ports`, `RouterSettings.direction`, `RouterSettings.host`, `RouterSettings.network port`, `RouterSettings.key`, `RouterSettings.name`, `RouterSettings.language` and `RouterSettings.window` (depends on T023)
- [X] T041 [US3] Implement `Router/RouterForm.cs` per [contracts/router-program.md](contracts/router-program.md), and start it from `Router/Program.cs` without arguments, leaving a console of its own (research R-13) (depends on T035, T040)

**Checkpoint**: step 5 "by hand, at once" in [quickstart.md](quickstart.md).

---

## Phase 6: User Story 4 - Run the router from the command line (Priority: P3)

**Goal**: everything that the window can do, for scripts

**Independent Test**: a script starts the router in both directions, makes a backup, ends it, and checks output and exit code

### Tests for User Story 4

- [X] T042 [P] [US4] Tests of the arguments in `Tests/Routing/RouterCommandLineTests.cs`: every argument and mistake of [contracts/router-program.md](contracts/router-program.md), IPv6, nothing opened after a mistake, a key as an argument is refused (acceptance scenario 2, FR-017a, FR-024)
- [X] T043 [P] [US4] Tests with the built program in `RouterTests/CommandLineTests.cs`, `RouterTests/ConsoleTests.cs` and `RouterTests/TestProgram.cs`: output and exit codes of help, list, new key, mistakes and a port in use; end by Ctrl+C and Ctrl+Break; six languages in redirected output (acceptance scenarios 1, 3, 4, FR-024, FR-027)

### Implementation for User Story 4

- [X] T044 [US4] Implement `Core/Routing/RouterCommandLine.cs` with all arguments (depends on T040)
- [X] T045 [US4] Implement `Router/CommandLine.cs`: lines of state, output in UTF-8 with the former code page restored, exit codes, end by the keyboard and by closing the console; it completes the simple form of T030 and T035 (depends on T035, T044)

**Checkpoint**: all of [contracts/router-program.md](contracts/router-program.md) works.

---

## Phase 7: User Story 5 - Use a converter of another manufacturer (Priority: P3)

**Goal**: ready-made converters work with a limited set of functions, and what they cannot guarantee is told

**Independent Test**: reading, change and restore of story 1 against simulated converters of both kinds and in both directions

### Tests for User Story 5

- [X] T046 [US5] Create `Tests/Routing/SimulatedConverter.cs`: both kinds, both directions; greeting, signs of life, memory, silence, late answers, exceptions 0A and 0B, unit 0 turned into 1, answers of another program, a statement about itself (FR-028, [converters.md](converters.md))
- [X] T047 [P] [US5] Tests in `Tests/Routing/ConverterTests.cs` and `Tests/Workspaces/ConverterTests.cs`: a router is recognised and a converter is not, within 3 s; kind found without a question at both proposed ports, the known kind first; nothing written while it is unknown; only permitted requests; values as with a direct connection; no late, foreign or remembered answer confirms a write; a search does not make a new connection for each silent address; a calling converter is awaited again for the other kind, only from the same address, and this can be stopped; waiting with a key refuses it without a question (acceptance scenarios 1 to 7, FR-020a to FR-021b, FR-021e, FR-021f, SC-009, SC-010) (depends on T046)
- [X] T048 [P] [US5] Tests of the decisions in `Tests/Communication/ConfirmationTests.cs` and `AppTests/ConverterDialogTests.cs`: consent before the first use, separate warning if a router or key was expected, decision before the first write, warning for communication settings, words of the report; "Cancel" preselected (FR-021a, FR-021c, FR-021d)

### Implementation for User Story 5

- [X] T049 [P] [US5] Implement `Core/Routing/NetworkChannel.cs`, with a new connection after a missing answer where the program calls, except during a search (research R-11) (depends on T046)
- [X] T050 [P] [US5] Implement `Core/Routing/ConverterLine.cs` (research R-10, R-11) (depends on T046)
- [X] T051 [US5] Recognise converters, their kind and their statement in `Core/Routing/RouteConnection.cs`, treat the two kinds as two lines of which one is left out in `Core/Interfaces/SearchPlan.cs` and `Core/Communication/DeviceFinder.cs`, wait for a calling converter again where the kind changes, and ask for consent in `Core/Workspaces/Workspace.cs` (FR-003, FR-020a to FR-021b, research R-9) (depends on T034, T049, T050)
- [X] T052 [US5] Add the decision and the words for converters to `Core/Communication/ChangePlan.cs`, `Core/Communication/Confirmation.cs`, `Core/Communication/ChangeReport.cs` and `Core/Communication/DeviceText.cs`; route in the file without a meaning of speed and frame (research R-10, R-12) (depends on T051)
- [X] T053 [US5] Name and show converters in `App/Controls/RoutePanel.cs`, `App/Controls/PlanGrid.cs`, `App/Forms/ConnectionDialog.cs`, `App/Forms/ConverterDialog.cs`, `App/Forms/ChangeValueDialog.cs`, `App/Forms/WritePlanDialog.cs`, `App/Forms/WriteReportDialog.cs` and `App/Forms/FramesWindow.cs` per [contracts/screens.md](contracts/screens.md); new questions in `AppTests/LayoutTests.cs` (depends on T036, T052)

**Checkpoint**: all five stories work.

---

## Phase 8: Polish & Cross-Cutting Concerns

- [ ] T054 [P] Change the documents of features 001 to 003 as listed under "Consequences" in [plan.md](plan.md), except `values-json.md`, which T025 has changed, and describe the second program and the ways to connect in `README.md`
- [ ] T055 [P] Compare the four files of [contracts/](contracts/) with the programs, `router-exchange.md` byte by byte
- [ ] T056 Break the rules of FR-003, FR-006 to FR-021f, FR-025 and FR-026 in a temporary copy of `Core/`, `App/` and `Router/` and confirm that a test fails for each; record the result in [data-model.md](data-model.md)
- [ ] T057 Review the feature with Principle I and with the protection of Principle IV and write the result to `specs/004-modbus-router/checklists/safety.md`
- [ ] T058 Run the automatic scenarios of [quickstart.md](quickstart.md) as 32-bit and 64-bit processes, record the result there, and confirm that `git status`, the embedded files and both programs contain nothing private (depends on T054 to T057)
- [ ] T059 Carry out "By hand, before a release" of [quickstart.md](quickstart.md) **with the user**, including the connection by a person who has not seen the router (SC-005), and record the results there

---

## Dependencies & Execution Order

```text
Setup ─> line (T003–T006) ──────┬─> US1 ─> US2 ─┬─> US3 ─> US4 ─┐
     └─> exchange (T007–T014) ──┘               └─> US5 ────────┴─> Polish ─> T059 (release)
```

- US2 needs the connection of US1. US3 and US4 need both directions, so US2. US4 needs the settings of US3 (T040). US5 needs waiting
  (T034), but neither US3 nor US4.
- T015 and T059 need the user and other computers. T015 should come early; T059 is due before a release, not before a merge.
- T004 is the only task that touches the present way to a device. It is finished when all tests of features 002 and 003 pass as they were.

Tasks that share files are not parallel: `Workspace.cs` (T027, T034, T051), `RouteConnection.cs` (T024, T034, T051), `RouterHost.cs` (T023, T035), `RouterSettings.cs` (T023, T040), `MainForm.cs` (T029, T036),
`Router/Program.cs` (T001, T030, T041), `Router/CommandLine.cs` (T030, T035, T045), `RoutePanel.cs` and `ConnectionDialog.cs` (T028, T036, T053), `DeviceFinder.cs` (T005, T051),
`DeviceText.cs` (T006, T052), the dialogs for writing (T029, T053), `RouteDialogTests.cs` (T022, T033, T048), all `*.resx` (every task with texts), `LayoutTests.cs` (T028, T053).

## Parallel Examples

- **Foundational**: T003, T007, T008, T009 together; T006, T010, T014 beside them; then T011 and T012 together; T005 after T004 and T010
- **US1**: T016 to T022 together; T023 beside T024; T025 and T026 together
- **US2**: T031, T032, T033 together; T035 beside T034
- **US3**: T037, T038, T039 together
- **US4**: T042, T043 together
- **US5**: T047, T048 together; T049, T050 together
- **Polish**: T054, T055 together

## Implementation Strategy

1. **Phases 1 and 2** change nothing visible. The direct connection is checked on the real converter before going on, reading only.
2. **MVP**: phase 3. Both programs can be tried at once on one computer.
3. **US2**, then **US3** and **US4**, which make the router ready for other people.
4. **US5** last: it depends on nothing that comes later, and real converters are needed to trust it.
5. After each phase: all tests pass, new windows are in the layout tests, then a commit when the user asks for it.
