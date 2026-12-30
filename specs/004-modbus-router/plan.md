# Implementation Plan: Modbus RTU through a Router

**Branch**: `004-modbus-router` | **Date**: 2026-12-29 | **Spec**: [spec.md](./spec.md)

## Summary

A second program, the router, passes the requests of the main program on to a serial line at another place. The master of feature 002 is divided where the line begins: pauses, waiting and collecting can now run in the router, while planning, judging and all safety rules stay in the main program and
do not change. Both programs exchange messages in the form of Modbus TCP inside TLS 1.2, and prove a common key to each other with SCRAM-SHA-256-PLUS. The router is recognised by a harmless request; anything else is used as a converter of another manufacturer with a limited set of functions,
whose kind follows from the answers.

## Technical Context

**Language/Version**: C# 7.3, .NET Framework 4.8 (`net48`)

**Primary Dependencies**: only the class library: `SslStream`, `CertificateRequest`, `Rfc2898DeriveBytes`, `HMACSHA256`, `ProtectedData` (`System.Security`), Windows Forms. No new package

**Storage**: `connection.route` in versions; `Configurator.ini`; new `ConfiguratorRouter.ini` beside the router

**Testing**: xUnit, `net48`; simulated lines of feature 002 and 003, a simulated network over real local connections that delays, splits and cuts; simulated converters

**Target Platform**: Windows 7 SP1, 8.1, 10, 11 (x86 and x64)

**Project Type**: two portable desktop applications with a common library

**Performance Goals**: at most 25% more time than directly in a local network (SC-002); loss noticed within 10 s; router recognised within 3 s

**Constraints**: each program one file under 5 MB; no administrator rights; no own cryptography; a request at most once on the line; six languages

**Scale/Scope**: 39 functional requirements; one router, one line and one device at a time; one new program with one window, one dialog extended

## Constitution Check

*GATE: passed before Phase 0 with constitution 1.1.0; re-checked after Phase 1.*

| Principle | Result after the design |
|-----------|--------------|
| I. Equipment Safety First | Pass: the only way to a write is still `Confirmation` and `ChangeExecutor`. The confirmation names router and line. The router sends nothing of its own, never repeats, and refuses late requests by its own clock (R-6). A lost connection makes a write "unknown", as every port error does now. What a converter cannot guarantee is a decision before the write and stands in the report (R-12) |
| II. Faithful, Versioned Archives | Pass: one optional field; earlier files stay valid, earlier builds open new files with a warning; the key is never saved in an archive |
| III. Universal by Description | Pass: descriptions do not change; the way to the line is a transport and unknown to protocol and description |
| IV. Portable & Compact | Pass with one deviation, see Complexity Tracking. Two single files; network ports only by a command; protection cannot be switched off; established methods only (R-1) |
| V. Windows 7 – 11 | Pass: TLS 1.2 is asked for explicitly. The console entry of the manifest works only from Windows 11 24H2; before that a console window appears for a moment (R-13). On Windows 7 SP1 the protected connection was tried within one computer, see [quickstart.md](quickstart.md); both programs still have to be |
| VI. English-First, Localized UI | Pass: own text tables of the router in six languages; arguments and exit codes independent of the language |
| VII. Test-Verified | Pass: every case named by the principle has a scenario in [quickstart.md](quickstart.md) |
| VIII. Simplicity | Pass: one line at a time, no service, no search in the network, no server in the middle, no settings of converters; an existing class is divided instead of written twice |

## Project Structure

### Documentation (this feature)

```text
specs/004-modbus-router/
├── spec.md, plan.md, research.md, converters.md, data-model.md, quickstart.md
├── checklists/requirements.md
├── contracts/
│   ├── router-exchange.md     # messages, for builders of other routers
│   ├── routes-api.md          # library surface
│   ├── router-program.md      # window, command line, exit codes
│   └── screens.md             # changes in the main program
└── tasks.md                   # created by /speckit-tasks
```

### Source Code (repository root)

