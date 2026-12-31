# Implementation Plan: Modbus RTU Communication

**Branch**: `002-modbus-rtu` | **Date**: 2026-12-28 | **Spec**: [spec.md](./spec.md)

## Summary

The core library gets a communication part: a serial port over Win32, a Modbus RTU master with functions
03 and 06, and four operations on a connected device: find, read all, change and restore. The operations
return data (progress, plans, reports) and never talk to the user; a write needs a confirmation object made
from exactly the plan that was presented. Everything above the port is tested against a simulated device
with virtual time.

## Technical Context

**Language/Version**: C# 7.3, .NET Framework 4.8 (`net48`)

**Primary Dependencies**: none new; Win32 (`kernel32`, `setupapi`) through P/Invoke

**Storage**: `*.dpar` archives of feature 001 (copy before a restore)

**Testing**: xUnit, `net48`; simulated device in the test project

**Target Platform**: Windows 7 SP1, 8.1, 10, 11 (x86 and x64)

**Project Type**: core library of a desktop application

**Performance Goals**: about 350 single registers in no more than 40 s at 38400 bit/s with the answer times
of a real converter (SC-002); lost device reported within 10 s, cancellation within 2 s

**Constraints**: only functions 01, 03, 04 (read) and 06 (write); a write is never repeated; no dependence on regional settings

**Scale/Scope**: 39 functional requirements; one device and one connection at a time; up to 20,000 items; no
screen and no command line tool

## Constitution Check

*GATE: passed before Phase 0; re-checked after Phase 1.*

| Principle | Before | After design |
|-----------|--------|--------------|
| I. Equipment Safety First | Pass: the rules are requirements FR-016 to FR-034 | Pass: `ChangePlan` and `Confirmation` make an unconfirmed write impossible by type; one executor contains every write; each rule is mapped to a test in [data-model.md](data-model.md) |
| II. Faithful, Versioned Archives | Pass | Pass: raw values, reasons for missing ones, the copy before a restore is saved before the first write. Two additions to format 1 keep existing files readable ([format-additions.md](contracts/format-additions.md)) |
| III. Universal by Description | Pass | Pass: port, protocol and operations are separate; the non-standard refusal of one device family is data in the description, not code |
| IV. Portable & Compact | Pass | Pass: no new dependency; registry is only read, through SetupAPI |
| V. Windows 7 – 11 | Pass | Pass: all functions used exist in Windows 7; not run there yet, part of the release checklist |
| VI. English-First, Localized UI | Pass | Pass: results are codes; texts in six languages, checked by the existing table test |
| VII. Test-Verified | Pass, with a limit: no hardware check in this feature | Pass: reference frames, simulated faults, round trip. The hardware check is due before a release and needs the later user interface (decision of the user). The Win32 port itself is covered by automated tests only for opening errors |
| VIII. Simplicity | Pass | Pass: no protocol abstraction for protocols that do not exist yet; blocking calls with cancellation instead of an asynchronous design |

## Project Structure

### Documentation (this feature)

```text
specs/002-modbus-rtu/
├── spec.md
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
├── checklists/requirements.md
├── contracts/
│   ├── modbus-exchange.md     # frames, timing, acceptance of answers
│   ├── format-additions.md    # additions to the formats of feature 001
│   └── device-api.md          # library surface for the later user interface
└── tasks.md                   # created by /speckit-tasks
```

### Source Code (repository root)

```text
src/Configurator.Core/
├── Communication/
│   ├── Ports/                 # IByteChannel, Win32 serial port, list of adapters
│   ├── Modbus/                # frames, CRC, master, register encoding, read blocks
│   ├── DeviceSession.cs       # connected device: reads and writes items; frame record
│   ├── DeviceFinder.cs
│   ├── DeviceReader.cs
│   ├── ChangePlanner.cs       # single changes and restore
│   ├── ChangeExecutor.cs      # the only caller of a write
│   └── (plan, confirmation, report, result codes and their texts)
├── Interfaces/ModbusRtuInterface.cs       # + errorAnswer
├── Archives/ValueVersion.cs, VersionReader.cs, VersionWriter.cs   # + reason "unsupported"
├── Interfaces/ConnectionAttempt.cs        # + public creation from entered settings
└── Resources/Device*.resx, TextTables.cs  # texts of this feature
tests/Configurator.Core.Tests/
├── Communication/             # tests and SimulatedDevice
└── Fixtures/Devices/drive.yaml    # fictional converter with about 350 parameters
```

**Structure Decision**: the same library and test project as before. Communication needs no UI assembly, and
a separate project would only add a second file to embed.

## Complexity Tracking

No violations.
