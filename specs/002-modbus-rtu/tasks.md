---

description: "Task list for Modbus RTU communication"
---

# Tasks: Modbus RTU Communication

**Input**: Design documents from `/specs/002-modbus-rtu/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: Included, because FR-037 and Principle VII of the constitution require them. Tests are written before the
code of their phase and must fail first.

**Organization**: Tasks are grouped by user story.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: the user story of [spec.md](spec.md)
- `Core/` below means `src/Configurator.Core/`, `Tests/` means `tests/Configurator.Core.Tests/`

---

## Phase 1: Setup

- [X] T001 Generalise the table loading of `Core/Problems/ProblemText.cs` into `Core/Resources/TextTables.cs` for several table families, and embed the empty tables `Core/Resources/Device[.uk|.de|.fr|.es|.ja].resx` in `Core/Configurator.Core.csproj` the same way as `Messages*.resx`; the existing text tests stay green. Device texts get their own tables, because the test of `Messages*.resx` allows only problem codes
- [X] T002 [P] Create the fictional converter `Tests/Fixtures/Devices/drive.yaml` with about 350 parameters on `holding` registers: gaps, limits by reference, scale from another parameter, `writeIf` with `running`, every flag, `order`, a write-only item, a 32-bit item, a bool in a register, an item in `input`, `unlock` with `ask`, `commit`; it must load without problems

**Checkpoint**: `dotnet test` passes as before.

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: format additions, frames, port, master, simulated device and session, used by every story

### Tests

- [X] T003 [P] Tests of `errorAnswer` in `Tests/Interfaces/ErrorAnswerTests.cs`: every rule of [contracts/format-additions.md](contracts/format-additions.md), including the conflict with a writable item and with an unlock or commit step
- [X] T004 [P] Tests of the reason `unsupported` in `Tests/Archives/VersionJsonTests.cs`: round trip, the version is incomplete, `Tests/Fixtures/Archives/format-1.dpar` still opens unchanged
- [X] T005 [P] Frame tests in `Tests/Communication/ModbusFrameTests.cs`: all reference frames of [contracts/modbus-exchange.md](contracts/modbus-exchange.md) are built and accepted byte for byte; each classification row; every single changed bit of an answer is refused (FR-005, FR-006)
- [X] T006 [P] Register encoding tests in `Tests/Communication/RegisterCodecTests.cs`: every data type with all byte and word orders in both directions where writable, sign, NaN, bits, low and high byte, texts that are not valid UTF-8 (research R-6, data-model "Item access by function 06")
- [X] T007 [P] Create `Tests/Communication/SimulatedDevice.cs` and `Tests/Communication/VirtualClock.cs`: a byte channel with registers, answer time by speed, and programmable faults (silence, delay, damaged, truncated, foreign address or function, noise before an answer, echo, refusal by exception or by function 06, refusal of joint reads, limiting or ignoring a write, side effects of a write, removal of the port, change after the n-th request); it records all requests (FR-037)
- [X] T008 Master tests in `Tests/Communication/ModbusMasterTests.cs`: silent interval and `pauseMs`, timeout, repetition of reads only, exactly one request for a silent write, late answer never taken for another register, echo mode found and removed, echo without a device is not a successful write, no write before the echo mode is known, cancellation between requests (FR-004 to FR-008, research R-2 to R-5) (depends on T007)
- [X] T009 [P] Port tests in `Tests/Communication/SerialPortTests.cs`: a missing port gives NotFound without an exception; mapping of Win32 error codes to `PortFailure`; parsing of device instances to serial number, VID and PID for CH340, FTDI, CP210x, composite and Bluetooth samples (FR-003, research R-14)
- [X] T010 Session tests in `Tests/Communication/DeviceSessionTests.cs`: identity read on opening, port released after an error, cancellation and disposal, second call at the same time refused, frame record with hidden data and CRC of secret items, a session from settings entered by hand with `ConnectionAttempt.Manual` and its refusals (FR-001, FR-002, FR-036, FR-038) (depends on T007)

### Implementation

- [X] T011 [P] Add `errorAnswer` to `Core/Interfaces/ModbusRtuInterface.cs` with its conflict check, and document it in `specs/001-device-file-format/contracts/device-description.md`
- [X] T012 [P] Add `Unsupported` to `Core/Archives/ValueVersion.cs` and `Core/Archives/VersionNames.cs`, and document it in `specs/001-device-file-format/contracts/values-json.md`
- [X] T013 [P] Implement CRC, building and classification of frames in `Core/Communication/Modbus/ModbusFrame.cs` and the result type in `Core/Communication/ExchangeResult.cs` per [data-model.md](data-model.md) `ExchangeResult.kind`
- [X] T014 [P] Implement conversion between registers and `RawValue`, and the test of what function 06 can write, in `Core/Communication/Modbus/RegisterCodec.cs`
- [X] T015 [P] Define `Core/Communication/Ports/IByteChannel.cs`, `Core/Communication/Ports/PortFailure.cs` and `Core/Communication/IClock.cs` (real and replaceable time) per [data-model.md](data-model.md) `PortFailure`
- [X] T016 Implement `Core/Communication/Ports/Win32SerialPort.cs` and `Core/Communication/Ports/NativeMethods.cs` per research R-1 (depends on T015)
- [X] T017 [P] Implement `Core/Communication/Ports/SerialAdapters.cs` over SetupAPI per research R-14, with the parsing of instances as a separate pure function
- [X] T018 Implement `Core/Communication/Modbus/ModbusMaster.cs`: exchange, repetition, draining, echo mode; the write method is internal and refuses while the echo mode is unknown (depends on T013, T015)
- [X] T019 [P] Implement `Core/Communication/FrameRecord.cs` per [data-model.md](data-model.md) `FrameRecord.hidden` and its limit of kept frames
- [X] T020 Implement `Core/Communication/SessionOptions.cs` with the ranges of [data-model.md](data-model.md) `SessionOptions.timeout` and `SessionOptions.repetitions`, and `Core/Communication/DeviceSession.cs`: opening with identification, reading of items, identity, comparison, exclusive use per [data-model.md](data-model.md) `DeviceSession.echo mode` and its rule of one user at a time; defaults from the description; add `ConnectionAttempt.Manual` to `Core/Interfaces/ConnectionAttempt.cs` per [contracts/device-api.md](contracts/device-api.md) (FR-001) (depends on T014, T016, T018, T019)
- [X] T021 Implement `Core/Communication/DeviceText.cs` with the texts of exchange results, port failures and ends in six languages in `Core/Resources/Device*.resx`, and a completeness test in `Tests/Communication/DeviceTextTests.cs` (depends on T001)

**Checkpoint**: a session with the simulated device reads single items; no public member can write.

---

## Phase 3: User Story 1 - Read all parameters of a device (Priority: P1) 🎯 MVP

**Goal**: a complete, honest version of values from a device, without any write

**Independent Test**: read the simulated `drive.yaml`; all values equal the registers and only function 03 was received

### Tests for User Story 1

- [X] T022 [P] [US1] Block tests in `Tests/Communication/ReadBlocksTests.cs`: no gap is read, no value is split, `maxRegisters` respected, items on one register share it, secret items alone, too long items unsupported (FR-010, FR-011)
- [X] T023 [P] [US1] Reading tests in `Tests/Communication/DeviceReaderTests.cs`: acceptance scenarios 1 to 5 of story 1; every `unread` reason; a device silent only on joint requests is read completely; lost device after 3 requests; write-only not read; volatile absent; progress; result saved by `ParameterArchive` and opened again equal (FR-009, FR-012 to FR-015)
- [X] T024 [P] [US1] Fault tests with a fixed seed in `Tests/Communication/ReadingRobustnessTests.cs`: thousands of random faults, no wrong value (SC-003), no write (SC-004), lost device within 10 s and cancellation within 2 s of virtual time (SC-005, SC-006), 350 items within 40 s with the answer times of the capture (SC-002)

### Implementation for User Story 1

- [X] T025 [P] [US1] Implement joining of items in `Core/Communication/Modbus/ReadBlocks.cs`
- [X] T026 [US1] Implement `Core/Communication/DeviceReader.cs` and `Core/Communication/ReadOutcome.cs` per [data-model.md](data-model.md) `ReadOutcome.version`, `ReadOutcome.end`, `ReadOutcome.number unsupported` and section "Reading"; selected items including volatile ones (depends on T025)
- [X] T027 [US1] Add the private replay `Tests/Communication/CapturedDeviceTests.cs`: the simulated device is filled from an archive made of the YAML and JSON files in `devices/GMTCNT/`, its answers and all requests of single items are compared with the captures; shown as skipped if the folder is missing (SC-001, research R-15)

**Checkpoint**: MVP: backup of a simulated device into an archive.

---

## Phase 4: User Story 2 - Change a parameter safely (Priority: P2)

**Goal**: confirmed changes with a definite result for every parameter

**Independent Test**: change items of a simulated device that accepts, refuses, ignores or answers wrongly; report and registers agree

### Tests for User Story 2

- [X] T028 [P] [US2] Planning tests in `Tests/Communication/ChangePlannerTests.cs`: present and new values, every exclusion that applies to single changes, limits checked over the planned values, 32-bit, bool and 8-bit refused, identity mismatch blocks, unknown echo mode blocks, a false condition excludes with its text, unknown identity and unknown condition need a decision (FR-016 to FR-019, FR-024)
- [X] T029 [P] [US2] Confirmation tests in `Tests/Communication/ConfirmationTests.cs`: missing decisions are named, a confirmation works once and only for its session, and by reflection no other public way to a write exists (FR-039, research R-8)
- [X] T030 [P] [US2] Execution tests in `Tests/Communication/ChangeExecutorTests.cs`: every row of research R-11, a stop at the first failure with the full report, equipment started or its state unreadable after the third write, value changed between plan and execution, other device connected in between, pauses and order, cancellation before every request including the read back (result unknown) within 2 s of virtual time, no register outside the plan written (FR-019 to FR-023, FR-026, SC-006)
- [X] T031 [P] [US2] Tests of communication settings in `Tests/Communication/CommunicationSettingsTests.cs`: written last, device silent afterwards, reconnect requested, the rest not attempted (FR-025, research R-12)

### Implementation for User Story 2

- [X] T032 [P] [US2] Create `Core/Communication/ChangePlan.cs`, `Core/Communication/PlannedWrite.cs`, `Core/Communication/Exclusion.cs`, `Core/Communication/Decisions.cs` and `Core/Communication/Confirmation.cs` per [data-model.md](data-model.md) `ChangePlan.kind`, `ChangePlan.needed decisions`, `ChangePlan.blocking reasons`, `PlannedWrite.present value`, `PlannedWrite.new value`, `PlannedWrite.condition state`, `Exclusion.reason`, `Decisions.model confirmed`, `Decisions.other device accepted`, `Decisions.unknown conditions accepted`, `Decisions.incomplete copy accepted`, `Decisions.copy declined`, `Decisions.passwords`, `Confirmation.plan` (usable once) and `Confirmation.decisions`
- [X] T033 [P] [US2] Create `Core/Communication/ChangeReport.cs` per [data-model.md](data-model.md) `ChangeReport.result per item`, `ChangeReport.end` and `ChangeReport.reconnect needed`
- [X] T034 [US2] Implement `PlanChanges` in `Core/Communication/ChangePlanner.cs`, with the collection of all items that conditions, limits and scales need (depends on T032)
- [X] T035 [US2] Implement `Core/Communication/ChangeExecutor.cs`: recheck, condition before and reading back after each write, results of research R-11, stop, communication settings last (depends on T032, T033)
- [X] T036 [US2] Add the texts of exclusions, blocks, decisions and write results in six languages to `Core/Resources/Device*.resx` and `Core/Communication/DeviceText.cs`

**Checkpoint**: every safety rule for single changes in the table of [data-model.md](data-model.md) has a passing test.

---

## Phase 5: User Story 3 - Restore a saved version (Priority: P3)

**Goal**: a device is returned to a saved version, with a copy made before and a proof afterwards

**Independent Test**: backup, change, restore, backup: the restorable values are equal, and the archive has the copy

### Tests for User Story 3

- [X] T037 [P] [US3] Restore planning tests in `Tests/Communication/RestorePlanTests.cs`: only differences, each exclusion reason, explicit choice of marked items, incomplete version, other revision, other description blocks, value or condition valid only together with the others, every row of the identity table in [data-model.md](data-model.md) (FR-017, FR-027 to FR-029, FR-031)
- [X] T038 [P] [US3] Restore execution tests in `Tests/Communication/RestoreTests.cs`: acceptance scenarios 1 to 7 of story 3, copy that cannot be saved, incomplete copy, copy declined, copy of a replacement device in the same archive with its own identity, commit before and after communication settings, failed unlock, commit not sent after a stop, side effect found by the final comparison, restart notice (FR-030, FR-032 to FR-034)
- [X] T039 [P] [US3] Round trip and interruption tests in `Tests/Communication/RestoreRoundTripTests.cs`: SC-009, and a stop after each single request in turn with a report that agrees with the registers (SC-010)
- [X] T040 [P] [US3] Password tests in `Tests/Communication/PasswordTests.cs`: after a restore with a password neither its bytes nor its text are in the frame record, report, archive or plan (FR-032)

### Implementation for User Story 3

- [X] T041 [US3] Implement `PlanRestore` in `Core/Communication/ChangePlanner.cs` with the rules of [data-model.md](data-model.md) `ChangePlan.exclusions`, `ChangePlan.identity result` and `ChangePlan.unlock and commit steps` (depends on T034)
- [X] T042 [US3] Extend `Core/Communication/ChangeExecutor.cs` with the copy, unlocking, commit and final comparison in the order of research R-9, and [data-model.md](data-model.md) `ChangeReport.commit state`, `ChangeReport.number of the saved copy`, `ChangeReport.differences of the final comparison` and `ChangeReport.restart needed` (depends on T035, T041)
- [X] T043 [US3] Add the texts of the restore in six languages to `Core/Resources/Device*.resx` and `Core/Communication/DeviceText.cs`

**Checkpoint**: backup and restore work completely with the simulated device.

---

## Phase 6: User Story 4 - Find and recognise the device (Priority: P4)

**Goal**: a device is found without knowing its settings, using only permitted reads

**Independent Test**: simulated devices with factory, saved and other settings are found in the planned order

### Tests for User Story 4

- [X] T044 [P] [US4] Search tests in `Tests/Communication/DeviceFinderTests.cs`: acceptance scenarios 1 to 4 of story 4, only identification requests, a refusal counts as a present device, a port in use does not end the search on other ports, cancellation, factory settings within 5 s of virtual time (FR-035, FR-036, SC-007)

### Implementation for User Story 4

- [X] T045 [US4] Implement `Core/Communication/DeviceFinder.cs` over `ConnectionPlanner`: one request per attempt without repetition, the port reopened only when the port changes, progress and cancellation
- [X] T046 [US4] Add the texts of the search in six languages to `Core/Resources/Device*.resx` and `Core/Communication/DeviceText.cs`

**Checkpoint**: all four stories work with the simulated device.

---

## Phase 7: Polish & Cross-Cutting Concerns

- [X] T047 [P] Add the communication members to `specs/001-device-file-format/contracts/core-api.md` as a link to [contracts/device-api.md](contracts/device-api.md), and compare the latter with the public members
- [X] T048 [P] Update `README.md`: what the library can do now, and that it has not been tried with a real adapter, a real device or Windows 7
- [X] T049 Break each safety rule in a temporary copy of `src/Configurator.Core/Communication/` and confirm that a test fails, for all rows of "Safety rules and their tests" in [data-model.md](data-model.md) (SC-008)
- [X] T050 Run all scenarios of [quickstart.md](quickstart.md) as 32-bit and 64-bit processes; confirm that `git status` shows no file of `devices/GMTCNT/` and that no captured user data is in the test files
- [X] T051 Review the write paths with the Principle I checklist of `.specify/memory/constitution.md` and record the result in `specs/002-modbus-rtu/checklists/safety.md`

---

## Phase 8: Input registers and coils (added 2026-12-31 for the TPM138)

- [X] T052 [US1] Functions 01 and 04 in `Core/Communication/Modbus/`, by the area of the address; late answers and echoes in `Core/Communication/LineProtocol.cs` and `Core/Routing/ConverterLine.cs` (FR-008, FR-012, R-17)
- [X] T053 [US1] Tests with frames of a real TPM138, all areas with the same numbers, late answers of another area, echo, and the whole description `devices/aqteck.tpm138-modbus.yaml`
- [X] T054 Documents, and the addition to `checklists/safety.md`
- [ ] T055 Read a real TPM138 over Modbus with the program: measured values with a connected sensor (order of the words), error codes, outputs
  - Done on 2026-12-31 with a device of 2011 (software 0.05) at address 8, all sensors off or broken: functions 03, 04 and 01 are answered; error codes 11 (`rEAd.Err`) and 57 (`rCAL.Err` of logic units with `C.in` 0); `C.dr` and `DAC` are refused, so the version is marked incomplete; the numbers agree with a reading over the OVEN protocol two minutes later, except for the known fault of the decimal point of `HYSt`
  - Seen: `rCAL` is 0 with the code 0 for logic units whose sensor is broken
  - Open: the order of the words of a float (needs a connected sensor); an output that is on (all were off, and the device answers 0 for any coil, so this proves nothing)

---

## Dependencies & Execution Order

- **Setup → Foundational → US1**; US2 needs reading of items (T026); US3 needs US2; US4 needs only Foundational
- **Polish** follows all stories

```text
Setup ─> Foundational ─┬─> US1 ─> US2 ─> US3 ─┬─> Polish
                       └─> US4 ───────────────┘
```

Tasks that share files are not parallel: `ChangePlanner.cs` (T034, T041), `ChangeExecutor.cs` (T035, T042), `Device*.resx` (T021,
T036, T043, T046).

## Parallel Examples

- **Foundational**: T003, T004, T005, T006, T007, T009 together, then T008 and T010; then T011, T012, T013, T014, T015, T017, T019
- **US1**: T022, T023, T024 together
- **US2**: T028, T029, T030, T031 together; then T032, T033
- **US3**: T037, T038, T039, T040 together
- **US4**: T044 to T046 beside US1 to US3, except for the text tables

## Implementation Strategy

1. **MVP**: phases 1 to 3: a safe backup of a device. It cannot write anything to a device.
2. **US2**, then **US3**: writing is added only on verified reading. Each ends with its safety tests.
3. **US4** at any time after phase 2.
4. After each phase: all tests pass, then a commit when the user asks for it.