```text
src/Configurator.Core/
├── Communication/
│   ├── ILine.cs, SerialLine.cs          # new: the part at the line, taken from ModbusMaster
│   ├── Modbus/ModbusMaster.cs           # keeps repetitions, judging, echo, record
│   ├── DeviceFinder.cs, DeviceSession.cs  # open a line by the adapter; converters
│   ├── ChangePlan.cs, ChangeReport.cs, Confirmation.cs, DeviceText.cs  # decision and words for converters
│   └── Ports/PortFailure.cs             # + ConnectionLost, RouterStopped
├── Routing/                             # new
│   ├── Route.cs, RouterKey.cs, RouteFailure.cs, RouteIdentity.cs
│   ├── RouterMessage.cs, Scram.cs, RouterCertificate.cs, ProtectedStream.cs
│   ├── RouteConnection.cs, RouteWaiter.cs, RouteReceiver.cs, RouteCaller.cs, ReachableAddresses.cs, RouterLine.cs      # main program
│   ├── ConverterConnection.cs, ConverterLine.cs, ConverterStream.cs, ModbusTcp.cs, NetworkChannel.cs, Recognition.cs  # foreign converters
│   └── RouterHost.cs, RouterSettings.cs, RouterStatus.cs, RouterCommandLine.cs, AdapterMemory.cs   # router
├── Interfaces/ConnectionAttempt.cs, SearchPlan.cs             # AdapterInfo.Route; two kinds of one converter
├── Archives/ValueVersion.cs, VersionReader.cs, VersionWriter.cs   # connection.route
├── Workspaces/Workspace.cs, DeviceWorker.cs, ConnectionRequest.cs, SearchRequest.cs, ProgramSettings.cs
├── Text/SettingsFile.cs                 # new: the ini file of both programs
└── Resources/Messages*.resx, Device*.resx
src/Configurator.App/
├── Controls/RoutePanel.cs               # new: the part of the dialog for the route
├── Controls/SourceNames.cs, PlanGrid.cs
├── Forms/ConnectionDialog.cs, MainForm.cs, WritePlanDialog.cs, WriteReportDialog.cs, FramesWindow.cs, IDialogs.cs
└── Resources/App*.resx
src/Configurator.Router/                 # new: ConfiguratorRouter.exe
├── Program.cs, CommandLine.cs, ConsoleEnd.cs, RouterForm.cs, QuestionForm.cs, StatusText.cs, NativeMethods.cs, app.manifest
├── Resources/App*.resx                  # own tables
└── (links: LocalizedForm, UiFont, AppText, EmbeddedLibraries, ErrorDialog, TextDialog, QuestionDialog)
tests/Configurator.Core.Tests/Routing/   # exchange, protection, faults, converters
tests/Configurator.App.Tests/            # dialog, texts
tests/Configurator.Router.Tests/         # new: window, command line, single file
.github/workflows/ci.yml                 # third test project
```

**Structure Decision**: the exchange is in the common library, because both ends and their tests need it. The router is a project of its own, so that it carries no device descriptions and none of the windows that write. It has its own test project, since both programs contain the linked files under the same names.

## Order of the Work

1. Divide `ModbusMaster`, with all existing tests unchanged. Only this step touches the present way to a device.
2. Messages, key, SCRAM, certificate, protected connection. The check on Windows 7 can and should be made right after this step.
3. Story 1 with a router on the command line in its simplest form, then stories 2, 3, 4 and 5.

## Consequences for Features 001 to 003

| Document | Change, together with the code |
|----------|--------|
| 001 `contracts/values-json.md`, `contracts/core-api.md` | `connection.route`; the sentence that the program does not connect over a network |
| 002 `contracts/modbus-exchange.md`, `contracts/device-api.md` | which part runs where; the new kinds of failure |
| 003 `contracts/screens.md`, `contracts/workspace-api.md`, `data-model.md` | references to this feature; `GetAdapters`, `AdapterInfo.Route` |
| README | the second program, a table of the ways to connect |

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| IV: a program must not leave files outside its folder. The router puts a temporary key into the key store of the user (a small file in the profile) and removes it at the end; if it is killed, the file stays until the next start | Windows does not accept a TLS server key that is only in memory (trial, R-3) | A built-in key is public, so somebody in between could not be recognised; TLS with a common key needs a large library |
