# Implementation Plan: User Interface

**Branch**: `003-user-interface` | **Date**: 2026-12-28 | **Spec**: [spec.md](./spec.md)

## Summary

The program gets its window: one executable with Windows Forms. The table is the standard grid in virtual mode with an
own first column that draws the tree. Everything that decides something (rows, modes, order of reading, availability of
commands, unsaved values) is a new part of the core library, `Workspaces`, without any reference to a window, so it is
tested with the simulated device of feature 002. The window only shows this state and passes on commands. The library
of features 001 and 002 gets small additions; its rules for writing stay as they are.

**Second part (2026-12-28)**: everything above is implemented (T001 to T065). After the clarification of the connection
dialog, the search and this dialog are built again: the search lists every device found instead of stopping at the first
one, and the user connects to a device of this list (FR-014, FR-015a to FR-015c; research R-17 to R-21). Nothing in the way
to a write changes.

**Third part (2026-12-29)**: the second part is implemented too (T067 to T085). Rows get colours for three properties: different
from the file, different from the default value, access (FR-009a to FR-009d). Diagnostic values are read and saved
as a snapshot, and a comparison has the modes "settings" and "everything" (FR-022a, FR-027a; research R-22 to R-27). What a row
shows is decided in the library; the window only has the colours. Nothing new can be written; measured values, which could be
changed singly until now, cannot be any more.

## Technical Context

**Language/Version**: C# 7.3, .NET Framework 4.8 (`net48`)

**Primary Dependencies**: Windows Forms (part of .NET Framework); no new package. YamlDotNet 18.1.2 as before

**Storage**: `*.dpar` archives; optional `Configurator.ini` next to the executable

**Testing**: xUnit, `net48`; the logic with the simulated device in `Configurator.Core.Tests`, the windows in the new
`Configurator.App.Tests`

**Target Platform**: Windows 7 SP1, 8.1, 10, 11 (x86 and x64)

**Project Type**: portable desktop application

**Performance Goals**: 2,000 parameters and 50 versions shown within 3 s; scrolling under 0.1 s; first value of the
device within 1 s, a screen of 30 rows within 5 s; reaction of the window within 0.2 s during every operation

**Constraints**: one file under 5 MB without installation, administrator rights, registry or network; no write without
a confirmation; six languages without cut texts at 100% and 200%

**Scale/Scope**: 54 functional requirements; one main window and about fifteen dialogs; up to 20,000 items; one file, one
second file for comparison and one device at a time

## Constitution Check

*GATE: passed before Phase 0; re-checked after Phase 1, and again on 2026-12-29 for the third part.*

| Principle | Before | After design |
|-----------|--------|--------------|
| I. Equipment Safety First | Pass: every entry in the device keeps its confirmation (FR-037). The search only reads; opening the dialog sends nothing (FR-015b) | Pass: a device that is "not identified" is `Unknown` for the planner as before, so the user has to confirm the model before a write; the executable has no access to internal members of the library, so the only way to a write is `ChangePlan.Confirm` and `ChangeExecutor`; the visible rows are read through a class that cannot write |
| II. Faithful, Versioned Archives | Pass: "update the last version" is a confirmed deletion together with a new version (FR-003, FR-004) | Pass: one atomic save; the new version gets the next number, so a number never means two contents ([workspace-api.md](contracts/workspace-api.md)) |
| III. Universal by Description | Pass | Pass: rows, editors and checks come from the description; no device is named in code |
| IV. Portable & Compact | Pass | Pass: libraries embedded in the executable, 0.66 MB in a trial (R-3); only an optional settings file is written |
| V. Windows 7 – 11 | Pass | Pass: only .NET Framework 4.8 controls; the trial ran on Windows 11 only, the others belong to the release checklist |
| VI. English-First, Localized UI | Pass | Pass: new text family `App` in six languages; tests for missing keys and cut texts (R-9) |
| VII. Test-Verified | Pass | Pass: logic without a window; the hardware checklist is part of [quickstart.md](quickstart.md) and is due before the first release |
| VIII. Simplicity | Pass: no continuous reading, no export, no editor for descriptions | Pass: the new search replaces the old one instead of standing beside it; no UI framework, no grid package, no command or plugin system |

