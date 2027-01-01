# Implementation Plan: MCP Server in the Main Program

**Branch**: `008-mcp-server` | **Date**: 2026-12-31 | **Spec**: [spec.md](./spec.md)

## Summary

The main program offers 20 tools to agents by MCP, directly over HTTPS or by calling the bridge. Both ways end in one endpoint, and all tools act through the same `Workspace` as the window, so person and agent share one connection and one set of rules. The HTTPS server, the protection and the messages of the bridge are used again. What an agent wants to change is a proposal: it is
checked, shown in a bar, read again in full when the person opens it, and written only by the existing executor with a confirmation from the dialog, after a backup. Every request is in a log before it is carried out. Decisions with reasons: [research.md](research.md).

## Technical Context

**Language/Version**: C# 7.3, .NET Framework 4.8 (`net48`)

**Primary Dependencies**: only the class library and YamlDotNet as before. No new package

**Storage**: `Configurator.ini`, `ConfiguratorAgent.pem`, folders `agent` (new files, backups) and `agent-log` beside the program, or chosen ones; `.dpar` files

**Testing**: xUnit, `net48`; simulated device, agent and MCP bridge over real local connections; the real bridge in the same process

**Target Platform**: Windows 7 SP1, 8.1, 10, 11 (x86 and x64)

**Project Type**: portable desktop application with the common library

**Performance Goals**: the window reacts within 0.2 s; an answer without the device within 0.5 s; "Stop access" within 2 s

**Constraints**: one file under 5 MB (now 1.6 MB); no administrator rights; no write without a confirmation in the window; no secret value to an agent or into the log; six languages

**Scale/Scope**: 54 functional requirements; 20 tools; 16 sessions; one device and one open proposal at a time

## Constitution Check

*GATE: passed before Phase 0 with constitution 1.3.0; re-checked after Phase 1.*

| Principle | Result after the design |
|-----------|--------------|
| I. Equipment Safety First | Pass: `ChangeExecutor` stays the only writer and needs a `Confirmation`, which only the dialog obtains; the part for agents cannot make one, and a test checks it. Off after every start, visible in bar and title, ended with one click. Backup cannot be declined. One class gives values out and never a secret one (R-7, R-10) |
| II. Faithful, Versioned Archives | Pass: values from an agent are a further version; a description that would lose a stored value is refused; atomic saving as before (R-12). The new fields are optional, and earlier builds can read the files (R-11) |
| III. Universal by Description | Pass: tools know no device; new descriptions need no code |
| IV. Portable & Compact | Pass with one deviation, see Complexity Tracking. The port opens only by a command, for this computer by default, encrypted and authenticated without exception; the program never uses UPnP |
| V. Windows 7 – 11 | Pass: the same means as router and bridge. To be tried there before a release |
| VI. English-First, Localized UI | Pass: window in six languages; tools and log in English |
| VII. Test-Verified | Pass: [quickstart.md](quickstart.md) has a scenario for each rule, also for the direct connection |
| VIII. Simplicity | Pass: one form of MCP, one endpoint, no second way to the device. Files only as this principle permits. The log records the work of agents, not process values |

**Checklist for write paths** (workflow of the constitution): a review `checklists/safety.md` with Principle I is a task of the last phase; the parts that touch `ChangePlanner` and `ChangeExecutor` are reviewed before the tools use them.

## Project Structure

### Documentation (this feature)

```text
specs/008-mcp-server/
├── spec.md, plan.md, research.md, data-model.md, quickstart.md
├── checklists/requirements.md
├── contracts/
│   ├── mcp-tools.md      # what an agent can use
│   ├── agent-log.md      # form of the log
│   ├── screens.md        # menu, bar, dialogs
│   └── library-api.md    # surface for the window
└── tasks.md              # created by /speckit-tasks
```

### Source Code (repository root)

```text
src/Configurator.Core/
├── Agents/                               # new
│   ├── AgentServer.cs, AccessStatus.cs, AgentAccessSettings.cs
│   ├── McpEndpoint.cs, McpSession.cs, JsonTree.cs, JsonText.cs
│   ├── BridgeCaller.cs                   # the calling side of feature 007
│   ├── ToolCatalog.cs, DeviceTools.cs, FileTools.cs, ProposalTools.cs
│   ├── AgentValues.cs                    # the only way for values out
│   ├── Proposals.cs, NewFiles.cs
│   └── AgentLog.cs
├── Bridging/   AgentListener.cs, AgentSettings.cs, BridgeMessage.cs     # usable from both sides
├── Communication/  ChangePlan.cs, ChangePlanner.cs, ChangeExecutor.cs   # kind Proposal
├── Workspaces/ Workspace.cs, DeviceWorker.cs, ProgramSettings.cs, FileChangePlan.cs (new)
├── Archives/   ParameterArchive.cs, ValueVersion.cs, VersionReader.cs, VersionWriter.cs
└── Descriptions/  DescriptionReader.cs, ProtectionComparer.cs (new)
src/Configurator.App/
├── Forms/      AgentAccessDialog.cs, ProposalDialog.cs, FileProposalDialog.cs (new); WritePlanDialog.cs, MainForm.cs, IDialogs.cs
├── Controls/   AgentBar.cs (new)
├── (link)      AgentSettingsForm.cs, ClipboardText.cs of the bridge
└── Resources/App*.resx
tests/Configurator.Core.Tests/Agents/     # new
tests/Configurator.App.Tests/             # bar, dialogs, priority of the person
specs/001-device-file-format/contracts/   device-description.md, values-json.md, archive.md
README.md
```

**Structure Decision**: no new project. The logic is in the library, where it can be tested without a window; the window gets three dialogs and a bar.

## Order of the Work

1. Common parts: `AgentListener` with a parameter, both directions of `BridgeMessage`, JSON. All existing tests unchanged.
2. Endpoint, sessions, permissions, log, settings; `get_program_info` works directly.
3. Story 1: tools for reading, `ReadItems`, dialog of the access, bar. Then the first trial with a real Claude Code.
4. Story 4 is in step 2 with its form; here "Open log", limits and faults.
5. Story 2: kind `Proposal` in planner and executor with its review first, then proposals and their dialog.
6. Story 3: `BridgeCaller`, with the real bridge in the tests.
7. Story 5: descriptions, saved versions, new files, changes of the open file, comparison of protections.
8. Safety review, documents, README.

The log comes before the tools, because no tool may work without it.

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| IV: a program must not leave files outside its folder. While the direct port is open, one key is in the key store of the user. It is removed at the end; after a kill it stays until the next start | Windows does not accept a TLS server key that is only in memory (004, R-3) | As in features 004 and 007: a built-in key protects nothing, another TLS library is too large |
