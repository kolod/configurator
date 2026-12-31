# Implementation Plan: MCP Bridge

**Branch**: `007-mcp-bridge` | **Date**: 2026-12-31 | **Spec**: [spec.md](./spec.md)

## Summary

A third program, the bridge, joins two network connections. On the outer port the MCP server calls; there the bridge uses TLS 1.2 and the mutual proof of a common key, both taken over from the router. On the agent port the bridge is an HTTPS server
with a certificate of its own and a secret token, as the MCP specification defines for the network. Each HTTP exchange of the agent goes to the MCP server as one numbered call, with its answer in as many parts as needed. The bridge does not interpret MCP, so
it does not depend on the version of that protocol. On request it asks the internet router for port forwarding by UPnP. The trust of Claude Code in the certificate, the greatest risk, was tried and works ([research.md](research.md), R-1).

## Technical Context

**Language/Version**: C# 7.3, .NET Framework 4.8 (`net48`)

**Primary Dependencies**: only the class library: `SslStream`, `CertificateRequest`, `ProtectedData`, `HttpWebRequest`, `XmlReader`, sockets, Windows Forms. No new package

**Storage**: `ConfiguratorBridge.ini` and `ConfiguratorBridge.pem` (the public certificate) beside the program

**Testing**: xUnit, `net48`; simulated MCP server, agent and internet router over real local connections that delay, split and cut

**Target Platform**: Windows 7 SP1, 8.1, 10, 11 (x86 and x64)

**Project Type**: portable desktop application with a window and a command line, with the common library

**Performance Goals**: at most 50 ms more for a request in 95% of the cases; a loss noticed within 10 s

**Constraints**: one file under 5 MB; no administrator rights, so no `HttpListener`; no own cryptography; a request at most once to the MCP server; content neither shown nor saved; six languages

**Scale/Scope**: 36 functional requirements; one MCP server, several agent sessions, at most 32 calls at a time; one program with one window

## Constitution Check

*GATE: passed before Phase 0 with constitution 1.2.0; re-checked after Phase 1.*

| Principle | Result after the design |
|-----------|--------------|
| I. Equipment Safety First | Pass: the bridge has no way to a device. It passes each request on once and never repeats it; after a loss the agent is told that the result is unknown (R-5). Confirmation by a person belongs to the MCP server, which is a later feature; [bridge-exchange.md](contracts/bridge-exchange.md) says that it must not rely on the bridge |
| II. Faithful, Versioned Archives | Not concerned |
| III. Universal by Description | Pass: nothing about devices is in the bridge |
| IV. Portable & Compact | Pass with one deviation, see Complexity Tracking. Ports open only by a command; UPnP off by default, only for the outer port, limited in time (R-6); both connections always protected; the agent port is local by default |
| V. Windows 7 – 11 | Pass: the same means as the router, whose protected connection was tried on Windows 7. The agent port still has to be tried there |
| VI. English-First, Localized UI | Pass: own text tables in six languages. Failures sent to an agent and generated settings are always English |
| VII. Test-Verified | Pass: every case named by the principle has a scenario in [quickstart.md](quickstart.md) |
| VIII. Simplicity | Pass: MCP is not interpreted, so there is one way for all its versions. No MCP server, no public server in the middle, no language model |

## Project Structure

### Documentation (this feature)

```text
specs/007-mcp-bridge/
├── spec.md, plan.md, research.md, data-model.md, quickstart.md
├── checklists/requirements.md
├── contracts/
│   ├── bridge-exchange.md     # outer port, for builders of the MCP server
│   ├── agent-port.md          # HTTPS for the agent, generated settings
│   └── bridge-program.md      # window, command line, exit codes
└── tasks.md                   # created by /speckit-tasks
```

### Source Code (repository root)

```text
src/Configurator.Core/
├── Bridging/                            # new
│   ├── BridgeHost.cs                    # joins both sides; state and numbers
│   ├── BridgeMessage.cs, BridgeStream.cs  # messages; TLS and proof on the outer port
│   ├── CallerPlaces.cs                  # who has to make room at either port
│   ├── ServerReceiver.cs, ServerConnection.cs, ServerCall.cs  # callers without a proof; the one MCP server; one call and its answer
│   ├── AgentListener.cs, HttpReader.cs, HttpWriter.cs, AgentAccess.cs  # HTTPS; checks before anything is passed on
│   ├── AgentExchange.cs, EventParts.cs  # one request and its answer or failure; only whole events of a stream
│   ├── BridgeCertificate.cs, AgentToken.cs, AgentSettings.cs           # identity, token, generated settings
│   ├── PortForwarding.cs, InternetRouter.cs                            # when to forward; UPnP itself
│   └── BridgeSettings.cs, BridgeStatus.cs, BridgeFailure.cs, BridgeTimes.cs, BridgeCommandLine.cs
└── Routing/
    ├── KeyContainer.cs, Protection.cs   # new: what router and bridge have in common
    ├── RouterCertificate.cs             # key container moved to KeyContainer.cs, prefix as a parameter
    ├── ProtectedStream.cs               # time limit and strength check moved to Protection.cs
    └── RouteWaiter.cs                   # listens also on one given address
src/Configurator.Bridge/                 # new: ConfiguratorBridge.exe
├── Program.cs, CommandLine.cs, BridgeForm.cs, AgentSettingsForm.cs, StatusText.cs, app.manifest
├── Resources/App*.resx                  # own tables
└── (links: the common files of the window as in the router; ConsoleEnd, NativeMethods, QuestionForm of the router)
tests/Configurator.Core.Tests/Bridging/  # exchange, HTTP, protection, faults, UPnP
tests/Configurator.Bridge.Tests/         # new: window, command line, single file
.github/workflows/ci.yml                 # fourth test project, beside the others at the same time
Configurator.slnx, README.md
```

**Structure Decision**: as with the router, the exchange is in the common library and the program is a project of its own with its own tests. The calling side is written only in the tests, from the contract alone (FR-006); the later feature takes the contract, not the test code.

## Order of the Work

1. Take the common parts out of `Routing`, with all existing tests unchanged. Only this step touches the router.
2. Outer port: messages, protection, one MCP server, loss.
3. Agent port: HTTPS, checks, calls, failures, loss of either side.
4. Generated settings (story 2); a simple command line makes stories 1 and 2 usable. Then the first use with a real Claude Code (quickstart, by hand), before window and UPnP are built.
5. Window (story 4), UPnP (story 3), complete command line (story 5).
6. Review of the protection, documents, README.

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| IV: a program must not leave files outside its folder. While the bridge runs, two keys are in the key store of the user (small files in the profile). They are removed at the end; after a kill they stay until the next start | Windows does not accept a TLS server key that is only in memory (004, R-3) | As in feature 004: a built-in key protects nothing, another TLS library is too large |