For the third part:

| Principle | Result |
|-----------|--------|
| I. Equipment Safety First | Pass: diagnostic values are never written; the planner refuses measured ones for single changes too. They stand apart in the list before a restore, so that the exclusions that matter are not overlooked (R-26). A device that is silent to measured registers no longer counts as lost, but the decision needs an answer of the device, so a lost one is still noticed before a write (R-24) |
| II. Faithful, Versioned Archives | Pass: a version holds more than before, and what was not read is recorded with its reason. A missing measured value does not make it incomplete, as before, because it can never be restored; the row shows the reason. Any two versions can be compared completely with "everything". Existing versions are not touched |
| III. Universal by Description | Pass: access, write condition, default value and the mark `volatile` come from the description, whose format does not change |
| V. Windows 7 – 11 | Pass: colours do not depend on the version of Windows; the table was tried on Windows 11 only |
| VI. English-First, Localized UI | Pass: every emphasis has words in the details, in six languages |
| VIII. Simplicity | Pass: no settings for colours, no further control in the bar, no new format number |
| IV and VII | unchanged |

## Project Structure

### Documentation (this feature)

```text
specs/003-user-interface/
├── spec.md
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
├── checklists/                # requirements.md, safety.md
├── contracts/
│   ├── screens.md             # windows, commands, when they are available, questions
│   └── workspace-api.md       # library surface for the window, additions to features 001 and 002
└── tasks.md                   # created by /speckit-tasks
```

### Source Code (repository root)

```text
src/Configurator.Core/
├── Workspaces/                # new: logic of the program without a window
│   ├── Workspace.cs           # state: file, version, edits, mode, connection; availability of commands
│   ├── RowTree.cs             # groups, parameters and subparameters; opened, filtered, hidden rows
│   ├── RowValues.cs           # what a row shows: value, state, second value, comparison result
│   ├── OfflineEdits.cs        # values changed in memory
│   ├── ValueInput.cs          # entered text (comma or point) -> raw value
│   ├── OnlineValues.cs        # values read from the device, their age, what was changed there
│   ├── DeviceWorker.cs        # one thread for the device: commands first, then visible rows
│   ├── DescriptionCatalog.cs  # shipped descriptions and those in the folder
│   ├── ProgramSettings.cs     # Configurator.ini
│   └── (Comparison.cs: result of a row and of two sources)
├── Archives/ParameterArchive.cs       # + ReplaceLast, DescriptionBytes
├── Communication/ChangePlanner.cs     # + WithIncluded
├── Communication/ItemDependencies.cs  # + what a visibility condition needs
└── Resources/TextTables.cs            # + tables of another assembly
src/Configurator.App/          # new: Configurator.exe
├── Program.cs                 # embedded libraries, language, unexpected errors
├── app.manifest
├── Forms/                     # MainForm, dialogs
├── Controls/                  # ParameterGrid, tree cell, option editor
└── Resources/App*.resx        # six languages
tests/Configurator.Core.Tests/Workspaces/    # logic with SimulatedDevice
tests/Configurator.App.Tests/                # new: windows, languages, the single file
```

Changed by the second part:

