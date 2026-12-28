# Implementation Plan: User Interface

**Branch**: `003-user-interface` | **Date**: 2026-12-28 | **Spec**: [spec.md](./spec.md)

## Summary

The program gets its window: one executable with Windows Forms. The table is the standard grid in virtual mode with an
own first column that draws the tree. Everything that decides something (rows, modes, order of reading, availability of
commands, unsaved values) is a new part of the core library, `Workspaces`, without any reference to a window, so it is
tested with the simulated device of feature 002. The window only shows this state and passes on commands. The library
of features 001 and 002 gets small additions; its rules for writing stay as they are.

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

**Scale/Scope**: 45 functional requirements; one main window and about fifteen dialogs; up to 20,000 items; one file, one
second file for comparison and one device at a time

## Constitution Check

*GATE: passed before Phase 0; re-checked after Phase 1.*

| Principle | Before | After design |
|-----------|--------|--------------|
| I. Equipment Safety First | Pass: every entry in the device keeps its confirmation (FR-037) | Pass: the executable has no access to internal members of the library, so the only way to a write is `ChangePlan.Confirm` and `ChangeExecutor`; the visible rows are read through a class that cannot write |
| II. Faithful, Versioned Archives | Pass: "update the last version" is a confirmed deletion together with a new version (FR-003, FR-004) | Pass: one atomic save; the new version gets the next number, so a number never means two contents ([workspace-api.md](contracts/workspace-api.md)) |
| III. Universal by Description | Pass | Pass: rows, editors and checks come from the description; no device is named in code |
| IV. Portable & Compact | Pass | Pass: libraries embedded in the executable, 0.66 MB in a trial (R-3); only an optional settings file is written |
| V. Windows 7 – 11 | Pass | Pass: only .NET Framework 4.8 controls; the trial ran on Windows 11 only, the others belong to the release checklist |
| VI. English-First, Localized UI | Pass | Pass: new text family `App` in six languages; tests for missing keys and cut texts (R-9) |
| VII. Test-Verified | Pass | Pass: logic without a window; the hardware checklist is part of [quickstart.md](quickstart.md) and is due before the first release |
| VIII. Simplicity | Pass: no continuous reading, no export, no editor for descriptions | Pass: no UI framework, no grid package, no command or plugin system |

## Project Structure

### Documentation (this feature)

```text
specs/003-user-interface/
├── spec.md
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
├── checklists/requirements.md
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

**Structure Decision**: two source projects. The logic goes into the existing library and not into a third one: it
needs the internal reading classes and the simulated device, and a separate assembly would only be one more file to
embed. A second test project keeps Windows Forms out of the tests of the library.

## Complexity Tracking

No violations.
