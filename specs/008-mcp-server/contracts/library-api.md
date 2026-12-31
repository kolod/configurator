# Contract: Library Surface

Signatures are indicative; names and responsibilities are binding. The program uses only public members.

## New: `Configurator.Core.Agents`

| Member | Responsibility |
|--------|----------------|
| `new AgentServer(workspace, settings, catalog, program)` | public; belongs to the thread of the window |
| `AgentServer.Start()`, `Stop()` | access on and off; `Stop` returns at once, sends nothing more and closes the port within 2 s |
| `AgentServer.Status`, `Changed` | `AccessStatus` and its changes, on the thread of the window |
| `AgentServer.SetFunctions(set)`, `ReplaceToken()` | take effect at once |
| `AgentServer.Proposal` | the open one, or null |
| `AgentServer.Show(proposal)` | reads what the dialog needs; gives a `ChangePlan` or `FileChangePlan`, or null if the proposal has ended |
| `AgentServer.Confirm(proposal, confirmation)` | carries it out through `Workspace`; gives the report, or the new plan to show again |
| `AgentServer.Refuse(proposal)` | |
| `AgentAccessSettings` | from `ProgramSettings.Agents` |
| `AgentLog.GetNewest(folder)`, `ReadLast(path, length)` | file and last lines for "Show log" |
| `AgentAccessSettings.AddressText`, `GetAddresses()` | addresses as texts: the window has no types of the network |

Internal: `McpEndpoint`, `McpSession`, `ToolCatalog` (names, arguments and functions in one table), `Tools…`, `AgentValues`, `Proposals`, `AgentLog`, `BridgeCaller`, `JsonTree`, `JsonText`. None of them can make a `Confirmation` or `FileConfirmation`: a test looks for calls of `Confirm` from this namespace.

## Additions

| Member | Change |
|--------|--------|
| `Workspace.ReadItems(keys)` | reads the items and what they depend on anew, with progress and cancellation; shown like all values of the device |
| `Workspace.PlanProposal(values, include)` / `ChangePlanner.PlanProposal` | full reading and a plan of the kind `Proposal` |
| `Workspace.CheckProposal(values)` / `ChangePlanner.CheckProposal` | the light plan on arrival; excludes secret items and tells marked ones, unlike `PlanChanges` |
| `Workspace.Execute(confirmation, archive)` | for a proposal: the open file, or an `ArchiveTarget` for a new one |
| `ChangeExecutor.Execute` | requires a target for the copy for this kind too; creating a new file is a way to save the copy. A needed restart is told for this kind too |
| `Workspace.PlanFileValues`, `PlanFileDescription`, `Apply(fileConfirmation)` | changes of the open file |
| `Workspace.IsReserved` | set by the window during its commands and dialogs |
| `Workspace.YieldToPerson()` | ends a search or reading of an agent after the present request; no effect on a write or on work of the person |
| `Workspace.IsYielding`, `CanDoAfterYielding(command)` | whether an operation of an agent runs, and what the person can do because it gives way |
| `ParameterArchive.ReplaceDescription(expected, bytes)` | [research.md](../research.md) R-12; refuses if a stored value would be lost |
| `ProtectionComparer.Compare(old, new)` | R-13 |
| `AgentListener` | takes its port settings and what to do with an admitted request as parameters |
| `BridgeMessage` | also the messages that the calling side writes and reads |
| `ValueVersion.Agent`, `DeviceInfo.IsFromAgent` | R-11 |