```text
src/Configurator.Core/
├── Interfaces/
│   ├── SearchPlan.cs          # rewritten: which settings are tried next, depending on the answers
│   ├── ConnectionPlanner.cs   # only finds the adapter of the saved connection
│   └── InterfaceModel.cs, ModbusRtuInterface.cs, ModbusTcpInterface.cs   # without GetSearchAttempts
├── Descriptions/Rules.cs      # without IsSearchable
├── Communication/DeviceFinder.cs          # reports every device, keeps the port, gives no session
├── Communication/DeviceSession.cs         # identifies a device on a port that stays open
└── Workspaces/
    ├── SearchRequest.cs       # new: what is given and what is open; FoundDevice, SearchResult
    ├── ConnectionRequest.cs   # only Direct; ConnectionProposal with the previous session
    ├── Workspace.cs, DeviceWorker.cs      # + Search
    └── ProgramSettings.cs     # + identity of the last device
src/Configurator.App/
├── Forms/ConnectionDialog.cs  # rewritten
├── Forms/IDialogs.cs, MainForm.cs         # the dialog gets the workspace; the sign "not identified"
├── Controls/DeviceList.cs     # new: list with pictures and groups
└── Resources/App*.resx
```

Changed by the third part:

```text
src/Configurator.Core/
├── Descriptions/Parameter.cs              # Item.IsDiagnostic
├── Archives/
│   ├── VersionWriter.cs                   # writes measured values too
│   └── VersionComparer.cs                 # + ComparisonMode
├── Communication/
│   ├── DeviceReader.cs                    # measured values last
│   ├── ItemReading.cs, DeviceSession.cs   # a silent measured register is not a lost device
│   └── ChangePlanner.cs                   # reads them for the copy; refuses to change them
└── Workspaces/
    ├── Comparison.cs                      # the modes
    ├── RowValues.cs                       # emphases of a row, value of the file, details
    └── Workspace.cs                       # mode of the comparison, reason why no value can be entered
src/Configurator.App/
├── Controls/RowColors.cs                  # new: the only place with these colours
├── Controls/ParameterGrid.cs, TreeCell.cs, RowText.cs
├── Controls/PlanGrid.cs                   # measured values under a heading of their own
├── Forms/MainForm.cs                      # choice of the mode
└── Resources/App*.resx
```

**Structure Decision**: two source projects. The logic goes into the existing library and not into a third one: it
needs the internal reading classes and the simulated device, and a separate assembly would only be one more file to
embed. A second test project keeps Windows Forms out of the tests of the library.

## Consequences for Features 001 and 002

These documents describe the program as it is and are changed together with the code:

| Document | Change |
|----------|--------|
| 001 `spec.md` FR-006, 002 `spec.md` FR-035 and story 4 | a note that FR-015a and FR-015c of this feature replace the order, the end at the first device and the prohibition. SC-007 itself stays |
| 001 `contracts/device-description.md` | search order; `identification: none` no longer forbids a search. An author who knows a harmless item should name it as `probe` |
| 001 `contracts/values-json.md` (Selection), `contracts/core-api.md` | an adapter that is not recognised no longer means that the saved settings are ignored; `ConnectionPlanner`, `IInterfaceType` |
| 002 `contracts/device-api.md`, `data-model.md`, `quickstart.md` | `DeviceFinder`, `FindResult`, order of attempts |

Because of the third part:

| Document | Change |
|----------|--------|
| 001 `spec.md` FR-018, `contracts/device-description.md` | `volatile`: a measured value; it is saved for diagnosis, but never written, and a missing one does not make a version incomplete |
| 001 `contracts/values-json.md` (together with the writing, T091) | measured items are in `values` or `unread`; files without them stay valid |
| 001 `data-model.md`, `contracts/core-api.md` | comparison with a mode; completeness itself stays |
| 002 `spec.md` | a note at FR-029 that measured values are shown apart; a single change of one is refused |
| 002 `data-model.md`, `contracts/device-api.md` | section "Reading": two steps, and the check before "device lost"; what the copy before a restore holds |

**SC-007 of feature 002** (a device with factory settings is found in under 5 seconds) is kept by one attempt with these
settings on each port before the long search, as the user decided on 2026-12-28. Without it the order from the highest speed
would need 16.5 minutes to reach 9600 with speeds up to 38400, four frames, 247 addresses and 0.5 s for each attempt. With
many ports the attempts before it can take longer than 5 seconds; the goal is meant for one port.

## Complexity Tracking

No violations.
