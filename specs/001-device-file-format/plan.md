# Implementation Plan: Device Description and Value File Format

**Branch**: `001-device-file-format` | **Date**: 2026-12-28 | **Spec**: [spec.md](./spec.md)

## Summary

A UI-independent library that reads and checks device descriptions (YAML), converts values between the
device and the user representation, and reads and writes archives (ZIP) that hold one description and
the versions of values (JSON). Both text formats are parsed into one node tree with positions by the
event parser of YamlDotNet; an own schema layer collects all problems instead of stopping at the first.
Archives are checked by CRC, because .NET Framework does not do it, and are replaced as a whole on save.

## Technical Context

**Language/Version**: C# 7.3, .NET Framework 4.8 (`net48`), SDK-style projects; .NET SDK 11.0.1xx builds

**Primary Dependencies**: YamlDotNet 18.1.2 (MIT, no dependencies of its own); otherwise the BCL only

**Storage**: files: `*.dpar` archives (ZIP), `*.yaml` descriptions

**Testing**: xUnit, `net48`

**Target Platform**: Windows 7 SP1, 8.1, 10, 11 (x86 and x64)

**Project Type**: core library of a desktop application (the application project comes with the first
feature that has a screen)

**Performance Goals**: opening an archive with 2,000 parameters and 50 versions in under 2 s (SC-005)

**Constraints**: no code execution from files; bounded memory; no dependence on regional settings;
YamlDotNet adds about 0.3 MB to the future executable (limit 5 MB)

**Scale/Scope**: up to 20,000 values per device; 36 functional requirements; no screens, no device
communication

## Constitution Check

*GATE: passed before Phase 0; re-checked after Phase 1.*

| Principle | Before | After design |
|-----------|--------|--------------|
| I. Equipment Safety First | Pass: nothing is written to devices | Pass: limits, conditions, marks and identification are in the format; invalid values are refused with the valid neighbours, never rounded; an unknown limit is reported as unknown |
| II. Faithful, Versioned Archives | Pass | Pass: raw values, added versions only, CRC check, replace on save, format versions, resource limits, no secrets by default |
| III. Universal by Description | Pass | Pass: interface types are separate schemas behind one small interface; tests use an unknown name-addressed protocol |
| IV. Portable & Compact | Exception to justify: YamlDotNet | Pass: justified in [research.md](research.md) R-1; embedded when the application project is created |
| V. Windows 7 – 11 | Pass | Pass: only .NET 4.8 and `MoveFileEx`; not yet run on Windows 7, this belongs to the release checklist |
| VI. English-First, Localized UI | Pass | Pass: problems are codes with arguments; message tables in six languages, checked by a test |
| VII. Test-Verified | Pass | Pass: round-trip, damaged, truncated and malicious files; every description in `devices/` is validated by a test. No protocol or hardware part in this feature |
| VIII. Simplicity | Pass | Pass: one library, one parser for both formats, no schema framework |

## Project Structure

### Documentation (this feature)

```text
specs/001-device-file-format/
├── spec.md
├── draft-format.md          # early illustration; the contracts replace it
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
├── contracts/
│   ├── device-description.md    # YAML
│   ├── values-json.md           # JSON
│   ├── archive.md               # ZIP
│   ├── problems.md              # codes of errors and warnings
│   └── core-api.md              # library surface for later features
└── tasks.md                 # created by /speckit-tasks
```

### Source Code (repository root)

```text
Configurator.slnx
Directory.Build.props        # .NET Framework reference assemblies, warnings as errors
global.json
THIRD-PARTY-NOTICES.md       # YamlDotNet licence
devices/                     # descriptions shipped with the program; empty in this feature
src/Configurator.Core/
├── Text/                    # node tree, YAML and JSON readers, JSON writer
├── Problems/                # problem codes, message tables access
├── Descriptions/            # model, schema reading, inheritance, reference checks
├── Interfaces/              # interface type schemas: modbus-rtu, modbus-tcp
├── Values/                  # raw values, conversion, limits, conditions
├── Archives/                # versions, comparison, ZIP reading with CRC, saving
└── Resources/Messages[.uk|.de|.fr|.es|.ja].resx
tests/Configurator.Core.Tests/
├── (the same folders as Core)
└── Fixtures/                # fictional devices, damaged files, reference archives
```

**Structure Decision**: one library and one test project, as in hdd-backup. The application project is
not created now, because this feature has no screen. Fictional example devices stay in the test
fixtures; `devices/` accepts only descriptions of real devices with a named source.

## Complexity Tracking

No violations.
