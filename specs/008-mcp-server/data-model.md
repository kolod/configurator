# Data Model: MCP Server in the Main Program

## AgentAccessSettings

In `Configurator.ini`, lines beginning with `agent`. A value that cannot be used counts as missing.

| Field | Rule | Default |
|-------|------|---------|
| `Functions` | set of `interfaces`, `files`, `search`, `read`, `write`, `change-files` | empty |
| `Kind` | `direct`, `bridge` | `direct` |
| `Address` | 127.0.0.1 or a private IPv4 address of this computer | 127.0.0.1 |
| `Port` | 1–65535 | 47505 |
| `Token` | 32 random bytes, encrypted by Windows | made at the first need; a new one at the request of the person |
| `Identity` | certificate and private key, encrypted by Windows; new if `Address` is not in it | made at the first need |
| `BridgeHost`, `BridgePort` | as for a router; 1–65535 | empty, 47503 |
| `BridgeKey` | form of the router key, encrypted by Windows; kept in the file only if wanted (`KeepsBridgeKey`), otherwise until the program ends | empty |
| `Folder` | for new files and backups; not the folder of descriptions, none inside or above it | `agent` beside the program |
| `LogFolder` | any folder | `agent-log` beside the program |
| `IsNoticeAccepted` | the notice of FR-048 | false |

That access is on is **not** saved (FR-001).

## AccessState

`Off` → `Starting` → `Waiting` (direct: port open; bridge: connected to it, or calling) → `Off`. With it: failure, agents with name and last request, present work, open proposal, whether the log works.

Failures (FR-016): `PortInUse`, `AddressNotAvailable`, `BridgeNotReachable`, `WrongKey`, `BridgeBusy`, `VersionNotSupported`, `ConnectionLost`, `NotProtected`, and `Other` with the code of Windows, for example for a reserved port. `PortInUse`, `AddressNotAvailable` and `Other` end the access; after the others it calls again, and the failure is shown until the bridge is connected.

With the bridge the state also has its name and version. Everything that ends the network connection ends the sessions, their running work and their open proposal; what a person has confirmed goes on. A bridge that says that its key was replaced gives `WrongKey` at once.

## AgentSession

| Field | Rule |
|-------|------|
| `Number` | 32 random bytes; only answers to `initialize` create one |
| `AgentName`, `AgentVersion` | at most 100 characters, one line, without control characters; told by the agent, so not proven |
| `Version` | of MCP |
| `UsedIds` | numbers of requests that came; the last 10,000 |
| `Proposals` | of this session, with their results; the last 100 |

