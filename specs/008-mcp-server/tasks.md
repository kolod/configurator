---

description: "Task list for the MCP server in the main program"
---

# Tasks: MCP Server in the Main Program

**Input**: Design documents from `/specs/008-mcp-server/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: Included, because FR-050 and Principle VII of the constitution require them. Tests are written before the code of their phase and must fail first.

**Organization**: Tasks are grouped by user story. Story 4 comes before stories 2 and 3 of the same priority, because no write may happen without a complete log.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: the user story of [spec.md](spec.md)
- `Core/` means `src/Configurator.Core/`, `App/` means `src/Configurator.App/`, `Bridge/` means `src/Configurator.Bridge/`, `Tests/` means `tests/Configurator.Core.Tests/`, `AppTests/` means `tests/Configurator.App.Tests/`
- Every task that adds a visible text adds it in all six languages to `App/Resources/App*.resx` or `Core/Resources/*.resx` (FR-049). Tools and log are English only
- Tests with network connections use only the local computer and free ports, short times given from outside, and no fixed waiting. The four test projects run at the same time
- Fields are cited as `Entity.field` of the tables in [data-model.md](data-model.md)
- Whatever touches `ChangePlanner` or `ChangeExecutor` is reviewed with Principle I before a tool uses it

---

## Phase 1: Setup

- [X] T001 Take the binding to `BridgeSettings` and `AgentExchange` out of `Core/Bridging/AgentListener.cs`: address, port, token, identity, times and what to do with an admitted request become parameters; the bridge passes its own. All tests of `Tests/Bridging/` and `tests/Configurator.Bridge.Tests/` stay unchanged and pass (research R-2)
- [X] T002 [P] Complete `Core/Bridging/BridgeMessage.cs` with the messages that the calling side writes and reads, with tests byte by byte against [bridge-exchange.md](../007-mcp-bridge/contracts/bridge-exchange.md) in `Tests/Bridging/BridgeMessageTests.cs` (research R-4)
- [X] T003 [P] Make `Core/Bridging/AgentSettings.cs` and `Bridge/AgentSettingsForm.cs` usable with the values of either program (address, token, name and path of the certificate file, note about an existing variable) instead of `BridgeSettings`, and link the form and `Bridge/ClipboardText.cs` into `App/Configurator.App.csproj`; tests of the bridge unchanged (FR-014)

**Checkpoint**: the bridge works as before; the solution builds without warnings.

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: an agent can connect directly, ask for the version, and is refused everything else; every request is in the log

### Tests

- [X] T004 [P] Tests of JSON in `Tests/Agents/JsonTests.cs`: escapes and surrogate pairs, numbers, names that occur twice, depth, count and length limits, random bytes, answers without line breaks (research R-9)
- [X] T005 [P] Tests of the settings in `Tests/Agents/AgentAccessSettingsTests.cs`: defaults, every rule of the table, secrets only encrypted, another user of Windows, a file that cannot be read is not written over, other lines of `Configurator.ini` stay (FR-001, FR-002, FR-008)
- [X] T006 [P] Tests of the log in `Tests/Agents/AgentLogTests.cs`: every line of [contracts/agent-log.md](contracts/agent-log.md), order `request` before the action, new file by day and size, 100 MB limit with only own files deleted, two programs, disk full, token and key replaced, shortened answers (FR-041 to FR-044)
- [X] T007 [P] Create the simulated agent for MCP `Tests/Agents/SimulatedMcpAgent.cs` over the HTTPS client of `Tests/Bridging/SimulatedAgent.cs`, and the assembly `Tests/Agents/LocalAccess.cs` of agent, server, workspace and simulated device (FR-050)
- [X] T008 Tests of the endpoint in `Tests/Agents/McpEndpointTests.cs`: every line of the table "MCP" in [contracts/mcp-tools.md](contracts/mcp-tools.md), unknown sessions, a request number used twice, the 17th session, end by the agent, two versions, the fallback for a newer client (depends on T007; FR-030, research R-1)
- [X] T009 Tests of the direct port in `Tests/Agents/DirectAccessTests.cs`: the refusals of the bridge hold here too, no port before start and after stop, port in use, address not allowed, a new token ends connections, strangers cannot keep the agent out, no key container left (depends on T007; FR-009, FR-011 to FR-013, FR-015, FR-016)

### Implementation

- [X] T010 [P] Implement `Core/Agents/JsonTree.cs` and `Core/Agents/JsonText.cs` (depends on T004)
- [X] T011 [P] Implement `Core/Agents/AgentAccessSettings.cs`, reached by `ProgramSettings.Agents` in `Core/Workspaces/ProgramSettings.cs`, with the rules of [data-model.md](data-model.md) for `AgentAccessSettings.Functions`, `AgentAccessSettings.Kind`, `AgentAccessSettings.Address`, `AgentAccessSettings.Port`, `AgentAccessSettings.Token`, `AgentAccessSettings.Identity`, `AgentAccessSettings.BridgeHost`, `AgentAccessSettings.BridgePort`, `AgentAccessSettings.BridgeKey`, `AgentAccessSettings.Folder`, `AgentAccessSettings.LogFolder` and `AgentAccessSettings.IsNoticeAccepted` (depends on T005)
- [X] T012 [P] Implement `Core/Agents/AgentLog.cs` (depends on T006; research R-14)
- [X] T013 [P] Implement `Core/Agents/AccessStatus.cs` with the states and failures of `AccessState` in [data-model.md](data-model.md)
- [X] T014 Implement `Core/Agents/McpSession.cs` with `AgentSession.Number`, `AgentSession.AgentName`, `AgentSession.AgentVersion`, `AgentSession.Version` and `AgentSession.UsedIds` as in [data-model.md](data-model.md), and `Core/Agents/McpEndpoint.cs`: JSON answers and event streams, progress, signs of life, cancellation (depends on T008, T010; research R-1, R-5)
- [X] T015 Implement `Core/Agents/ToolCatalog.cs`: the one table of all 20 tools with arguments, functions and descriptions, the check of the function before the arguments, the log around every call, and `get_program_info` (depends on T011, T012, T014; FR-003, FR-004). Only tools that exist are registered; each later task that makes one adds it
- [X] T016 Implement `Core/Agents/AgentServer.cs` as in [contracts/library-api.md](contracts/library-api.md): `Start` and `Stop` for the direct port, `SetFunctions`, `ReplaceToken`, `Status`, all on the thread of the window; writes `ConfiguratorAgent.pem` (depends on T001, T009, T013, T015; FR-005, FR-007)

**Checkpoint**: the simulated agent gets the version directly; every other tool answers `not-permitted`.

---

## Phase 3: User Story 1 - Let an agent read a device (Priority: P1) 🎯 MVP

**Goal**: an agent on the same computer finds and reads a device; the person sees it and can end it

**Independent Test**: values of the agent and of the window are equal, and the simulated device has received no write request

### Tests for User Story 1

- [X] T017 [P] [US1] Tests of the functions in `Tests/Agents/PermissionTests.cs`: every tool that the catalog has at the time, taken from it and not from a list in the test, with each of the 64 sets; a refused one sends nothing; a function taken away ends its running request (FR-004, FR-005, SC-003)
- [X] T018 [P] [US1] Tests of the tools in `Tests/Agents/DeviceToolTests.cs`: interfaces, also of a router that is open; search and connection with every argument; values equal to `RowValues`; reasons of missing values; pages; progress; cancellation from both sides; no argument for a network address, path or password; no write request (FR-018, FR-019, FR-022, FR-023, FR-031, SC-008)
- [X] T019 [P] [US1] Tests of secrets in `Tests/Agents/SecretTests.cs`: a device with unmistakable secret values, also as limit, default and in a condition; none in answers, log, failures or recorded traffic; key and token also not when the agent writes them into a text (FR-040, FR-042, SC-004)
- [X] T020 [P] [US1] Tests of working together in `Tests/Agents/TogetherTests.cs`: the person is connected, reads, has a dialog open, disconnects, opens another file; the agent waits, then `busy`; a command of the person ends a search or reading of the agent after the present request, but never a write; another description than that of the open file is refused; `disconnect_device` only for its own connection; stop during each operation (FR-007, FR-020, FR-021, SC-007)
- [X] T021 [P] [US1] Tests of `ReadItems` and `IsReserved` in `Tests/Workspaces/AgentReadingTests.cs`: read anew with dependencies, shown in the rows, cancelled, connection lost (research R-8)
- [X] T022 [P] [US1] Tests of the window in `AppTests/AgentAccessTests.cs`: off after every start, notice before the first start, each function, locked fields, warning for another address, new key, bar and title, "Stop access" without a question, no keyboard focus, reaction within 0.2 s; new dialog and bar added to `AppTests/LayoutTests.cs` (FR-001, FR-006, FR-046, FR-048, FR-049, SC-009)

### Implementation for User Story 1

- [X] T023 [US1] Add `ReadItems`, `IsReserved` and `YieldToPerson` to `Core/Workspaces/Workspace.cs` and the operation to `Core/Workspaces/DeviceWorker.cs` (depends on T021)
- [X] T024 [US1] Implement `Core/Agents/AgentValues.cs`, the only way for values, limits and texts of parameters to tools and log (depends on T019; research R-10)
- [X] T025 [US1] Implement `Core/Agents/DeviceTools.cs`: `list_interfaces`, `search_devices`, `get_connection`, `connect_device`, `disconnect_device`, `read_parameters` and `list_parameters` for the connected device, with the waiting for the person (depends on T016 to T018, T020, T023, T024)
- [X] T026 [P] [US1] Create `App/Controls/AgentBar.cs` as in [contracts/screens.md](contracts/screens.md) (FR-006, FR-047)
- [X] T027 [P] [US1] Create `App/Forms/AgentAccessDialog.cs` with functions, direct connection, folders, notice, and the form with the settings for the agent; add it to `App/Forms/IDialogs.cs` (FR-002, FR-009, FR-013, FR-014, FR-048)
- [X] T028 [US1] Join them in `App/Forms/MainForm.cs`: menu "Agents", bar, title, taskbar, `IsReserved` during commands and dialogs, commands that stay enabled and call `YieldToPerson` while an agent searches or reads, end at closing (depends on T022, T025 to T027)
- [X] T029 [US1] Try reading with the real Claude Code as in "By hand, as soon as reading works", steps 1 to 3 and 5, of [quickstart.md](quickstart.md); note results and versions there and correct [research.md](research.md) where it was wrong (depends on T028; needs the agreement of the user for the use of a model)

**Checkpoint**: story 1 is usable; nothing can be changed.

---

## Phase 4: User Story 4 - Check afterwards what the agent did (Priority: P2)

**Goal**: every request, decision and answer can be found afterwards

**Independent Test**: a known series of requests agrees with the log, also after an end by force

### Tests for User Story 4

- [X] T030 [P] [US4] Tests of whole runs in `Tests/Agents/LoggedRunTests.cs`: exactly one `request` with the right decision for each of a known series, interrupted ones, refused callers counted once a minute, changes of functions, sessions, log not offered by any tool (FR-041, FR-043, FR-045, SC-006)
- [X] T031 [P] [US4] Tests in `AppTests/AgentLogTests.cs`: "Open log", warning in the bar when it cannot be written, another folder chosen (FR-043, FR-044)

### Implementation for User Story 4

- [X] T032 [US4] Complete `Core/Agents/AgentServer.cs` and `Core/Agents/ToolCatalog.cs` with the lines `access`, `functions`, `session` and `refused`, of which `access` separates the numbers of one start from those of the next, and with the state "no log", in which reading goes on and changes are refused (depends on T030)
- [X] T033 [US4] Add "Open log", the choice of the folder and the warning to `App/Forms/MainForm.cs`, `App/Forms/AgentAccessDialog.cs` and `App/Controls/AgentBar.cs` (depends on T031, T032)

**Checkpoint**: the log is complete for everything that exists so far.

---

## Phase 5: User Story 2 - Change parameters proposed by an agent (Priority: P2)

**Goal**: a person confirms or refuses what an agent proposes; a backup comes first

**Independent Test**: confirm, refuse, ignore and withdraw proposals to the simulated device; registers, backup and answers agree

### Tests for User Story 2

- [X] T034 [P] [US2] Tests of the plan in `Tests/Communication/ProposalPlanTests.cs`: full reading and copy, copy not to be declined, every exclusion; a secret item is excluded on arrival and in the full plan, and a marked one is told as such and never taken as chosen because it was named; choice of single marked parameters, incomplete copy, a parameter without a present value (FR-026, FR-032, FR-034)
- [X] T035 [P] [US2] Tests of the execution in `Tests/Communication/ProposalExecutionTests.cs`: copy into an open file and into a new one, into a new one when the open file has unsaved changes, copy fails, a present value changed, device exchanged, cancelled and lost at every point, the backup restored afterwards (FR-028, FR-032, FR-033, SC-005, SC-010)
- [X] T036 [P] [US2] Tests of the new mark in `Tests/Archives/AgentMarkTests.cs`: field `agent` written, read, absent, too long; files with it in a reader without it give a warning (research R-11)
- [X] T037 [P] [US2] Tests of proposals in `Tests/Agents/ProposalTests.cs`: every state and transition of [data-model.md](data-model.md#proposal), each `WriteState` as its result, the time at a second showing, every reason to refuse before the person is asked, a second proposal, repeated requests, session cut before and after every message, no log, end of access (FR-024 to FR-030, SC-002, SC-010)
- [X] T038 [P] [US2] Complete `NoOtherPublicWayToAWrite` in `Tests/Communication/ConfirmationTests.cs`: nothing in `Configurator.Core.Agents` makes a confirmation, and only `AgentServer.Confirm` hands one on (FR-024)
- [X] T039 [P] [US2] Tests of the dialog in `AppTests/ProposalDialogTests.cs`: words of the agent as plain text, one box for each marked parameter, backup named, "Refuse" preselected, keys typed while it arrives, time runs out, Esc keeps it open, shown again after a change; added to `AppTests/LayoutTests.cs` (FR-025, FR-047)

### Implementation for User Story 2

- [X] T040 [US2] Add `ValueVersion.Agent` of [data-model.md](data-model.md) to `Core/Archives/ValueVersion.cs`, `Core/Archives/VersionReader.cs` and `Core/Archives/VersionWriter.cs`, show it in the list of versions in `App/Forms/MainForm.cs`, and complete `specs/001-device-file-format/contracts/values-json.md` (depends on T036)
- [X] T041 [US2] Add `ChangeKind.Proposal` of [data-model.md](data-model.md) to `Core/Communication/ChangePlan.cs` and `CheckProposal` and `PlanProposal` to `Core/Communication/ChangePlanner.cs`; neither uses the rule of `PlanChanges` that naming an item is choosing it (depends on T034; research R-7)
- [X] T042 [US2] Let `Core/Communication/ChangeExecutor.cs` save the copy of a proposal into an archive or a new file before the first write, and refuse to write without it; tell a needed restart for this kind too (depends on T035, T040, T041)
- [X] T043 [US2] Review T041 and T042 with every rule of Principle I and write the result into `specs/008-mcp-server/checklists/safety.md`; correct what it finds before the next task (depends on T042)
- [X] T044 [US2] Add `CheckProposal`, `PlanProposal` and the target of the copy to `Core/Workspaces/Workspace.cs` and `Core/Workspaces/DeviceWorker.cs` (depends on T043)
- [X] T045 [US2] Implement `Core/Agents/Proposals.cs` with `Proposal.Number`, `Proposal.Kind`, `Proposal.Changes`, `Proposal.Reason`, `Proposal.Arrived`, `Proposal.Expires`, `Proposal.State`, `Proposal.Results` and `Proposal.Backup` as in [data-model.md](data-model.md), and `AgentSession.Proposals` in `Core/Agents/McpSession.cs` (depends on T037)
- [X] T046 [US2] Implement `Core/Agents/ProposalTools.cs` with `propose_device_changes`, `get_proposal` and `withdraw_proposal`, `Proposal`, `Show`, `Confirm` and `Refuse` in `Core/Agents/AgentServer.cs`, and the lines `proposal`, `backup` and `write` of the log (depends on T038, T044, T045)
- [X] T047 [US2] Create `App/Forms/ProposalDialog.cs` from the common parts of `App/Forms/WritePlanDialog.cs`, which keeps its behaviour, and add it to `App/Forms/IDialogs.cs` (depends on T039, T041)
- [X] T048 [US2] Show an open proposal in `App/Controls/AgentBar.cs`, and join "Show", "Refuse", dialog and report in `App/Forms/MainForm.cs` (depends on T046, T047)
- [X] T049 [US2] Try a proposal with the real Claude Code and the simulated device, step 4 of [quickstart.md](quickstart.md), and note the result there (depends on T048; needs the agreement of the user for the use of a model)

**Checkpoint**: an agent can propose, only a person can write, and the former values are saved.

---

## Phase 6: User Story 3 - Work through the bridge (Priority: P2)

**Goal**: the same tools for an agent at another place

**Independent Test**: the same work directly and through the real bridge gives equal answers, requests to the device and log

### Tests for User Story 3

- [ ] T050 [P] [US3] Tests of the calling side in `Tests/Agents/BridgeCallerTests.cs` against `BridgeHost`: connection, wrong key, not reachable, busy, other version, somebody in between, key replaced, farewell, silence, 32 calls, cancellation, long bodies, times of the new calls, no port open (FR-010 to FR-012, FR-016)
- [ ] T051 [P] [US3] Tests of equality in `Tests/Agents/BothWaysTests.cs`: a list of all tools with their results, log and requests to the device, directly and through the bridge; a proposal while the bridge is lost (FR-017, SC-008)
- [ ] T052 [P] [US3] Tests of the choice in `AppTests/BridgeAccessTests.cs`: fields of each kind kept, key masked and kept only if wanted, each failure in words (FR-008, FR-010, FR-016)

### Implementation for User Story 3

- [ ] T053 [US3] Implement `Core/Agents/BridgeCaller.cs` from [bridge-exchange.md](../007-mcp-bridge/contracts/bridge-exchange.md) (depends on T002, T050)
- [ ] T054 [US3] Let `Core/Agents/AgentServer.cs` start either kind; a lost bridge ends the sessions and their proposals (depends on T051, T053)
- [ ] T055 [US3] Add the bridge to `App/Forms/AgentAccessDialog.cs` (depends on T052, T054)

**Checkpoint**: stories 1, 2 and 4 work the same way through the bridge.

---

## Phase 7: User Story 5 - Get help with files (Priority: P3)

**Goal**: an agent reads descriptions and saved versions, creates new parameter files and proposes changes of the open one

**Independent Test**: without a device, read, compare, create and propose; files, backups and the folder `devices` agree with what was confirmed

### Tests for User Story 5

- [ ] T056 [P] [US5] Tests of reading in `Tests/Agents/FileToolTests.cs`: descriptions of all places with problems, text in parts, secret defaults left out, saved versions, comparisons equal to those of the window, any other file refused (FR-038, FR-039, FR-040)
- [ ] T057 [P] [US5] Tests of creating in `Tests/Agents/FileCreationTests.cs`: every kind of wrong name and folder in research R-15, existing file, limits, missing marks, mistakes with line and column, values of secret items, no log, values given and from the device, nothing outside the folder (FR-036b, FR-036c, SC-005a)
- [ ] T058 [P] [US5] Tests of protections in `Tests/Descriptions/ProtectionComparerTests.cs`: each one of research R-13 taken away or changed, also by a new number at the same address; more marks are not reported (FR-036d)
- [ ] T059 [P] [US5] Tests of the changes in `Tests/Workspaces/FileChangeTests.cs`: new version, new description, stored value lost, other device id, unsaved edits, connected, file changed on the disk, backup fails, each step of saving interrupted, older versions unchanged (FR-035, FR-036, FR-036a, FR-037)
- [ ] T060 [P] [US5] Tests of the dialog in `AppTests/FileProposalDialogTests.cs`: differences, one box for each protection, secrets that would be lost, note after opening a file from an agent, source line; added to `AppTests/LayoutTests.cs` (FR-036d)

### Implementation for User Story 5

- [ ] T061 [P] [US5] Add `DeviceInfo.IsFromAgent` of [data-model.md](data-model.md) to `Core/Descriptions/DeviceDescription.cs` and `Core/Descriptions/DescriptionReader.cs`, and complete `specs/001-device-file-format/contracts/device-description.md` (research R-11)
- [ ] T062 [P] [US5] Implement `Core/Descriptions/ProtectionComparer.cs` (depends on T058)
- [ ] T063 [US5] Add `ReplaceDescription` to `Core/Archives/ParameterArchive.cs` and complete `specs/001-device-file-format/contracts/archive.md` (depends on T059)
- [ ] T064 [US5] Implement `Core/Workspaces/FileChangePlan.cs` with `FileChangePlan.Kind`, `FileChangePlan.Path`, `FileChangePlan.Hash`, `FileChangePlan.BaseVersion`, `FileChangePlan.Values`, `FileChangePlan.Description`, `FileChangePlan.Differences`, `FileChangePlan.Losses` and `FileChangePlan.NeededDecisions` as in [data-model.md](data-model.md), and its `FileConfirmation`, and `PlanFileValues`, `PlanFileDescription` and `Apply` with the backup in `Core/Workspaces/Workspace.cs` (depends on T061 to T063; research R-12)
- [ ] T065 [US5] Implement `Core/Agents/NewFiles.cs` (depends on T057, T061; research R-15)
- [ ] T066 [US5] Implement `Core/Agents/FileTools.cs`: `list_descriptions`, `get_description`, `list_parameters` for descriptions, `get_open_file`, `read_saved_values`, `compare_saved_versions`, `compare_with_device`, `create_file`; and `propose_file_values` and `propose_file_description` in `Core/Agents/ProposalTools.cs`, with the lines `file` and `backup` of the log (depends on T024, T046, T056, T064, T065)
- [ ] T067 [US5] Create `App/Forms/FileProposalDialog.cs`, add it to `App/Forms/IDialogs.cs`, and join it, the note after opening and the source line in `App/Forms/MainForm.cs`; "not verified, from an agent" also in the dialogs before a write (depends on T060, T062, T064, T066)

**Checkpoint**: all stories work; the folder `devices` is never changed.

---

## Phase 8: Polish & Cross-Cutting Concerns

- [ ] T068 [P] Break every rule of FR-024 to FR-036d and FR-040 once in a temporary copy and see that a test fails; add the missing tests in `Tests/Agents/`, and complete the table in [data-model.md](data-model.md#tests-of-the-rules) (SC-002)
- [ ] T069 [P] Check [contracts/mcp-tools.md](contracts/mcp-tools.md) and [contracts/agent-log.md](contracts/agent-log.md) with an agent and a reader of the log made from these documents alone, outside the repository; correct the contracts (FR-044, FR-050)
- [ ] T070 [P] Complete `AppTests/SingleFileTests.cs`: one file under 5 MB, no build path; run all tests in the 32-bit form too, and note the results in [quickstart.md](quickstart.md)
- [ ] T071 Complete the safety review `specs/008-mcp-server/checklists/safety.md` with Principles I, II, IV and VIII, both ways of connection, files, log and what remains (depends on T068, T069)
- [ ] T072 Describe the feature in `README.md`: access, functions, both connections, proposals, folders, log, warnings, contracts; the section "Bridge for agents" no longer says that it is of no use (depends on T071)
- [ ] T073 Manual checks with the user as in "By hand, before a release" of [quickstart.md](quickstart.md): real device, bridge on a second computer, Windows 7 SP1, firewall, SC-001; note the results there (depends on T072)

---

## Dependencies & Execution Order

- **Setup → Foundational → Story 1** in this order. T002 is needed only by story 3.
- **Story 4** needs story 1, so that there is something to record.
- **Story 2** needs stories 1 and 4: no write without the complete log.
- **Story 3** needs only story 1; its test of a proposal (T051) needs story 2.
- **Story 5** needs story 1; its proposals need T045 and T046 of story 2. Reading files (T056, first half of T066) does not.
- **Polish** needs all stories that shall be delivered.

`Core/Agents/AgentServer.cs`, `Core/Workspaces/Workspace.cs`, `App/Forms/MainForm.cs` and the text tables are changed in several stories, so tasks with these files run one after the other.

### Parallel Examples

- Phase 2: T004 to T007 together; then T010 to T013
- Story 1: T017 to T022 together; T026 and T027 beside T023 to T025
- Story 4: T030 and T031
- Story 2: T034 to T039 together
- Story 3: T050 to T052 together
- Story 5: T056 to T060 together; T061 and T062
- Polish: T068 to T070

## Implementation Strategy

- **MVP**: phases 1 to 3 (T001 to T029). An agent on the same computer reads and diagnoses; it can change nothing. Useful by itself and the least risk.
- **Then** story 4, story 2, story 3, story 5, each with its checkpoint, all tests and a commit after the agreement of the user.
- After T029 and T049 real agents have been tried; what they show may change research R-1, R-5, R-6 before more is built on it.
