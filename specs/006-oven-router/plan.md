# Implementation Plan: OVEN Protocol through the Router

**Branch**: `006-oven-router` | **Date**: 2026-12-31 | **Spec**: [spec.md](./spec.md)

## Summary

The exchange between the main program and the router gets one more function, which passes on a frame of the OVEN protocol. The line at the router
already knows this protocol since feature 005. The main program allows OVEN with a router, but not with converters of other manufacturers, and tells
when the router is too old.

## Technical Context

**Language/Version**: C# 7.3, .NET Framework 4.8 (`net48`)

**Primary Dependencies**: none new

**Storage**: no change; `route` in a saved connection now also occurs with `oven`

**Testing**: xUnit, `net48`; real network connections within one computer with simulated lines, as in feature 004

**Target Platform**: Windows 7 SP1, 8.1, 10, 11 (x86 and x64)

**Project Type**: two desktop programs with a core library

**Performance Goals**: as feature 004: no additional messages for each request

**Constraints**: a write is never repeated; older programs keep working with Modbus; no free access to the line

**Scale/Scope**: 9 functional requirements, one function of the exchange, one kind of failure

## Constitution Check

*GATE: passed before Phase 0; re-checked after Phase 1.*

| Principle | Before | After design |
|-----------|--------|--------------|
| I. Equipment Safety First | Pass | Pass: the router checks every frame by the rules of its protocol and sends it once ([research.md](research.md), R-1); `ChangeExecutor` stays the only place that writes |
| II. Faithful, Versioned Archives | Pass | Pass: the format does not change |
| III. Universal by Description | Pass | Pass: descriptions do not change |
| IV. Portable & Compact | Pass | Pass: no dependency, no new file |
| V. Windows 7 – 11 | Pass | Pass: no new system function |
| VI. English-First, Localized UI | Pass | Pass: two texts in six languages |
| VII. Test-Verified | Pass | Pass: comparison with the direct way, cuts at every message; hardware in [quickstart.md](quickstart.md), still open |
| VIII. Simplicity | Pass | Pass: no new class |

## Project Structure

```text
src/Configurator.Core/
├── Routing/RouterMessage.cs        # function 109
├── Routing/RouterClient.cs         # the router: passes it on
├── Routing/RouteConnection.cs      # the main program: refusal of an older router
├── Communication/Ports/PortFailure.cs
└── Interfaces/                     # CanUseRoute(RouteKind)
src/Configurator.App/Forms/ConnectionDialog.cs
tests/Configurator.Core.Tests/Routing/RoutedOvenTests.cs
```

The exchange is described in the [contract of feature 004](../004-modbus-router/contracts/router-exchange.md), which stays the only one.

**Structure Decision**: the same projects as before.

## Complexity Tracking

No violations.
