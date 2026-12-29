---

description: "Task list for the user interface"
---

# Tasks: User Interface

**Input**: Design documents from `/specs/003-user-interface/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: Included, because FR-045 and Principle VII of the constitution require them. Tests are written before the
code of their phase and must fail first.

**Organization**: Tasks are grouped by user story.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: the user story of [spec.md](spec.md)
- `Core/` below means `src/Configurator.Core/`, `App/` means `src/Configurator.App/`, `Tests/` means
  `tests/Configurator.Core.Tests/`, `AppTests/` means `tests/Configurator.App.Tests/`
- Every task that adds a visible text adds it in all six languages to `App/Resources/App*.resx` (FR-042)

---

## Phase 1: Setup

- [X] T001 Create `App/Configurator.App.csproj` (`WinExe`, `Configurator.exe`, AnyCPU without prefer 32-bit), `App/app.manifest` (`asInvoker`, Windows 7 to 11, DPI awareness "system", common controls 6) and a minimal `App/Program.cs`; add it to `Configurator.slnx`. The project is not named in `InternalsVisibleTo` of `Core/Configurator.Core.csproj` (FR-043, research R-9)
- [X] T002 Embed `Configurator.Core.dll`, `YamlDotNet.dll` and `THIRD-PARTY-NOTICES.md` in the executable, and load the libraries by `AssemblyResolve` in `App/EmbeddedLibraries.cs` before any method that uses them (research R-3) (depends on T001)
- [X] T003 Create `AppTests/Configurator.App.Tests.csproj` with a runner for tests on an STA thread in `AppTests/WindowThread.cs` that skips with a reason where no windows can be created; make the simulated device of `Tests/Communication/` usable there; add the project to `Configurator.slnx` and to `.github/workflows/ci.yml` (research R-14) (depends on T001)
- [X] T004 [P] Create the fixture maker `Tests/Workspaces/WorkspaceFixtures.cs`: archives with groups, parameters with and without subparameters, several versions, unread, unknown and secret items, a visibility condition, and a large file of 2,000 parameters with 50 versions

**Checkpoint**: the solution builds without warnings; an empty window starts from the executable alone.

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: rows, their values, texts and the empty main window, used by every story

### Tests

- [X] T005 [P] Tests of the rows in `Tests/Workspaces/RowTreeTests.cs`: every rule of "Rows" in [data-model.md](data-model.md): order, levels, "Other" and "Unknown parameters", opening one and all, search with parents and restoring, hidden rows and unknown conditions (FR-007, FR-010, FR-011)
- [X] T006 [P] Tests of shown values in `Tests/Workspaces/RowValuesTests.cs`: every row of "State of a value" in [data-model.md](data-model.md); decimal comma and point by regional settings, no separators of thousands; a secret value appears in no text, details included (FR-008, FR-009, FR-040)
- [X] T007 [P] Tests of the settings in `Tests/Workspaces/ProgramSettingsTests.cs`: missing, damaged, unwritable file; unusable values give defaults; nothing is written without a change (FR-043, research R-12)

### Implementation

- [X] T008 [P] Make `Core/Resources/TextTables.cs` public and able to read tables of another assembly, and add the items of a visibility condition to `Core/Communication/ItemDependencies.cs` per [contracts/workspace-api.md](contracts/workspace-api.md)
- [X] T009 Implement `Core/Workspaces/RowTree.cs` per [data-model.md](data-model.md) `Row.kind` and `Row.hasChildren` (depends on T004)
- [X] T010 Implement `Core/Workspaces/RowValues.cs` per [data-model.md](data-model.md) `RowValue.state` and `RowValue.marks` (depends on T009)
- [X] T011 [P] Implement `Core/Workspaces/ProgramSettings.cs` per [data-model.md](data-model.md) `ProgramSettings`
- [X] T012 Implement languages and fonts in `App/Localization/AppText.cs` and `App/Localization/UiFont.cs` with the tables `App/Resources/App[.uk|.de|.fr|.es|.ja].resx`, English for a system language that is not supported, change at runtime, and the base class `App/Forms/LocalizedForm.cs`; test in `AppTests/AppTextTests.cs` that all languages have the same keys and places for details, and that no text stands in the code of `App/Forms/` and `App/Controls/` (FR-042, research R-9) (depends on T003, T008)
- [X] T013 Implement the table in `App/Controls/ParameterGrid.cs` and `App/Controls/TreeCell.cs`: virtual mode, [+] and [-] by mouse and keyboard, signs with tooltips, position kept when rows are opened and closed (research R-1); test in `AppTests/ParameterGridTests.cs` with 2,000 parameters: scrolling under 0.1 s, opening and closing all (SC-001) (depends on T009, T010)
- [X] T014 Implement `App/Forms/MainForm.cs` with menus, tool bar, details of the chosen row and status line per [contracts/screens.md](contracts/screens.md), `App/Forms/AboutDialog.cs`, and the handling of unexpected errors with a text that can be copied in `App/Forms/ErrorDialog.cs` and `App/Program.cs` (FR-044) (depends on T002, T011, T012, T013)
- [X] T015 Test in `AppTests/LayoutTests.cs` that opens every window in six languages at normal and double font size and finds cut texts; every later dialog is added to its list (SC-010) (depends on T014)

**Checkpoint**: the main window opens in six languages with an empty table.

---

## Phase 3: User Story 1 - Look at a parameter file (Priority: P1) 🎯 MVP

**Goal**: a backup can be read on any computer without a device

**Independent Test**: open a file with several versions; the rows equal its content; a damaged file leaves the open one

### Tests for User Story 1

- [X] T016 [P] [US1] Tests in `Tests/Workspaces/WorkspaceFileTests.cs`: the last version is chosen, another can be chosen, a damaged or newer file keeps the open one and gives all problems, items unknown to the description, large file within 3 s, read outside the calling thread (acceptance scenarios 1 to 5, FR-001, FR-002, FR-005, SC-001)
- [X] T017 [P] [US1] Tests in `AppTests/OpenFileTests.cs`: opening by argument, by dropping and by dialog service; more than one file refused; versions listed with time, origin, comment, device and completeness; the source of the values and "not verified" are always visible (FR-001, FR-005, FR-012); the window reacts within 0.2 s while the large file is opened (FR-041, SC-009)

### Implementation for User Story 1

- [X] T018 [US1] Implement `Core/Workspaces/Workspace.cs` with `Open` (reading outside the thread of the window), `SelectVersion`, `Changed` and `CanDo` for the commands of this story, per [data-model.md](data-model.md) `Workspace` and `OpenFile.chosen version number`
- [X] T019 [US1] Connect the main window: open, drop, argument, version list, search, opening and closing rows, hidden rows, details, in `App/Forms/MainForm.cs` and `App/Program.cs` (depends on T018)
- [X] T020 [P] [US1] Implement `App/Forms/ProblemsDialog.cs` with positions and copying as text (FR-002)
- [X] T021 [US1] Test in `AppTests/SingleFileTests.cs`: only the executable in an empty folder starts with a file, shows it, ends, and has written nothing except the settings (FR-043) (depends on T019)

**Checkpoint**: the program is useful as a viewer and can be shown to the user.

---

## Phase 4: User Story 2 - Connect and see the present values (Priority: P2)

**Goal**: the visible rows show the device within seconds; nothing is written

**Independent Test**: connect to the simulated device, scroll and open rows; values equal the registers, only visible rows
were asked for, only function 03 was received

### Tests for User Story 2

- [X] T022 [P] [US2] Tests in `Tests/Workspaces/DeviceWorkerTests.cs`: order of requests after scrolling and opening, a row that left the view is not read, at most four rows for each step, scale and visibility read with the row, each row once, "read again", silent and refusing devices, joint requests ignored, commands before rows, first value within 1 s and 30 rows within 5 s of virtual time (FR-016, FR-017, SC-002, research R-4, R-5); one operation at a time
- [X] T023 [P] [US2] Tests in `Tests/Workspaces/ConnectionTests.cs`: every transition of "States of the connection" in [data-model.md](data-model.md); old values after a loss; another device after "connect again"; differences from the description and the file; another file while online with the same bytes, another revision and another device type; disconnecting during every operation; a saved adapter without serial number; timeout and repetitions passed on; no write request ever (FR-014, FR-018, FR-019, FR-021, SC-003). In `Tests/Workspaces/ComparisonTests.cs`: every row of "Comparison result of a row" in [data-model.md](data-model.md), and agreement with `VersionComparer`
- [X] T024 [P] [US2] Tests in `Tests/Workspaces/DescriptionCatalogTests.cs`: shipped, folder and single file; no description at all; damaged descriptions listed with problems; the shipped list equals `devices/*.yaml` known to git, without subfolders (FR-015, research R-11)
- [X] T025 [P] [US2] Tests in `AppTests/OnlineTests.cs`: values appear while reading; the window reacts within 0.2 s while the simulated device is silent; both values side by side with marked differences (FR-013, FR-041, SC-009)

### Implementation for User Story 2

- [X] T026 [US2] Implement `Core/Workspaces/OnlineValues.cs` per [data-model.md](data-model.md) `OnlineValues.isOld`, and the comparison of the two values of a row in `Core/Workspaces/Comparison.cs` per [data-model.md](data-model.md) `RowValue.result`, used by `Core/Workspaces/RowValues.cs`
- [X] T027 [US2] Implement `Core/Workspaces/DeviceWorker.cs`: `Connect` with one attempt or a search, `Disconnect`, `SetVisible`, `RunNext`, the thread around it, handing over of results, exceptions of the thread, one operation at a time per [data-model.md](data-model.md) `Operation.kind` and `Operation.cancellation` (research R-4, R-6, R-13) (depends on T008, T026)
- [X] T028 [P] [US2] Implement `Core/Workspaces/DescriptionCatalog.cs` and embed `devices/*.yaml` without subfolders in `App/Configurator.App.csproj`
- [X] T029 [US2] Add the connection, its binding to the bytes of the description (FR-021, research R-16), the online mode and the display "File and device" to `Core/Workspaces/Workspace.cs`, with the commands of this story in `CanDo` (depends on T027)
- [X] T030 [P] [US2] Implement `App/Forms/ConnectionDialog.cs` (saved, entered with timeout and repetitions, search with attempt and cancellation; the last connection comes from the settings; saved settings filled in when the adapter is not recognised; ports plugged in and out while the dialog is open) and `App/Forms/ChooseDescriptionDialog.cs`, also when there is no description, with tests in `AppTests/ConnectionDialogTests.cs` (FR-014, FR-015)
- [X] T031 [P] [US2] Implement `App/Forms/DeviceFoundDialog.cs`, `App/Forms/OtherDescriptionDialog.cs` and `App/Forms/FramesWindow.cs` with copying as text (FR-018, FR-020)
- [X] T032 [US2] Connect the main window: visible rows reported to the worker after scrolling, opening, searching and resizing; second value column; state of the connection; loss and "connect again"; closing the program during reading, in `App/Forms/MainForm.cs` and `App/Controls/ParameterGrid.cs` (depends on T029, T030, T031)

**Checkpoint**: first trial with a real converter is possible, reading only. The user connects it and names the port.

---

## Phase 5: User Story 3 - Load from the device to the PC (Priority: P3)

**Goal**: a backup in a new or an open file

**Independent Test**: load from the simulated device into a new and an existing file; the version equals the registers

### Tests for User Story 3

- [X] T033 [P] [US3] Tests of `ReplaceLast` in `Tests/Archives/ReplaceLastTests.cs`: next number, other versions unchanged byte for byte, archive with one version, changed meanwhile by another program, interrupted at every step, the result opens as an ordinary archive (FR-003, SC-007, research R-7)
- [X] T034 [P] [US3] Tests in `Tests/Workspaces/LoadFromDeviceTests.cs`: acceptance scenarios 1 to 5 of story 3; every row of "Saving" in [data-model.md](data-model.md) that concerns loaded values; secrets only with consent, and named when updating loses them; a failed save keeps the values; a question before every way of losing loaded values; visible rows continue afterwards (FR-004, FR-006, FR-022 to FR-025)

### Implementation for User Story 3

- [X] T035 [US3] Add `ReplaceLast`, `DescriptionBytes` and the new `SaveFailure` to `Core/Archives/ParameterArchive.cs` and `Core/Archives/ArchiveSaveException.cs`, its texts to `Core/Resources/Device*.resx`, and update `specs/001-device-file-format/contracts/archive.md`
- [X] T036 [US3] Add `ReadAll` with progress and cancellation to `Core/Workspaces/DeviceWorker.cs`, and loading, `Save` with its three targets outside the thread of the window, and `PendingLoss` with the kind LoadedValues per "Leaving a state" in [data-model.md](data-model.md), to `Core/Workspaces/Workspace.cs` (depends on T035)
- [X] T037 [P] [US3] Implement `App/Forms/SaveDialog.cs`, `App/Forms/UpdateLastDialog.cs`, `App/Forms/UnsavedDialog.cs` and `App/Forms/IncompleteReadingDialog.cs` with the preselected buttons of [contracts/screens.md](contracts/screens.md); test in `AppTests/SaveDialogTests.cs` that "new version" and "Cancel" are preselected and that the warning names what is lost (FR-004); the flows of the window are tested in `AppTests/BackupTests.cs`
- [X] T038 [US3] Connect the main window: choice of the file before reading, progress, cancellation, saving, the question about unsaved values, in `App/Forms/MainForm.cs` (depends on T036, T037)

**Checkpoint**: the program makes backups; it still cannot write to a device.

---

## Phase 6: User Story 4 - Compare (Priority: P4)

**Goal**: differences between versions, files and the device

**Independent Test**: known differences in each of the three combinations; exactly these are shown

### Tests for User Story 4

- [X] T039 [US4] Tests in `Tests/Workspaces/CompareSourcesTests.cs`, beside the rows in `ComparisonTests.cs`: whole sources: closed rows show their number of differences; "only differences" with the number of rows not comparable; next and previous; other device type refused; second file unchanged; with the device all items are read, visible ones first (FR-026 to FR-030, SC-005)

### Implementation for User Story 4

- [X] T040 [US4] Extend the comparison of T026 to whole sources and the number of differences in `Core/Workspaces/Comparison.cs` per [data-model.md](data-model.md) `Source`, and use it in `Core/Workspaces/RowValues.cs` and `Core/Workspaces/RowTree.cs`
- [X] T041 [US4] Add `SetNeeded` with progress to `Core/Workspaces/DeviceWorker.cs`, and the choice of both sources to `Core/Workspaces/Workspace.cs` (depends on T040)
- [X] T042 [US4] Implement `App/Forms/CompareDialog.cs` and connect comparison, "only differences", next and previous in `App/Forms/MainForm.cs`; test in `AppTests/CompareTests.cs` that both columns name their source (depends on T041)

**Checkpoint**: everything that only reads is complete.

---

## Phase 7: User Story 5 - Load from the PC to the device (Priority: P5)

**Goal**: a version is written after the list was shown and confirmed

**Independent Test**: load into a simulated device that accepts, refuses or stops answering; the report equals its registers

### Tests for User Story 5

- [X] T043 [P] [US5] Tests in `Tests/Workspaces/LoadIntoDeviceTests.cs`: not available without file or connection, with the missing step; nothing written before the confirmation; every needed decision left out in turn; including a marked item makes a new plan without any request to the device, equal to that of `PlanRestore`; the copy declined, and the copy that cannot be saved; the loaded version stays chosen; cancellation and loss give a report; the table is read again after writing; `Reconnection.Now` and `Later` (acceptance scenarios 1 to 5, FR-031 to FR-035, SC-006)
- [X] T044 [P] [US5] Tests in `AppTests/WriteDialogTests.cs`: "Write" is disabled until every decision is made; "Cancel" is preselected; everything of the plan is shown: device, version, changes, exclusions with reasons, steps; no decision is made in advance, and declining the copy is not ticked; secret values are masked; passwords are masked and not kept; Enter and Esc write nothing (FR-032, FR-033)

### Implementation for User Story 5

- [X] T045 [US5] Add `ChangePlanner.WithIncluded` to `Core/Communication/ChangePlanner.cs` (research R-15), `PlanRestore` and `Execute` to `Core/Workspaces/DeviceWorker.cs`, which takes only a `Confirmation`, and the state of the operation with its report to `Core/Workspaces/Workspace.cs`, one at a time per [data-model.md](data-model.md) `Operation.kind` and `Operation.report`
- [X] T046 [P] [US5] Implement `App/Forms/WritePlanDialog.cs` (changes, exclusions with boxes, steps, decisions, declining the copy, passwords)
- [X] T047 [P] [US5] Implement `App/Forms/WriteReportDialog.cs` with copying as text (FR-035), and with the cause when the copy could not be saved
- [X] T048 [US5] Connect the main window: progress, cancellation, report; closing during writing waits for the present request and shows the report first, in `App/Forms/MainForm.cs` (FR-034, research R-13) (depends on T045, T046, T047)

**Checkpoint**: backup and restore work completely with the simulated device.

---

## Phase 8: User Story 6 - Change single values (Priority: P6)

**Goal**: values are edited offline in memory, online in the device after a confirmation

**Independent Test**: change values offline and check the file after each way of saving; change values of the simulated
device and check its registers and the file

### Tests for User Story 6

- [X] T049 [P] [US6] Tests in `Tests/Workspaces/ValueInputTests.cs`: comma and point give the same value under several regional settings, two separators and separators of thousands refused, sign, options, special values, texts, limits and steps with the nearest values, never rounded (FR-040, research R-10)
- [X] T050 [P] [US6] Tests in `Tests/Workspaces/OfflineEditTests.cs`: file unchanged before saving, undo of one and all, an edit back to the old value is none, scale and limits of other rows follow, origin "manual", every row of "Saving" in [data-model.md](data-model.md) that concerns edits, edits kept when going online, a question before every way of losing them (FR-003, FR-004, FR-006, FR-036)
- [X] T051 [P] [US6] Tests in `Tests/Workspaces/OnlineEditTests.cs`: no write request without a confirmation, one confirmation for each entry, value read back, refusal and decline show the value of the device, dependent rows read again, file unchanged, question on every way of leaving, incomplete version after a loss, a secret value masked (FR-017, FR-037 to FR-039, SC-006, SC-008)
- [X] T052 [P] [US6] Tests in `AppTests/EditingTests.cs`: first entry in a row with options and in one without, read-only rows, secret rows that are masked while they are entered, an invalid entry keeps the editor open with the reason, Esc restores (research R-2)

### Implementation for User Story 6

- [X] T053 [P] [US6] Implement `Core/Workspaces/ValueInput.cs`
- [X] T054 [P] [US6] Implement `Core/Workspaces/OfflineEdits.cs` per [data-model.md](data-model.md) `OfflineEdits`
- [X] T055 [US6] Add `SetValue`, undo, saving of edits, "Save as" and the kind OfflineEdits of `PendingLoss` to `Core/Workspaces/Workspace.cs`; loading into the device requires saved edits (FR-031) (depends on T053, T054)
- [X] T056 [US6] Add `PlanChange` to `Core/Workspaces/DeviceWorker.cs`, and the list of values changed in the device to `Core/Workspaces/OnlineValues.cs` per [data-model.md](data-model.md) `OnlineValues.items changed in the device` (depends on T055), with the kind ChangedInDevice of `PendingLoss` in `Core/Workspaces/Workspace.cs`
- [X] T057 [US6] Implement editing in `App/Controls/ValueCell.cs`, `App/Controls/OptionEditor.cs` and `App/Controls/ParameterGrid.cs` (research R-2) (depends on T055)
- [X] T058 [P] [US6] Implement `App/Forms/ChangeValueDialog.cs` (marks of the parameter, masked secrets) and `App/Forms/GoingOfflineDialog.cs` with the preselected buttons of [contracts/screens.md](contracts/screens.md)
- [X] T059 [US6] Connect the main window: editing offline and online, save, save as, undo, all questions when leaving, in `App/Forms/MainForm.cs` (depends on T056, T057, T058)

**Checkpoint**: all six stories work with the simulated device.

---

## Phase 9: Polish & Cross-Cutting Concerns

- [X] T060 [P] Compare the commands, keys and dialogs of the program with [contracts/screens.md](contracts/screens.md) and reach every function by the keyboard, with a test in `AppTests/CommandTests.cs` for availability and tooltips (FR-010, FR-031, FR-041)
- [X] T061 [P] Compare [contracts/workspace-api.md](contracts/workspace-api.md) and `specs/001-device-file-format/contracts/core-api.md` with the public members, and update `README.md`: how to start the program, pictures, what has not been checked
- [X] T062 [P] Test in `AppTests/ReferenceTests.cs` that the executable uses no internal members and no registry, network or other forbidden classes, and that its size is under 5 MB (Principles I and IV)
- [X] T063 Break the rules for writing, saving and asking in a temporary copy of `Core/Workspaces/` and `App/Forms/` and confirm that a test fails for each row of "Where the rules are tested" in [data-model.md](data-model.md)
- [X] T064 Run the automatic scenarios of [quickstart.md](quickstart.md) as 32-bit and 64-bit processes; confirm that `git status` and the embedded files show nothing of `devices/GMTCNT/`
- [X] T065 Review the write paths with the Principle I checklist of `.specify/memory/constitution.md` and record the result in `specs/003-user-interface/checklists/safety.md`
- [ ] T066 With the user: carry out "By hand, before the first release" of [quickstart.md](quickstart.md) on Windows 7 SP1, 8.1, 10 and 11 and on a real converter, and record the results there; measure SC-004 on the way (SC-004, SC-011, SC-012)

---

Phases 10 to 12 are the second part of [plan.md](plan.md): the new search and the new connection dialog. They replace parts of T023,
T027, T030 and T032. Phases 13 to 16 are the third part: diagnostic values, the modes of a comparison and the colours of rows. T066 stays the last task before a release.

---

## Phase 10: User Story 2, second part - Search for several devices (Priority: P2)

**Goal**: the library finds every device of the chosen description, in the new order, and tells which one is known already

**Independent Test**: search on two simulated lines, one with three devices; all are reported at once with their kind, the order of
the requests is that of research R-17, and nothing is written

The old search and dialog keep working until T080. The tests are written before the classes they use, so the solution builds again
after T075, and in phase 11 after T080.

### Tests

- [X] T067 [P] [US2] Make a simulated line with several devices of different addresses, speeds and frames in `Tests/Communication/SimulatedLine.cs`, over the present simulated device, with ports that are missing, in use or removed, and usable in `AppTests/`
- [X] T068 [P] [US2] Tests of the order in `Tests/Interfaces/SearchPlanTests.cs`, as a list without port and clock: the three rounds; speeds downwards, frames as listed, addresses upwards; only the remaining addresses after an answer in each round; no settings twice, also if the saved ones are the factory ones; ports that have answered first; each given value alone and all together, also outside the description, instead of a saved one and of a factory one; the largest number of attempts left after each answer (FR-014, FR-015a, research R-17)
- [X] T069 [P] [US2] Tests in `Tests/Communication/SearchTests.cs`: all devices of T067 are reported once and at once, before the search goes on; each of the four kinds and the rule for the previous session with every line of research R-19; a refusal counts as a device; the item that is read, never a secret one, and `NotSearchable`; repetitions only for saved settings, factory settings and identity; stopping at every attempt keeps the devices; a port in use or removed; the port is released after every end; factory settings on one port within 5 s of virtual time (SC-007 of feature 002); only function 03 (FR-015a to FR-015c, SC-003, research R-18, R-19)
- [X] T070 [P] [US2] Tests in `Tests/Workspaces/SearchTests.cs`: a search from Offline and from Lost leaves the state, the values and the rows as they are; one operation at a time; `Cancel`; the list stays after a failed connection and is emptied by another search and by another description; connecting to a found device; `IsIdentified`; a restore to a device that is not identified still needs the confirmation of the model; the previous session comes from the file, the last successful connection or the settings file, in this order, also after a failed attempt and after opening the file of another device (FR-015b, FR-015c, research R-19, R-20). In `Tests/Workspaces/ProgramSettingsTests.cs`: the last device is kept, and ignored for another description or if it is damaged

### Implementation

- [X] T071 [US2] Implement `Core/Workspaces/SearchRequest.cs` with `SearchRequest`, `FoundDevice` and `SearchResult` per [data-model.md](data-model.md) `SearchRequest.speed`, `SearchRequest.frame`, `SearchRequest.address`, `SearchRequest.adapters`, `SearchRequest.timeout`, `SearchRequest.repetitions`, `FoundDevice.attempt`, `FoundDevice.kind` and `SearchResult.end`
- [X] T072 [US2] Implement the order as an internal class in `Core/Interfaces/SearchPlan.cs`, beside the old `GetAttempts` that the old search needs until T080, and `FindSaved` in `Core/Interfaces/ConnectionPlanner.cs` (research R-17) (depends on T068, T071)
- [X] T073 [US2] Let `Core/Communication/DeviceSession.cs` identify a device on a port that stays open for others, and implement the new `Find` with the kinds and the choice of the item in `Core/Communication/DeviceFinder.cs` (research R-18, R-19) (depends on T067, T069, T072)
- [X] T074 [P] [US2] Add the last device to `Core/Workspaces/ProgramSettings.cs` per [data-model.md](data-model.md) `ProgramSettings.last device`
- [X] T075 [US2] Add `Search`, `FoundDevices`, `IsIdentified`, the operation `Searching` and the previous session in `GetProposal` to `Core/Workspaces/Workspace.cs`, `Core/Workspaces/DeviceWorker.cs` and `Core/Workspaces/ConnectionRequest.cs` per [contracts/workspace-api.md](contracts/workspace-api.md) (depends on T070, T073, T074)

**Checkpoint**: the new search works in the tests; the program still has the old dialog.

---

## Phase 11: User Story 2, second part - The connection dialog (Priority: P2)

**Goal**: the dialog of the user's drawing: a list of devices with pictures, the settings of the search, "Scan", "Connect", "Close"

**Independent Test**: with the simulated lines: open (no request), scan, choose the marked device, connect; the visible rows show its
values

### Tests

- [X] T076 [P] [US2] Rewrite `AppTests/ConnectionDialogTests.cs` for every rule of "Connecting" in [contracts/screens.md](contracts/screens.md): nothing is sent before "Scan"; "Any" preselected; each value given; "Connect" only with a chosen device, also while searching; "Stop", "Close" and Esc wait for the port; groups and texts of the four kinds; warning of a device that is not identified; ports plugged in and out; several interfaces; nothing found, no port, nothing to read (FR-014 to FR-015c)
- [X] T077 [P] [US2] Tests in `AppTests/OnlineTests.cs`: the whole way from "Connect" to the values with the simulated lines; the dialog comes again with its list after a failure; "not identified" in the source line until disconnecting; the settings file remembers the device; the window reacts within 0.2 s while searching a silent line (FR-015c, FR-041, FR-043, SC-009)

### Implementation

- [X] T078 [P] [US2] Implement the list with pictures drawn in code, groups and accessible names in `App/Controls/DeviceList.cs`: device, heart, question mark, crossed circle, sharp at 100% and 200% (research R-21)
- [X] T079 [US2] Rewrite `App/Forms/ConnectionDialog.cs` over `Workspace`, with the settings, progress, longest remaining time and hints, and the texts in `App/Resources/App*.resx` without those no longer used; adapt `App/Forms/IDialogs.cs`, `AppTests/AppFixtures.cs` and `AppTests/LayoutTests.cs`, with devices of all four kinds in the list (depends on T075, T076, T078)
- [X] T080 [US2] Use the new dialog in `App/Forms/MainForm.cs`, show "not identified" in the source line, and remember the device; then remove the old search: `ConnectionRequest.Search`, the old `Find` and `FindResult`, `SearchPlan.GetAttempts`, `ConnectionPlanner.GetCandidates`, `IInterfaceType.GetSearchAttempts` and `Identification.IsSearchable` in `Core/`, and move what their tests in `Tests/Communication/DeviceFinderTests.cs`, `Tests/Interfaces/ConnectionPlannerTests.cs`, `Tests/Interfaces/ModbusInterfaceTests.cs`, `Tests/Archives/RobustnessTests.cs` and `Tests/Workspaces/ConnectionTests.cs` still have to check to the new ones (depends on T077, T079)

**Checkpoint**: the user can judge the dialog, without a device or with their own one.

---

## Phase 12: Polish of the second part

- [X] T081 [P] Change the documents of features 001 and 002 as listed in "Consequences for Features 001 and 002" of [plan.md](plan.md), and update `README.md` and `devices/README.md` where they describe the search or `identification`
- [X] T082 [P] Compare [contracts/screens.md](contracts/screens.md) and [contracts/workspace-api.md](contracts/workspace-api.md) with the program, and check commands and keys in `AppTests/CommandTests.cs`
- [X] T083 Break the rules of FR-014 to FR-015c in a temporary copy of `Core/` and `App/` and confirm that a test fails for each; record the result in [data-model.md](data-model.md)
- [X] T084 Review the search with Principle I (only reads, right device, model still confirmed) and add the result to `specs/003-user-interface/checklists/safety.md`
- [X] T085 Run the automatic scenarios of [quickstart.md](quickstart.md) as 32-bit and 64-bit processes, record the result there, and confirm that `git status` and the embedded files show nothing private (depends on T080 to T084)

---

## Phase 13: User Story 3, third part - Save diagnostic values (Priority: P3)

**Goal**: a backup also holds the record of faults, counters and momentary readings, and nothing gets worse by it: neither the
settings of the backup, nor its completeness, nor the list before a restore

**Independent Test**: load from a simulated device with measured registers of which some are refused and some silent; all readable
values are in the file, the others have a reason, the version is complete, and a restore can be planned without writing any of them

The tasks of US5 and US6 belong to this phase, because the program must not have versions with measured values before they are
kept away from writing and from the list of exclusions.

### Tests

- [ ] T086 [P] [US3] Tests of the file in `Tests/Archives/VersionJsonTests.cs` (instead of `VolatileValuesAreNotSaved`), `Tests/Archives/RobustnessTests.cs` and `Tests/Archives/CompatibilityTests.cs`: measured values and the reasons of missing ones are written and read back; a secret one only with consent; a missing measured one leaves the version complete, a missing read-only one that is not measured does not; a file without measured values, `format-1.dpar` among them, stays complete and unchanged; the format number stays 1 (FR-022a, FR-025, research R-25)
- [ ] T087 [P] [US3] Tests of the reading in `Tests/Communication/DeviceReaderTests.cs` and `Tests/Communication/ReadingRobustnessTests.cs`, with more measured parameters than `drive.yaml` has: every readable value is saved; measured ones are asked last; refused and silent ones get their reason, and the reading ends as finished; in a block whose first register is silent the others are still read; the register asked again is never a secret one, and without one the device is lost; a device lost before, during and after the change to the measured values is noticed after three requests and the check; cancelling among them keeps everything else; three silent settings still mean a lost device; progress counts every item once (FR-022a, SC-010b, research R-24)
- [ ] T088 [P] [US5] Tests in `Tests/Communication/RestorePlanTests.cs`, `Tests/Communication/ChangePlannerTests.cs` and `Tests/Communication/RestoreRoundTripTests.cs`: a version with other measured values leads to no write request for them, also if the description allows writing them and if they are named in `include`; each that differs has the reason `Volatile`; the copy before a restore holds them; silent measured registers do not block the plan; a single change of a measured item is refused (FR-022a, SC-006, research R-24, R-26)
- [ ] T089 [P] [US6] Tests in `Tests/Workspaces/OfflineEditTests.cs`, `Tests/Workspaces/OnlineEditTests.cs` and `Tests/Workspaces/LoadFromDeviceTests.cs`: `EditObstacle.Diagnostic` offline and online; a version made by editing takes over the measured values and their reasons; a missing one is in `SaveOffer.MissingMeasured` and not in `Missing`; `KeepKnown` keeps those that were read; three silent measured rows in view do not end the connection (FR-022a, FR-016)
- [ ] T090 [P] [US5] Tests in `AppTests/WriteDialogTests.cs`: measured values stand last under a heading with their number, all others before it with their boxes as today; no such heading without them (research R-26). In `AppTests/BackupTests.cs`: a missing measured value alone leads to no question, but the dialog for saving gives the number; after a cancellation or loss among the measured values the question comes, with them at the end of the list. In `AppTests/OpenFileTests.cs`: the words for a diagnostic parameter in the details (FR-022a, FR-024)

### Implementation

- [ ] T091 [US3] Add `Item.IsDiagnostic` to `Core/Descriptions/Parameter.cs` per "Emphases of a row" in [data-model.md](data-model.md), and write measured items in `Core/Archives/VersionWriter.cs`; change `specs/001-device-file-format/contracts/values-json.md` in the same step, as the constitution requires (depends on T086)
- [ ] T092 [US3] Keep the last register that answered and is not secret in `Core/Communication/DeviceSession.cs`, and ask it in `Core/Communication/ItemReading.cs` before silent measured items end the reading or the rest of a silent block is given up, per "Reading from the device" in [data-model.md](data-model.md) (depends on T087)
- [ ] T093 [US3] Read and keep all items in `Core/Communication/DeviceReader.cs`, measured ones in a second step, also for `KeepKnown`, and add `MissingMeasured` to `Core/Workspaces/Saving.cs` (depends on T089, T091, T092)
- [ ] T094 [US5] Read them in the same way for the copy in `Core/Communication/ChangePlanner.cs`, and exclude measured items from `PlanChanges` (depends on T088, T093)
- [ ] T095 [US6] Add `EditObstacle.Diagnostic` to `Core/Workspaces/Workspace.cs` with its text in `App/Resources/App*.resx`; `NotInFile` stays for write-only parameters (depends on T089)
- [ ] T096 [US5] Show measured values under a heading of their own in `App/Controls/PlanGrid.cs`, with the text in `App/Resources/App*.resx`, and add them to the dialog in `AppTests/LayoutTests.cs` (depends on T090, T094)
- [ ] T097 [US3] Say in the details of every diagnostic parameter that it is one, as it was when the device was read, in `App/Controls/RowText.cs`, instead of the text "not part of a backup" in `App/Resources/App*.resx` (FR-022a) (depends on T090, T091)
- [ ] T117 [US3] Tell the number of missing measured values in `App/Forms/SaveDialog.cs`, and ask before saving in `App/Forms/MainForm.cs` also when the reading did not finish, per "Loading from the device" in [contracts/screens.md](contracts/screens.md), with the texts in `App/Resources/App*.resx` and the new line in `AppTests/LayoutTests.cs` (FR-022a, FR-024) (depends on T090, T093)

**Checkpoint**: loading from the device saves the record of faults; comparisons still leave measured values out.

---

## Phase 14: User Story 4, third part - Two modes of a comparison (Priority: P4)

**Goal**: a comparison shows the settings that differ, and on request everything

**Independent Test**: two versions that differ in one setting and two diagnostic values: 1 difference with "settings", 3 with "everything",
and back again without choosing the sources anew

### Tests

- [ ] T098 [P] [US4] Tests in `Tests/Archives/VersionComparerTests.cs` and `Tests/Workspaces/ComparisonTests.cs`: both modes with every kind of diagnostic item (read-only, measured, both, secret) and every result; an item that the description does not have counts as a setting; the row and `VersionComparer` agree in each mode (FR-027, FR-027a, FR-029, SC-010b)
- [ ] T099 [P] [US4] Tests in `Tests/Workspaces/CompareSourcesTests.cs`: every new comparison begins with "settings"; the mode changes while versions, two files or the device are shown, without changing the sources, what is opened and "only differences"; numbers, "only differences" and next and previous follow the mode; from the device only what the mode compares is read, with progress, and what is known is not asked again; file and device side by side always follow "settings"; the mode stays after a loss and after saving (FR-013, FR-027a, FR-030)
- [ ] T100 [P] [US4] Tests in `AppTests/CompareTests.cs`: the list "Show" with and without a comparison, the menu item with its tick, the mode in the source line, and the words "not compared" in the details; all by the keyboard too (FR-010, FR-027a, research R-27)

### Implementation

- [ ] T101 [US4] Implement the modes per [data-model.md](data-model.md) `ComparisonMode` in `Core/Archives/VersionComparer.cs` and `Core/Workspaces/Comparison.cs`, and adapt all callers in `Core/` and `Tests/` (depends on T091, T098)
- [ ] T102 [US4] Add `ComparisonMode`, `SetComparisonMode` and the command for it to `Core/Workspaces/Workspace.cs`, with `CanDo` and what has to be read, and hand the mode to `Core/Workspaces/RowValues.cs`, per [contracts/workspace-api.md](contracts/workspace-api.md) (depends on T099, T101)
- [ ] T103 [US4] Offer the mode in `App/Forms/MainForm.cs`: list "Show", menu "View", source line; the words in `App/Controls/RowText.cs`; texts in `App/Resources/App*.resx`; check the width of the list in `AppTests/LayoutTests.cs` and the command in `AppTests/CommandTests.cs` (depends on T100, T102)

**Checkpoint**: the record of faults of two backups can be compared.

---

## Phase 15: User Stories 1 and 2, third part - Colours of rows (Priority: P1)

**Goal**: the table shows at a glance what differs from the file, what is not the default value, and what can be written

**Independent Test**: open a file with every combination of access and default value, then connect to a simulated device with other
values; colours, weight and the words in the details are those of the table "Emphases of a row", and the device gets the same requests
as without a file

It comes after phase 14, although its stories have a higher priority, because the background follows the rules of the mode "settings".

### Tests

- [ ] T104 [P] [US1] Tests in `Tests/Workspaces/RowValuesTests.cs`: default values of every kind (number with a fixed scale, with one from another parameter, unknown scale, option, special value, `bool`, bits, text, none); each of two values for itself; entries not saved yet and invalid ones; an old value; never for waiting, unread, diagnostic and secret values; the access of every kind of row (FR-009a, FR-009c, research R-23)
- [ ] T105 [P] [US2] Tests in `Tests/Workspaces/OnlineEditTests.cs` and `Tests/Workspaces/ComparisonTests.cs`: `IsDifferent` and `FileValue` with one value, side by side and in a comparison in both modes, for every line of "Comparison result of a row"; with changes of the file not saved yet; no file; after a loss, connecting again, reading again and writing one value; never for diagnostic values outside "everything"; a secret one is only masked; the requests are the same as without a file (FR-009b, SC-010a)
- [ ] T106 [P] [US1] Tests in `AppTests/ParameterGridTests.cs`: every combination of the emphases, also chosen and in the editor, has a contrast of at least 4.5 to 1, calculated in the test; high contrast and other colours of windows give only colours of the theme, and bold stays; a change of the theme takes effect at once; every emphasis is named in the details; headings and signs are as before; scrolling 2,000 rows stays under 0.1 s (FR-009a, FR-009d, SC-001, SC-010a, research R-22)

### Implementation

- [ ] T107 [US1] Implement [data-model.md](data-model.md) `RowValue.isNotDefault` in `Core/Workspaces/RowValues.cs`, with the conversion of research R-23, and [data-model.md](data-model.md) `Row.access` in `Core/Workspaces/RowTree.cs` (depends on T104)
- [ ] T108 [US2] Implement [data-model.md](data-model.md) `RowValue.isDifferent` and `RowValue.value of the file` in `Core/Workspaces/RowValues.cs`, and give it the version of the file while a connection is shown in `Core/Workspaces/Workspace.cs` (depends on T102, T105, T107)
- [ ] T109 [P] [US1] Implement the colours and the decision about the theme in `App/Controls/RowColors.cs`, the only place that names them (research R-22)
- [ ] T110 [US1] Use them while drawing in `App/Controls/ParameterGrid.cs` and `App/Controls/TreeCell.cs`, for the chosen row, the editor and the headings too (depends on T106, T108, T109)
- [ ] T111 [US1] Name every emphasis in the details in `App/Controls/RowText.cs`, with the value of the file, and the texts in `App/Resources/App*.resx` (depends on T106, T108)

**Checkpoint**: the user can judge the colours with their own file and device; nothing is written for this.

---

## Phase 16: Polish of the third part

- [ ] T112 [P] Change the documents of features 001 and 002 as listed under "Because of the third part" in [plan.md](plan.md), except `values-json.md`, which T091 has changed, and update `README.md` and `devices/README.md` where they describe measured values
- [ ] T113 [P] Compare [contracts/screens.md](contracts/screens.md) and [contracts/workspace-api.md](contracts/workspace-api.md) with the program
- [ ] T114 Break the rules of FR-009a to FR-009d, FR-022a and FR-027a in a temporary copy of `Core/` and `App/` and confirm that a test fails for each; record the result in [data-model.md](data-model.md)
- [ ] T115 Review the third part with Principle I (diagnostic values are never written, no exclusion is overlooked, a lost device is still noticed before a write) and add the result to `specs/003-user-interface/checklists/safety.md`
- [ ] T116 Run the automatic scenarios of [quickstart.md](quickstart.md) as 32-bit and 64-bit processes, record the result there, and confirm that `git status` and the embedded files show nothing private (depends on T096, T097, T117, T103, T110 to T115)

---

## Dependencies & Execution Order

```text
Setup ─> Foundational ─> US1 ─> US2 ─> US3 ─┬─> US4 ─┐
                                            ├─> US5 ─┼─> Polish
                                            └─> US6 ─┘
Polish ─> Phase 10 (search) ─> Phase 11 (dialog) ─> Phase 12
Phase 12 ─> Phase 13 (saving) ─> Phase 14 (modes) ─> Phase 15 (colours) ─> Phase 16 ─> T066 (release)
```

- US3 needs the connection of US2. US4 needs the online values of US2, for its two offline comparisons only US1.
- US5 and US6 need US3, because saving and its dialogs are made there. The offline half of US6 (T049, T050, T053 to
  T055) needs only US1 and T035 to T038. The order in the list is the recommended one: first everything that only reads.
- Phases 10 to 12 change only US2; the other stories use its connection and must pass their tests unchanged.
- Phases 13 to 15 are in the order of what they need, not of the priority of their stories: the modes need values to compare, and
  the background needs the mode "settings". Each can be used and committed alone.
- T066 needs the user, other computers and a real device, and ends the feature before a release, not before a merge.

Tasks that share files are not parallel: `MainForm.cs` (T014, T019, T032, T038, T042, T048, T059, T080, T103, T117), `Workspace.cs` (T018,
T029, T036, T041, T045, T055, T056, T075, T095, T102, T108), `DeviceWorker.cs` (T027, T036, T041, T045, T056), `ParameterGrid.cs` (T013, T032, T057, T110),
`RowTree.cs` and `RowValues.cs` (T009, T010, T026, T040, T102, T107, T108), `Comparison.cs` and `ComparisonTests.cs` (T023, T026, T039, T040, T098, T101, T105), `RowText.cs` (T097, T103, T111), `App*.resx` (every task with texts), `LayoutTests.cs` (every dialog).

## Parallel Examples

- **Setup and Foundational**: T004 beside T001 to T003; T005, T006, T007 together; then T008, T011
- **US1**: T016, T017 together; T020 beside T018
- **US2**: T022, T023, T024, T025 together; T028, T030, T031 beside T026 and T027
- **US3**: T033, T034 together; T037 beside T035 and T036
- **US4**: T039 first; the rest in order
- **US5**: T043, T044 together; T046, T047 beside T045
- **US6**: T049, T050, T051, T052 together; T053, T054, T058 together

- **Phase 10**: T067, T068, T069, T070 together; T074 beside T071 to T073
- **Phase 11**: T076, T077, T078 together
- **Phase 12**: T081, T082 together
- **Phase 13**: T086 to T090 together; T095 beside T091 to T094
- **Phase 14**: T098, T099, T100 together; the rest in order
- **Phase 15**: T104, T105, T106 together; T109 beside T107 and T108
- **Phase 16**: T112, T113 together

## Implementation Strategy

1. **MVP**: phases 1 to 3: a viewer for parameter files. The user can judge the table before more is built on it.
2. **US2**: reading a device. A trial on the real converter after this phase finds errors of the exchange before
   anything can be written.
3. **US3**, **US4**: backup and comparison; still no write.
4. **US5**, **US6**: writing, each with its safety tests.
5. **Second part**: phase 10 without any visible change, then phase 11, after which the user judges the dialog. A trial search on the
   real converter only reads, and only on the port that the user names.
6. **Third part**: phase 13 is worth using at once, because a backup without the record of faults cannot be completed later. Then
   phase 14, and phase 15, after which the user judges the colours.
7. After each phase: all tests pass, the new windows are in `LayoutTests.cs`, then a commit when the user asks for it.
