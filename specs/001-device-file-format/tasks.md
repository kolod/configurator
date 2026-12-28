---

description: "Task list for the device description and value file format"
---

# Tasks: Device Description and Value File Format

**Input**: Design documents from `/specs/001-device-file-format/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: Included, because Principle VII of the constitution requires them. Tests are written before
the code of their story and must fail first.

**Organization**: Tasks are grouped by user story.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: the user story of [spec.md](spec.md)
- `Core/` below means `src/Configurator.Core/`, `Tests/` means `tests/Configurator.Core.Tests/`

---

## Phase 1: Setup

- [X] T001 Create `Configurator.slnx`, `global.json` (SDK 11.0.101, `latestFeature`), `Directory.Build.props` (.NET Framework reference assemblies as in hdd-backup), `.gitignore`, `.gitattributes`, `.editorconfig`
- [X] T002 Create `src/Configurator.Core/Configurator.Core.csproj`: `net48`, C# 7.3, warnings as errors, deterministic, YamlDotNet 18.1.2, reference to `System.IO.Compression`, no UI assembly
- [X] T003 Create `tests/Configurator.Core.Tests/Configurator.Core.Tests.csproj` (xUnit, reference to Core, `Fixtures/**` and `devices/**` copied to the output) and add both projects to `Configurator.slnx`
- [X] T004 [P] Create `THIRD-PARTY-NOTICES.md` with the YamlDotNet MIT licence text
- [X] T005 [P] Create `devices/README.md`: only real devices with a named source, file name `<device id>.yaml`, link to the format contract

**Checkpoint**: `dotnet build Configurator.slnx -c Release` succeeds without warnings.

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: problems, the node tree with positions, localized texts and raw values, used by every story

### Tests

- [X] T006 [P] YAML reading tests in `Tests/Text/YamlNodeReaderTests.cs`: positions of nested nodes; `010`, `No`, `0x10` stay text; anchor, alias, tag, duplicate key, several documents, nesting over 32, tab indentation, empty file; an unclosed bracket gives `syntax` with a position and no exception (research R-1)
- [X] T007 [P] Message tests in `Tests/Problems/ProblemTextTests.cs`: every code of [contracts/problems.md](contracts/problems.md) has a text in all six languages with the same placeholders; fallback to English
- [X] T008 [P] Text fallback tests in `Tests/Descriptions/LocalizedTextTests.cs` (FR-003)
- [X] T009 [P] Raw value tests in `Tests/Values/RawValueTests.cs`: ranges of all data types, equality, NaN payload and negative zero kept

### Implementation

- [X] T010 [P] Create `Problem`, `ProblemCode`, `Severity`, `ProblemList` (up to 200 per file) and `ReadResult<T>` in `Core/Problems/`, with `Problem.severity` and `Problem.code` as in `data-model.md` and [contracts/problems.md](contracts/problems.md)
- [X] T011 [P] Create `TextNode` (mapping, sequence, scalar with style, line, column) in `Core/Text/TextNode.cs` and the limits of [contracts/archive.md](contracts/archive.md) in `Core/Text/ReadLimits.cs`
- [X] T012 Implement `YamlNodeReader` on the YamlDotNet event parser in `Core/Text/YamlNodeReader.cs`; every parser exception becomes `syntax` at its position or at the last good event (depends on T010, T011)
- [X] T013 Implement `NodeFields` in `Core/Text/NodeFields.cs`: required and optional fields, unknown fields, culture-independent numbers including `0x`, booleans, enumerations, lists; every problem is collected and reading continues (depends on T010, T011)
- [X] T014 [P] Implement `LocalizedText` in `Core/Descriptions/LocalizedText.cs`, rule `data-model.md` "Text fallback" for `LocalizedText.texts by language`
- [X] T015 [P] Implement `DataType` and the immutable `RawValue` in `Core/Values/`, kinds as `data-model.md` `RawValue`
- [X] T016 Create `Core/Resources/Messages.resx` and `Messages.uk.resx`, `Messages.de.resx`, `Messages.fr.resx`, `Messages.es.resx`, `Messages.ja.resx` (embedded, `WithCulture="false"`) and `ProblemText` in `Core/Problems/ProblemText.cs` (depends on T010)

**Checkpoint**: T006–T009 pass.

---

## Phase 3: User Story 1 - Describe a new device without programming (Priority: P1) 🎯 MVP

**Goal**: a YAML description is read completely, or all its mistakes are reported with positions.

**Independent Test**: a correct description is accepted with all data; copies with one mistake each give
the expected code and line. Subparameters (US4) and the codes `lossy-display` and `invalid-default`
(US2) follow in their stories.

### Tests for User Story 1

- [X] T017 [P] [US1] Create fictional fixtures in `Tests/Fixtures/Devices/`: `relay.yaml` (the smallest description of the contract, extended with options and every access mode) and `converter.yaml` (from [draft-format.md](draft-format.md), rewritten to the contract, without subparameters yet)
- [X] T018 [P] [US1] Create `Tests/Fixtures/BadDescriptions/<code>-<case>.yaml`, each with one mistake and the comment `# expect: <code> @<line>`, for all description codes of this story, including each unresolved reference kind, cycle (scale, visibility, named conditions, `running`), conflicting fields, unknown field, `unlock` value without `publicCode`, and `identification` without `match` and `probe`
- [X] T019 [P] [US1] Acceptance tests in `Tests/Descriptions/DescriptionReaderTests.cs`: scenarios 1–4 of the story, unknown interface type (name-addressed `oven`) gives a warning and the device stays usable (FR-008), no usable interface is an error, numbers such as `1-20` and `010` are kept
- [X] T020 [P] [US1] Theory over the bad fixtures in `Tests/Descriptions/BadDescriptionTests.cs`: exactly the expected code and line
- [X] T021 [P] [US1] Interface tests in `Tests/Interfaces/ModbusInterfaceTests.cs`: settings and defaults, address areas, bit and byte rules, override by interface id, order of search attempts, search with `probe`, no search with `identification: none` (FR-006)
- [X] T022 [P] [US1] `DeviceFiles` theory over `devices/**/*.yaml` in `Tests/Descriptions/DeviceFilesTests.cs`: no errors, `missing-english` counts as an error, file name equals `device.id`; passes when the folder has no description

### Implementation for User Story 1

- [X] T023 [P] [US1] Create the immutable model in `Core/Descriptions/`: `DeviceDescription`, `DeviceInfo`, `Group`, `OptionList`, `Parameter`, `Item`, `ItemKey`, `ItemFlags`, `Access`, `Identification`, `RestoreRules`; `Item.key` as in `data-model.md`
- [X] T024 [P] [US1] Create `Representation`, `NumberOrReference` (for `Limit` and scale), `ItemReference` and `Condition` in `Core/Descriptions/`, following `data-model.md` `Representation.unit or options or bit texts` (mutually exclusive), `Limit` and `Condition`
- [X] T025 [P] [US1] Create `IInterfaceType`, `InterfaceDefinition`, `InterfaceTypes` in `Core/Interfaces/`; an unknown type is kept as `data-model.md` `Interface.type` states
- [X] T026 [US1] Implement `ModbusRtuInterface`, `ModbusTcpInterface` and the shared `ModbusAddress` in `Core/Interfaces/` (depends on T013, T025)
- [X] T027 [US1] Read top level, `device`, `encoding`, `interfaces`, `groups`, `options` in `Core/Descriptions/DescriptionReader.cs`; stop with `format-too-new` before other checks (depends on T012, T013, T023, T026)
- [X] T028 [US1] Read parameters and `display` in `Core/Descriptions/ParameterReader.cs` with the field rules and conflicts of [contracts/device-description.md](contracts/device-description.md) (depends on T024, T027)
- [X] T029 [US1] Read conditions, `state`, `identification` and `restore` in `Core/Descriptions/RulesReader.cs` (depends on T024, T027)
- [X] T030 [US1] Implement `ReferenceChecker` in `Core/Descriptions/ReferenceChecker.cs`: existence, cycles by `data-model.md` "Cycles" (`Representation.scale`, `Representation.decimals`, visibility, named conditions; detected without recursion on file content), duplicate numbers, constant limits, readable identification items, `same-address` (depends on T028, T029)

**Checkpoint**: an engineer can check an own file with `dotnet test --filter DeviceFiles`.

---

## Phase 4: User Story 2 - Show and enter values in the user's units (Priority: P1)

**Goal**: exact conversion in both directions, with limits, options and conditions.

**Independent Test**: tables of raw and displayed values in both directions; values outside limits and
between steps are refused.

### Tests for User Story 2

- [ ] T031 [P] [US2] Conversion tests in `Tests/Values/ValueConverterTests.cs`: scenarios 1, 2, 4, 5; offset, negative values, special values outside the limits, `float32` without scale; referenced scale unknown, zero, too fine, or decimals over 9; every raw value of the 16-bit fixture items returns unchanged; the same results under `uk-UA` and `ja-JP`
- [ ] T032 [P] [US2] Limit tests in `Tests/Values/LimitTests.cs`: scenario 3, unread limiting item gives "undetermined", minimum above maximum after resolution is refused, mutual limits allowed, order of checks as in `data-model.md`
- [ ] T033 [P] [US2] Condition tests in `Tests/Values/ConditionEvaluatorTests.cs`: all operators, `bit`, `all`, `any`, `not`, `running`, unknown never becomes true (FR-012, FR-013, FR-020)
- [ ] T034 [P] [US2] Add bad fixtures for `lossy-display` and `invalid-default` to `Tests/Fixtures/BadDescriptions/`

### Implementation for User Story 2

- [ ] T035 [P] [US2] Create `IValueLookup`, `DisplayValue`, `InputResult` (valid, invalid with reason and neighbours, undetermined) in `Core/Values/`
- [ ] T036 [US2] Implement `ValueConverter` in `Core/Values/ValueConverter.cs` by `data-model.md` "Conversion" and "Order of checks", using `Representation.scale`, `Representation.decimals` and `Representation.special values` (depends on T035)
- [ ] T037 [US2] Implement `LimitResolver` in `Core/Values/LimitResolver.cs`, resolving `data-model.md` `Limit` in displayed units, and use it in `ValueConverter` (depends on T036)
- [ ] T038 [US2] Implement `ConditionEvaluator` in `Core/Values/ConditionEvaluator.cs` for `data-model.md` `Condition` (depends on T036)
- [ ] T039 [US2] Add the `lossy-display` and `invalid-default` checks to `Core/Descriptions/ReferenceChecker.cs` (depends on T037)

**Checkpoint**: quickstart scenarios 4 and 5 pass.

---

## Phase 5: User Story 3 - Keep the values of one device as versions (Priority: P1)

**Goal**: a self-contained archive to which versions are added safely.

**Independent Test**: create an archive, add versions, open it elsewhere, compare every value; open
damaged files.

### Tests for User Story 3

- [ ] T040 [P] [US3] JSON tests in `Tests/Archives/VersionJsonTests.cs`: every raw value form of [contracts/values-json.md](contracts/values-json.md), `hex`, line breaks U+0085, U+2028, U+2029 and unpaired surrogates in a comment, strictness (research R-2), unknown fields and items kept with a warning, completeness, `write-only` and `secret`, no volatile value, no secret value without `includeSecrets`, newer format
- [ ] T041 [P] [US3] ZIP safety tests in `Tests/Archives/ZipReaderTests.cs`: truncated file, bit flips in the data, false sizes in the header, entry over the limit, `..`, `\`, absolute path, duplicate names, two spellings of a number, encrypted entry, two descriptions, none, no versions; damaged files are generated in the test
- [ ] T042 [P] [US3] Archive tests in `Tests/Archives/ParameterArchiveTests.cs`: scenarios 1–4; 2,000 values with different cultures; existing entries byte for byte equal; a version added meanwhile by another program is kept; numbering with gaps and past 9999; backward clock; foreign version; existing `.tmp`; failure simulated at each save step
- [ ] T043 [P] [US3] Performance test in `Tests/Archives/ArchivePerformanceTests.cs`: 2,000 parameters and 50 versions open in under 2 s (SC-005)
- [ ] T044 [P] [US3] Comparison tests in `Tests/Archives/VersionComparerTests.cs`: scenario 5, every difference kind, `hex` values, items unknown to the description, order of the result (FR-036)

### Implementation for User Story 3

- [ ] T045 [P] [US3] Create `ValueVersion`, `ValueOrigin`, `UnreadReason`, `DeviceIdentity`, `ConnectionData` in `Core/Archives/`; `ValueVersion.values`, `ValueVersion.unread` and `ValueVersion.origin` as in `data-model.md`, and `ValueVersion.complete` by its rule "Completeness"
- [ ] T046 [P] [US3] Implement `JsonWriter` in `Core/Text/JsonWriter.cs` with the escapes of research R-2
- [ ] T047 [P] [US3] Implement `JsonNodeReader` (strictness check over `YamlNodeReader`) in `Core/Text/JsonNodeReader.cs`
- [ ] T048 [US3] Implement `VersionReader` and `VersionWriter` in `Core/Archives/`; the writer applies `data-model.md` "Secrets" through `includeSecrets` (depends on T045–T047)
- [ ] T049 [P] [US3] Implement `ZipDirectory` (end record, central directory, CRC-32, flags) in `Core/Archives/ZipDirectory.cs` and `Core/Archives/Crc32.cs`
- [ ] T050 [US3] Implement `SafeZipReader` in `Core/Archives/SafeZipReader.cs`: names, counted sizes, CRC comparison, problems instead of exceptions (depends on T049)
- [ ] T051 [P] [US3] Implement `FileReplacer` (`MoveFileEx`) in `Core/Archives/FileReplacer.cs` behind a small interface, so that tests can simulate failures
- [ ] T052 [US3] Implement `ParameterArchive` `Create`, `Open`, `AddVersion` in `Core/Archives/ParameterArchive.cs` by the reading and saving steps of [contracts/archive.md](contracts/archive.md); assign `ValueVersion.sequence number` as in `data-model.md` (depends on T048, T050, T051)
- [ ] T053 [US3] Implement `VersionComparer` and `VersionDifference` in `Core/Archives/VersionComparer.cs` by `data-model.md` "Comparison" and `VersionDifference.kind` (depends on T045)
- [ ] T054 [US3] Create the reference archive `Tests/Fixtures/Archives/format-1.dpar` once with the finished code, mark `*.dpar` as binary in `.gitattributes`, and check its known values in `Tests/Archives/CompatibilityTests.cs`; the file is never regenerated (depends on T052)

**Checkpoint**: quickstart scenarios 6, 7, 8, 10, 11 and 12 pass.

---

## Phase 6: User Story 4 - Parameters with subparameters (Priority: P2)

**Goal**: data sets and blocks, one level deep, with inheritance.

**Independent Test**: parameters without, with uniform and with differing subparameters give the right
items and values.

### Tests for User Story 4

- [ ] T055 [P] [US4] Tests in `Tests/Descriptions/SubparameterTests.cs`: scenarios 1–3; all three forms of `sub`; address step past 65535; own unit removes inherited options; `[*]` in limits; brackets in numbers refused; second level refused; values saved and opened by item
- [ ] T056 [P] [US4] Create `Tests/Fixtures/Devices/block.yaml`, extend `converter.yaml` with motor sets, and add bad fixtures for unknown set, duplicate and nested subparameters

### Implementation for User Story 4

- [ ] T057 [US4] Read `sets` and the three forms of `sub` in `Core/Descriptions/SubparameterReader.cs`, creating `data-model.md` `Item.key` for each subparameter, with the address step through `IInterfaceType` (depends on T028)
- [ ] T058 [US4] Implement inheritance in `Core/Descriptions/PropertyInheritance.cs` by `data-model.md` "Inheritance" and `Item.effective properties` (depends on T057)
- [ ] T059 [US4] Support `[*]` in `Core/Descriptions/ReferenceChecker.cs` and `Core/Values/LimitResolver.cs`, and expose containers with their items for the nested table in `Core/Descriptions/DeviceDescription.cs` (FR-025) (depends on T058)

**Checkpoint**: the three kinds of devices of SC-001 are read.

---

## Phase 7: User Story 5 - Quick reconnection data (Priority: P2)

**Goal**: ordered connection attempts from the saved data, then from the description.

**Independent Test**: lists of present adapters give the expected order of attempts.

### Tests for User Story 5

- [ ] T060 [P] [US5] Tests in `Tests/Interfaces/ConnectionPlannerTests.cs`: same adapter on another port, absent, without serial number, two equal adapters, Modbus TCP, no saved data, saved interface missing in the description; identity comparison (scenario 3) with the saved device, `match` and the firmware range, including 1.9 and 1.10

### Implementation for User Story 5

- [ ] T061 [P] [US5] Create `AdapterInfo` and `ConnectionAttempt` in `Core/Interfaces/`
- [ ] T062 [US5] Implement `ConnectionPlanner` in `Core/Interfaces/ConnectionPlanner.cs`, attempts produced lazily and without duplicates, by the selection rule of [contracts/values-json.md](contracts/values-json.md) (depends on T061)
- [ ] T063 [US5] Implement `IdentityComparer` (match, mismatch with details, cannot be determined) against the saved identity and the description in `Core/Interfaces/IdentityComparer.cs`, by `data-model.md` "Firmware order"

**Checkpoint**: all stories work.

---

## Phase 8: Polish & Cross-Cutting Concerns

- [ ] T064 [P] Random damage test in `Tests/Archives/RobustnessTests.cs`: fixed seeds, changed bytes in YAML, JSON and ZIP; no exception from content, bounded time (SC-006)
- [ ] T065 [P] Contract example test in `Tests/Descriptions/ContractExampleTests.cs`: the smallest description in [contracts/device-description.md](contracts/device-description.md) is read without problems
- [ ] T066 [P] Create `README.md` in English: purpose, state, build, how to describe a device, link to the contracts
- [ ] T067 [P] Create `.github/workflows/ci.yml`: build with warnings as errors and test on Windows
- [ ] T068 Review the message texts in `Core/Resources/Messages.*.resx` for meaning in all six languages
- [ ] T069 Run every scenario and manual check of [quickstart.md](quickstart.md) and record what was not run

---

## Dependencies & Execution Order

- **Setup → Foundational → stories → Polish.**
- **US1** needs only Phase 2. **US2** needs the model of US1. **US3** needs US1 (the description in the
  archive) and not US2. **US4** needs US1, and T059 also needs `LimitResolver` (T037) of US2; its save and
  open test needs US3. **US5** needs the interfaces of US1 and `ConnectionData` (T045) of US3.
- Recommended order: US1 → US2 → US3 → US4 → US5. US2 and US3 can be done in parallel.
- Shared files: `ReferenceChecker.cs` (T030, T039, T059) and `LimitResolver.cs` (T037, T059) are changed
  in this order, never in parallel.

## Parallel Examples

```text
Phase 2:  T006 T007 T008 T009, then T010 T011 T014 T015
US1:      T017 T018 T019 T020 T021 T022, then T023 T024 T025
US2:      T031 T032 T033 T034
US3:      T040 T041 T042 T043 T044, then T045 T046 T047 T049 T051
US4:      T055 T056
US5:      T060 T061
Polish:   T064 T065 T066 T067
```

## Implementation Strategy

1. **MVP**: Phases 1–3. A person can write a description and gets all mistakes with positions.
2. Add US2, then US3: together with US1 this is the complete base for a first screen and for backup.
3. Add US4 before describing real frequency converters, and US5 before the communication feature.
4. Stop at each checkpoint, run all tests, commit.
