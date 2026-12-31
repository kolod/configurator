# Implementation Plan: OVEN Protocol

**Branch**: `005-oven-protocol` | **Date**: 2026-12-30 | **Spec**: [spec.md](./spec.md)

## Summary

The core library gets a second protocol. What feature 002 wrote for Modbus only is split into a common part (one request at a
time, repetition, echo, record of frames, order of reading, judging of writes) and a protocol part. The description format gets
the interface type `oven` and the data type `decimal`. The window shows the protocol and accepts its addresses. A description of
the TPM138 covers all its settings.

## Technical Context

**Language/Version**: C# 7.3, .NET Framework 4.8 (`net48`)

**Primary Dependencies**: none new

**Storage**: `*.dpar` archives; additions in [format-additions.md](contracts/format-additions.md)

**Testing**: xUnit, `net48`; a simulated OVEN device; the captures of the user where they are present

**Target Platform**: Windows 7 SP1, 8.1, 10, 11 (x86 and x64)

**Project Type**: desktop application with a core library

**Performance Goals**: all settings of a TPM138 in under 30 s at 9600 bit/s (SC-002)

**Constraints**: a write is never repeated; nothing goes to a router; tests of the former features keep their meaning

**Scale/Scope**: 18 functional requirements, one device, about 250 values

## Constitution Check

*GATE: passed before Phase 0; re-checked after Phase 1.*

| Principle | Before | After design |
|-----------|--------|--------------|
| I. Equipment Safety First | Pass | Pass: `ChangeExecutor` stays the only place that writes. New: a damaged acknowledgement followed by a successful comparison counts as written ([research.md](research.md), R-4). Wrong base addresses are refused, because they would shift the channels (R-5) |
| II. Faithful, Versioned Archives | Pass | Pass: the decimal point is part of the value; additions keep format 1 readable |
| III. Universal by Description | Pass | Pass: the first real need for the separation of transport and protocol; a further OVEN device needs only a description |
| IV. Portable & Compact | Pass | Pass: no dependency, no new file |
| V. Windows 7 – 11 | Pass | Pass: no new system function |
| VI. English-First, Localized UI | Pass | Pass: new texts in six languages |
| VII. Test-Verified | Pass | Pass: frames from a real device; the checks on hardware are in [quickstart.md](quickstart.md) and still open |
| VIII. Simplicity | Pass | Pass: one interface with two implementations; no support for what no device needs yet (11-bit addresses, `APLY`, router) |

## Project Structure

```text
src/Configurator.Core/
├── Communication/
│   ├── IProtocolDriver.cs          # what sessions and readings need of a protocol
│   ├── ProtocolDrivers.cs          # the driver of an interface
│   ├── LineProtocol.cs             # what a line needs to know of frames
│   ├── LineMaster.cs               # common part of both masters
│   ├── Modbus/ModbusDriver.cs      # items to registers (from DeviceSession, ItemReading)
│   └── Oven/                       # OvenFrame, OvenCodec, OvenMaster, OvenDriver
├── Interfaces/SerialSettings.cs    # speed, frame, address: common to both
├── Interfaces/OvenInterface.cs, OvenAddress.cs
└── Values/DecimalLine.cs, RawValue.cs, DataType.cs
src/Configurator.App/Forms/ConnectionDialog.cs
devices/aqteck.tpm138-oven.yaml
tests/Configurator.Core.Tests/Communication/SimulatedOvenDevice.cs and tests
```

**Structure Decision**: the same projects as before.

## Complexity Tracking

No violations.
