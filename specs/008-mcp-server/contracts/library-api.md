# Contract: Library Surface

Signatures are indicative; names and responsibilities are binding. The program uses only public members.

## New: `Configurator.Core.Agents`

| Member | Responsibility |
|--------|----------------|
| `new AgentServer(workspace, settings, catalog, program)` | public; belongs to the thread of the window |
| `AgentServer.Start()`, `Stop()` | access on and off; `Stop` returns at once, sends nothing more and closes the port within 2 s |
| `AgentServer.Status`, `Changed` | `AccessStatus` and its changes, on the thread of the window |
| `AccessStatus.Kind`, `Bridge`, `IsCalling` | the kind of connection; the bridge that is connected with what it tells about itself, or null; the bridge has still to be reached |
| `AgentAccessSettings.KeepsBridgeKey` | whether the key of the bridge is written to the file |
| `AgentServer.SetFunctions(set)`, `ReplaceToken()` | take effect at once |
| `AgentServer.Proposal` | the open one, or null |
| `AgentServer.Show(proposal)` | for a device: reads what the dialog needs; gives a `ChangePlan`, or null if the proposal has ended |
| `AgentServer.ShowFile(proposal)` | for the open file: the same with its `FileChangePlan`; ends the proposal if the file on the disk is another one now |
| `AgentServer.BackupFolder` | where the whole file is kept before an agent changes it |
| `AgentServer.Close(proposal)` | the person has closed the list without a decision |
| `AgentServer.GetTimeLeft(proposal)` | by the clock that never goes back |
| `AgentServer.Confirm(proposal, confirmation)` | carries it out through `Workspace`; gives a `ProposalOutcome` with the report, and with the new plan if it has to be shown again; without both the proposal has ended before. With a `FileConfirmation`: a `FileChangeResult`, or null if nothing was tried |
| `AccessStatus.LastFile`, `FileCount` | the files that agents have created during this access |
| `ProtectionComparer.Compare(before, after)` | what a description takes away; also for the message after opening a file |
| `AgentServer.Refuse(proposal)` | |
| `AgentAccessSettings` | from `ProgramSettings.Agents` |
| `AgentLog.GetNewest(folder)`, `ReadLast(path, length)` | file and last lines for "Show log" |
| `AgentAccessSettings.AddressText`, `GetAddresses()` | addresses as texts: the window has no types of the network |

Internal: `McpEndpoint`, `McpSession`, `ToolCatalog` (names, arguments and functions in one table), `Tools…`, `AgentValues`, `Proposals`, `AgentLog`, `BridgeCaller`, `JsonTree`, `JsonText`. None of them can make a `Confirmation` or `FileConfirmation`: a test looks for calls of `Confirm` from this namespace.

## Additions

| Member | Change |
|--------|--------|
| `Workspace.ReadItems(keys)` | reads the items and what they depend on anew, with progress and cancellation; shown like all values of the device |
| `Workspace.PlanProposal(values, agent)` / `ChangePlanner.PlanProposal` | internal; full reading and a plan of the kind `Proposal` |
| `Workspace.CheckProposal(values)` / `ChangePlanner.CheckProposal` | internal; the light check on arrival, without a plan that could be confirmed; excludes secret items and tells marked ones, unlike `PlanChanges` |
| `Workspace.Execute(confirmation, copy)` | `copy` is an `ArchiveTarget`, required for a proposal and only for it: the open file if it is of the same device and has no unsaved values, otherwise a new file |
| `ChangePlan.RequestedValues` | for showing the new values also of what is not going to be written |
| `ChangeExecutor.Execute` | requires a target for the copy for this kind too; creating a new file is a way to save the copy. A needed restart is told for this kind too |
| `Workspace.PlanFileValues`, `PlanFileDescription`, `Apply(fileConfirmation)` | changes of the open file |
| `Workspace.IsReserved` | set by the window during its commands and dialogs |
| `Workspace.YieldToPerson()` | ends a search or reading of an agent after the present request; no effect on a write or on work of the person |
| `Workspace.IsYielding`, `CanDoAfterYielding(command)` | whether an operation of an agent runs, and what the person can do because it gives way |
| `ParameterArchive.ReplaceDescription(expected, bytes)` | [research.md](../research.md) R-12; refuses if a stored value would be lost |
| `ProtectionComparer.Compare(old, new)` | R-13 |
| `AgentListener` | takes its port settings and what to do with an admitted request as parameters |
| `BridgeConnection` | internal; what both sides of [bridge-exchange.md](../../007-mcp-bridge/contracts/bridge-exchange.md) do in the same way: signs of life, loss, farewell. `ServerConnection` of the bridge and the connection of `BridgeCaller` are made from it |
| `BridgeStream.Call` | internal; the protection from the side of the MCP server |
| `BridgeMessage` | also the messages that the calling side writes and reads |
| `ValueVersion.Agent`, `DeviceInfo.IsFromAgent` | R-11 |