At most 16; a further one replaces the one that has been silent longest and has no open proposal. It ends as told in the assumptions of the [spec](spec.md#assumptions); its running work and open proposal end with it.

## Proposal

| Field | Rule |
|-------|------|
| `Number` | counts up while the program runs |
| `Kind` | `device-changes`, `file-values`, `file-description` |
| `Changes` | 1–200; each item once |
| `Reason` | 1–2,000 characters, shown as plain text |
| `Arrived`, `Expires` | 10 minutes apart, also while the dialog is open; counts until the confirmation. When the list is shown again after it, at least 2 minutes are left |
| `State` | below |
| `Results` | for each change, with present value and cause: `written` (`WriteState.Written`), `not-written` (`NotAttempted`, `Refused`), `different` (`Different`: the device holds another value), `not-verified` (`NotVerified`: accepted, cannot be read back), `unknown` (`Unknown`) |
| `Backup` | path and number of the version; never with secret values |
| `Cause` | `connection`, `permission`, `session`, `log`, `backup`, `values-changed`, `execution`; none for an end by a decision or the time |

```text
open ──► shown ──► confirmed ──► done
  │        │  ▲        │
  │        │  └────────┤ present values differ: shown again (cause `values-changed`)
  │        │           └──► failed (nothing written; cause)
  └────────┴──► refused | withdrawn | expired | cancelled (device, file, permission or session changed)
```

If the dialog is closed without a decision, `shown` becomes `open` again. That the copy is incomplete is decided in the list, before the confirmation. `done` means that writing began; only `Results` tells how it ended. Nothing leads back from an end. One proposal in the whole program is `open`, `shown` or `confirmed`.

**Refused before the person is asked**: function missing; log not writable; another one open; unknown, read-only, secret or measured item; value invalid or not determinable; condition not met; present value unknown; nothing to change; other model; reading failed.

## FileChangePlan

| Field | Rule |
|-------|------|
| `Kind` | `values`, `description` |
| `Path` | the open file |
| `File` | the archive as it was shown, internal; it knows its SHA-256, and another content on the disk at saving is refused |
| `BaseVersion` | an existing version; only for `values` |
| `Values` | 1–200 changed raw values with the one before, valid, none of a secret item; only for `values` |
| `Description` | valid text, same device id, `verified: false`, `agent: true`; only for `description` |
| `Lines` | changed lines of the description with two around each change, not empty; only for `description` |
| `Losses` | protections taken away: item or part, kind, before, after; each needs a decision; empty for `values` |
| `Missing` | values of the base version that the new one will not have: secret ones, and those that the description does not have; needs one decision if it is not empty; only for `values` |

`Confirm(decisions)` gives a `FileConfirmation` only with all needed decisions; it can be used once.

## Additions to existing entities

| Entity | Addition |
|--------|----------|
| `ChangeKind` | `Proposal`: copy required and not to be declined; exclusions by marks can be chosen one by one |
| `ValueVersion` | `Agent`: name of the agent or null |
| `DeviceInfo` | `IsFromAgent`: field `agent` |

## Tests of the rules

Without another name the tests are in `Configurator.Core.Tests`. Each rule was broken in a temporary copy, and the tests named here failed (T068).

| Rule | Where it is tested |
|------|--------------------|
| every tool with each of the 64 sets of functions | `Agents/PermissionTests` |
| FR-024 | `ConfirmationTests`: no path to a write or to a change of a file besides the known ones, the agents' part cannot confirm, each confirmation works once; `Agents/ProposalTests` and `FileProposalTests`: only for the list that was shown |
| FR-025 | main program: `ProposalDialogTests`, `FileProposalDialogTests`: what is shown, "Refuse" is preselected, Esc decides nothing, nothing can be confirmed after the end |
| FR-026 | `Communication/ProposalPlanTests`, `Agents/ProposalTests`: all reasons together, marked items only by choice |
| FR-027 to FR-029 | `Agents/ProposalTests`: each state and end; other values; waiting; each result |
| FR-030 | `Agents/ProposalTests`: a repeated request, a cut connection; `McpEndpointTests`: unknown session, used number |
| FR-031 | `Communication/ProposalExecutionTests`: nothing but the changes is sent; `Agents/DeviceToolTests`: no tool has an argument for a command |
| FR-032, FR-034 | `ProposalPlanTests`, `ProposalExecutionTests`: cannot be declined, comes first, without it nothing is written |
| FR-033 | `Agents/ProposalTests`: open file, other device, values and edits that are not saved; no secret value in it |
| FR-035, FR-036, FR-036a | `Workspaces/FileChangeTests`, `Agents/FileProposalTests`: only as shown, after a copy of the whole file, older versions unchanged |
| FR-036b, FR-036c | `Agents/FileCreationTests`, `AgentAccessSettingsTests`: names, folder, existing files, number and size, mistakes with their place |
| FR-036d | `Descriptions/ProtectionComparerTests`; `FileChangeTests`: marks, each decision; main program: `FileProposalDialogTests`, a box for each, the note in every dialog before a write |
| FR-038, FR-039: reading of files; no other file can be reached | `Agents/FileToolTests` |
| FR-040, FR-042 | `Agents/SecretTests`: a device whose secret values are unmistakable texts; keys in requests, also replaced ones |
| FR-043 | `Agents/ProposalTests`, `FileProposalTests`, `LoggedRunTests`: without the log nothing is changed |

Three checks can be removed without a failing test, because another one comes before them: `Proposals.Add` with an open proposal (`ProposalTools` refuses it), `Proposals.Check` for another device with an unbroken connection (a connection ends before the next one begins), and `NewFiles.Create` for a description with mistakes (`FileTools.ReadText` refuses it). They stay as a second line.
