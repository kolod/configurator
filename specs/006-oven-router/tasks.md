---

description: "Task list for the OVEN protocol through the router"
---

# Tasks: OVEN Protocol through the Router

**Input**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [quickstart.md](quickstart.md)

`Core/` means `src/Configurator.Core/`, `App/` means `src/Configurator.App/`, `Tests/` means `tests/Configurator.Core.Tests/`.

## Phase 1: Exchange

- [X] T001 Function 109 in the contract `specs/004-modbus-router/contracts/router-exchange.md` (FR-002, FR-008)
- [X] T002 Function 109 in `Core/Routing/RouterMessage.cs`, with its bytes in `Tests/Routing/RouterMessageTests.cs`
- [X] T003 The router passes it on: `Core/Routing/RouterClient.cs`; wrong frames in `Tests/Routing/RouterHostTests.cs` (FR-002, FR-003)

## Phase 2: Story 1 – Work through the router

- [X] T004 [US1] `CanUseRoute(RouteKind)` in `Core/Interfaces/`, with tests (FR-006, FR-007)
- [X] T005 [US1] `Tests/Routing/RoutedOvenTests.cs`: same work as directly, disturbances, late acknowledgements, echo, search (FR-001, SC-001)
- [X] T006 [US1] Cuts at every message of a restore (FR-003, SC-002)

## Phase 3: Story 2 – Reasons

- [X] T007 [US2] `PortFailureKind.RouterTooOld` in `Core/Routing/RouteConnection.cs`, its text, and a test with an older router (FR-004, FR-005, SC-003)
- [X] T008 [US2] Dialog: OVEN with a router, reason for converters, texts in six languages, tests of the windows (FR-006, FR-009)

## Phase 4: Completion

- [X] T009 Contracts of the features 001, 002, 003 and 004, README, safety review `checklists/safety.md`
- [X] T010 All tests
- [ ] T011 Check on hardware by [quickstart.md](quickstart.md)
