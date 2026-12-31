---

description: "Task list for the OVEN protocol"
---

# Tasks: OVEN Protocol

**Input**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

`Core/` means `src/Configurator.Core/`, `App/` means `src/Configurator.App/`, `Tests/` means `tests/Configurator.Core.Tests/`.

## Phase 1: Foundation

- [X] T001 Common settings of serial interfaces in `Core/Interfaces/SerialSettings.cs` with `addresses.step`; all lines take them (FR-014)
- [X] T002 `LineProtocol`, `LineMaster` and `IProtocolDriver`; Modbus moves behind them without a change of behaviour (SC-006)
- [X] T003 [P] Frames, codes of names and checksum in `Core/Communication/Oven/OvenFrame.cs`, with tests on captured frames (FR-001, FR-002, FR-004)
- [X] T004 [P] Data type `decimal`: `RawValue`, `DecimalLine`, conversion, input, JSON, description fields, with tests (FR-006 to FR-008)
- [X] T005 Interface type `oven` and its addresses, with tests of every rule in [format-additions.md](contracts/format-additions.md) (FR-013, FR-014)

## Phase 2: Story 1 – Backup

- [X] T006 [US1] `Tests/Communication/SimulatedOvenDevice.cs`: channels, damaged acknowledgements, echo, faults
- [X] T007 [US1] Codec, master and driver; reading of all items; error codes of measured values (FR-002 to FR-005, FR-009, FR-010, FR-015)
- [X] T008 [US1] `devices/aqteck.tpm138-oven.yaml` (FR-018)
- [X] T009 [US1] Reading compared with the capture (SC-001, SC-002)

## Phase 3: Story 2 – Change and restore

- [X] T010 [US2] Writing with a damaged, missing, late or wrong acknowledgement; echo; refusal (FR-011, FR-012, SC-004)
- [X] T011 [US2] Round trip with all writable parameters (SC-003)

## Phase 4: Story 3 – Search and window

- [X] T012 [US3] Search by base addresses; wrong ones refused everywhere (FR-014, SC-005)
- [X] T013 [US3] Dialog, settings of the program and texts in six languages (FR-016, FR-017)

## Phase 5: Completion

- [X] T014 Contracts of feature 001, README, safety review `checklists/safety.md`
- [X] T015 All tests
- [ ] T016 Check on hardware by [quickstart.md](quickstart.md), then `verified: true` in the description
