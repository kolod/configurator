using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Routing;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;

namespace Configurator.Core.Agents
{
    /// <summary>
    /// The tools for changes (contracts/mcp-tools.md). They check a proposal and tell what became of it. Nothing here writes: only the person can confirm, in the
    /// window.
    /// </summary>
    internal sealed class ProposalTools
    {
        private const int MaxWait = 30;

        private readonly Workspace _workspace;
        private readonly WindowThread _window;
        private readonly DeviceTools _device;
        private readonly Proposals _proposals;

        public ProposalTools(Workspace workspace, WindowThread window, DeviceTools device, Proposals proposals) =>
            (_workspace, _window, _device, _proposals) = (workspace, window, device, proposals);

        /// <param name="getLog">That of the access.</param>
        public IEnumerable<Tool> Create(Func<ToolCatalog> getLog)
        {
            var reason = ToolArgument.Text("reason", "Why this is useful and what it does, for the person who decides. Plain text.", true, null, Proposal.MaxReason);
            var number = ToolArgument.Number("proposal", "The number from a tool that proposes.", 1, 999999999, true);
            yield return new Tool
            {
                Name = "propose_device_changes", Needs = new[] { AgentFunctions.Write }, IsLong = true, IsReadOnly = false, Run = call => Propose(call, getLog()), ForLog = arguments => ChangeReader.HideSecrets(arguments, "changes", _workspace.Session?.Description),
                Description = "Proposes new values for parameters of the connected device. Nothing is written by this: a person has to look at the list and confirm it at the computer within 10 minutes, " +
                              "and all present values are saved before. All changes are checked together, and one that is not possible refuses all of them with the reasons. One proposal at a time. " +
                              "Afterwards ask get_proposal what the person has decided.",
                Arguments = new[]
                {
                    ChangeReader.CreateArgument("changes", "Each parameter once, with either \"value\" or \"raw\".", Proposal.MaxChanges),
                    ToolArgument.Text("reason", "Why the changes are useful and what they do to the machine, for the person who decides. Plain text.", true, null, Proposal.MaxReason)
                }
            };
            yield return new Tool
            {
                Name = "propose_file_values", Needs = new[] { AgentFunctions.ChangeFiles }, IsLong = true, IsReadOnly = false, Run = call => ProposeValues(call, getLog()),
                ForLog = arguments => ChangeReader.HideSecrets(arguments, "changes", _workspace.File?.Description),
                Description = "Proposes a new version of the values in the open file: one of its versions with some other values. Nothing is changed by this, neither file nor device: a person has to confirm it, " +
                              "the whole file is copied before, and older versions stay. Secret values are not taken over into the new version.",
                Arguments = new[]
                {
                    ToolArgument.Number("version", "The version to begin with, from get_open_file.", 1, 999999999, true),
                    ChangeReader.CreateArgument("changes", "Each parameter once, with either \"value\" or \"raw\".", FileChangePlan.MaxValues), reason
                }
            };
            yield return new Tool
            {
                Name = "propose_file_description", Needs = new[] { AgentFunctions.ChangeFiles }, IsLong = true, IsReadOnly = false, Run = call => ProposeDescription(call, getLog()),
                ForLog = arguments => ChangeReader.HideText(arguments, "text"),
                Description = "Proposes another description for the open file, whose values stay. Nothing is changed by this: a person has to confirm it and each protection that would be taken away, and the whole file is " +
                              "copied before. No device may be connected. Mistakes are told with line and column.",
                Arguments = new[]
                {
                    ToolArgument.Text("text", "The whole YAML text, with \"verified: false\" and \"agent: true\" under \"device\", and the same id.", true, null, FileTools.MaxDescription), reason
                }
            };
            yield return new Tool
            {
                Name = "get_proposal", Needs = new[] { AgentFunctions.Write, AgentFunctions.ChangeFiles }, IsLong = true, Run = Get,
                Description = "Tells the state of a proposal of this session and, after the person has confirmed it, the result for each change. \"written\" alone means that the device has the new value.",
                Arguments = new[] { number, ToolArgument.Number("waitSeconds", "Waits so long for the decision and the result.", 0, MaxWait) }
            };
            yield return new Tool
            {
                Name = "withdraw_proposal", Needs = new[] { AgentFunctions.Write, AgentFunctions.ChangeFiles }, IsReadOnly = false, Arguments = new[] { number },
                Description = "Takes a proposal back. It has no effect after the person has confirmed it; the answer tells the state.",
                Run = call => _window.Run(() =>
                {
                    var proposal = Find(call);
                    _proposals.Withdraw(proposal);
                    return Describe(proposal);
                })
            };
        }

        private Task<JsonTree> Propose(ToolCall call, ToolCatalog log)
        {
            var changes = call.GetObjects("changes");
            ChangeReader.CheckForm("changes", changes);
            return ProposeWhenFree(call, log, changes);
        }

        private async Task<JsonTree> ProposeWhenFree(ToolCall call, ToolCatalog log, IReadOnlyList<JsonTree> changes)
        {
            // It can take minutes until the person has decided, so nobody waits for that.
            await _window.Run(() =>
            {
                RequireNoOther(call.Session);
                return true;
            }).ConfigureAwait(false);
            return await _device.WhenFree(call, async (entries, adapters) =>
            {
                RequireNoOther(call.Session);
                if (_workspace.Connection != ConnectionState.Online)
                    throw DeviceTools.CreateNotConnected();
                var session = _workspace.Session;
                var reader = new ChangeReader(session.Description);
                var reasons = reader.Reasons;
                var values = await reader.Read(changes, () => _workspace.DeviceValues, async keys =>
                {
                    var read = await _device.Operate(call, () => _workspace.ReadItems(keys)) ?? throw CreateEnded(call);
                    RequireFinished(call, read.End, read.PortFailure);
                });
                IReadOnlyList<Item> marked = new Item[0];
                if (values.Count > 0)
                {
                    var check = await _device.Operate(call, () => _workspace.CheckProposal(values)) ?? throw CreateEnded(call);
                    RequireFinished(call, check.ReadEnd, check.PortFailure);
                    var texts = new AgentValues(session.Description);
                    reasons.AddRange(check.Exclusions.Select(texts.CreateReason));
                    reasons.AddRange(check.Blocks.Where(b => b != BlockReason.NothingToWrite || reasons.Count == 0)
                        .Select(b => AgentValues.CreateReason(null, AgentValues.GetName(b), DeviceText.Get(b, "en"))));
                    marked = check.Marked;
                }

                if (reasons.Count > 0)
                    throw reader.CreateRefusal();
                // The agent does not know the answer any more, or the permission was taken away.
                call.Token.ThrowIfCancellationRequested();
                if (_workspace.Session != session || _workspace.Connection != ConnectionState.Online)
                    throw DeviceTools.CreateLost(null);
                return Describe(_proposals.Add(call, log, values, marked, call.GetText("reason")));
            }).ConfigureAwait(false);
        }

        private Task<JsonTree> ProposeValues(ToolCall call, ToolCatalog log)
        {
            var changes = call.GetObjects("changes");
            ChangeReader.CheckForm("changes", changes);
            return ProposeForFile(call, log, FileChangeKind.Values, async () =>
            {
                var file = _workspace.File;
                var number = call.GetInteger("version").Value;
                var version = file.Versions.FirstOrDefault(v => v.Number == number) ?? throw ToolException.Argument("version", "The open file has no such version.");
                var reader = new ChangeReader(file.Description);
                var values = await reader.ReadForFile(changes, version);
                return reader.Reasons.Count > 0 ? throw reader.CreateRefusal() :
                    _workspace.PlanFileValues(number, values, call.Session.AgentName, RouteIdentity.Clean(call.GetText("reason")));
            });
        }

        private Task<JsonTree> ProposeDescription(ToolCall call, ToolCatalog log) => ProposeForFile(call, log, FileChangeKind.Description, async () =>
        {
            var file = _workspace.File;
            if (await Task.Run(() => new DescriptionText(file.DescriptionBytes, file.Description).HasSecrets))
                throw new ToolException("secret-default", "The description of the open file tells values of secret parameters, which you do not get. So only the person can change it.");
            return await _workspace.PlanFileDescription(new UTF8Encoding(false).GetBytes(call.GetText("text")));
        });

        /// <param name="plan">Called when neither the person nor another request uses the program.</param>
        private async Task<JsonTree> ProposeForFile(ToolCall call, ToolCatalog log, FileChangeKind kind, Func<Task<FileChangePlan>> plan)
        {
            await _window.Run(() =>
            {
                RequireNoOther(call.Session);
                return true;
            }).ConfigureAwait(false);
            return await _device.WhenFree(call, async (entries, adapters) =>
            {
                RequireNoOther(call.Session);
                RequireFile(kind);
                FileChangePlan change;
                try
                {
                    change = await plan();
                }
                catch (FileChangeException e)
                {
                    throw FileTools.CreateError(e);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    throw new ToolException("not-saved", "The open file cannot be read, or another program has changed it. The person has to open it again.");
                }

                call.Token.ThrowIfCancellationRequested();
                RequireNoOther(call.Session);
                if (!_workspace.CanStillChange(change))
                {
                    RequireFile(kind);
                    throw new ToolException("busy", "The person has opened another file meanwhile.");
                }

                return Describe(_proposals.Add(call, log, change, call.GetText("reason")));
            }).ConfigureAwait(false);
        }

        private void RequireFile(FileChangeKind kind)
        {
            if (_workspace.FindFileObstacle(kind) is FileObstacle obstacle)
                throw FileTools.CreateError(new FileChangeException(obstacle, obstacle == FileObstacle.NoFile ? "No file is open in the window." :
                    obstacle == FileObstacle.Connected ? "A device is connected. The description can only be changed after the end of the connection." :
                    "The window has values or changes that are not saved. The person has to save or discard them first."));
        }

        private async Task<JsonTree> Get(ToolCall call)
        {
            var proposal = await _window.Run(() => Find(call)).ConfigureAwait(false);
            var wait = TimeSpan.FromSeconds(call.GetInteger("waitSeconds") ?? 0);
            if (wait > TimeSpan.Zero)
                await Task.WhenAny(proposal.Ended.Task, Task.Delay(wait, call.Token)).ConfigureAwait(false);
            call.Token.ThrowIfCancellationRequested();
            return await _window.Run(() => Describe(Find(call))).ConfigureAwait(false);
        }

        private Proposal Find(ToolCall call)
        {
            // The time can be over.
            var current = _proposals.Current;
            var number = call.GetInteger("proposal").Value;
            return call.Session.FindProposal(number) ?? throw ToolException.Argument("proposal", current?.Number == number ? "This proposal is not of this session." : "This session has no such proposal.");
        }

        private void RequireNoOther(McpSession session)
        {
            var current = _proposals.Current;
            if (current == null)
                return;
            var isOwn = current.Session == session;
            throw new ToolException("proposal-open", isOwn ? "Your proposal before waits for the decision of the person. Ask get_proposal, or take it back with withdraw_proposal."
                : "A proposal of another agent waits for the decision of the person. Try again later.", isOwn ? new[] { ("proposal", JsonTree.Of(current.Number)) } : new (string, JsonTree)[0]);
        }

        private ToolException CreateEnded(ToolCall call) => _workspace.Connection == ConnectionState.Lost
            ? DeviceTools.CreateLost(_workspace.LossReason == null ? null : DeviceText.Get(_workspace.LossReason, null, "en"))
            : DeviceTools.CreateCancelled(call);

        private static void RequireFinished(ToolCall call, ReadEnd end, PortFailure failure)
        {
            if (end == ReadEnd.Cancelled)
                throw DeviceTools.CreateCancelled(call);
            if (end != ReadEnd.Finished)
                throw DeviceTools.CreateLost(failure != null ? DeviceText.Get(failure, "en") : DeviceText.Get(end, "en"));
        }

        private static JsonTree Describe(Proposal proposal)
        {
            var result = new JsonTree { { "proposal", proposal.Number }, { "state", AgentValues.GetName(proposal.State) } };
            if (proposal.IsOpen)
            {
                result.Add("expires", proposal.Expires.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture));
                if (proposal.Marked.Count > 0)
                    result.Add("needsChoice", JsonTree.List(proposal.Marked.Select(i => i.Key.ToString())));
            }

            if (proposal.Cause != ProposalCause.None)
                result.Add("cause", AgentValues.GetName(proposal.Cause));
            result.Add("message", proposal.FilePlan == null ? GetMessage(proposal) : GetFileMessage(proposal));
            if (proposal.FilePlan != null)
                AddFile(result, proposal);
            if (proposal.Results.Count > 0)
                result.Add("results", JsonTree.List(proposal.Results.Select(r => Describe(proposal, r))));
            if (proposal.BackupPath != null)
            {
                var backup = new JsonTree { { "file", proposal.BackupPath } };
                if (proposal.BackupVersion != null)
                    backup.Add("version", proposal.BackupVersion.Value);
                result.Add("backup", backup);
            }

            if (proposal.State == ProposalState.Done && proposal.FilePlan == null)
                result.Add("restartNeeded", proposal.IsRestartNeeded);
            return result;
        }

        private static void AddFile(JsonTree result, Proposal proposal)
        {
            var plan = proposal.FilePlan;
            result.Add("file", Path.GetFileName(plan.Path));
            if (proposal.NewVersion != null)
                result.Add("version", proposal.NewVersion.Value);
            if (!proposal.IsOpen)
                return;
            if (plan.Losses.Count > 0)
                result.Add("protections", JsonTree.List(plan.Losses.Take(DeviceTools.PageRows).Select(l =>
                {
                    var loss = new JsonTree();
                    if (l.Key != null)
                        loss.Add("number", l.Key.ToString());
                    else if (l.Name != null)
                        loss.Add("name", l.Name.Get("en"));
                    loss.Add("part", AgentValues.GetName(l.Part));
                    loss.Add("before", l.Before);
                    loss.Add("after", l.After);
                    return loss;
                })));
            if (plan.Missing.Count > 0)
                result.Add("leftOut", JsonTree.List(plan.Missing.Take(DeviceTools.PageRows).Select(k => k.ToString())));
        }

        private static JsonTree Describe(Proposal proposal, ProposalResult result)
        {
            var tree = new JsonTree { { "number", result.Item.Key.ToString() }, { "result", AgentValues.GetName(result.Outcome) } };
            if (result.Present != null)
                tree.Add("present", new AgentValues(proposal.Plan.Description).CreateState(result.Item, result.Present, proposal.Plan.PlannedValues));
            if (result.Cause != null)
                tree.Add("cause", result.Cause);
            return tree;
        }

        private static string GetFileMessage(Proposal proposal)
        {
            const string nothing = " Nothing has been changed.";
            switch (proposal.State)
            {
                case ProposalState.Open:
                    return "The person at the computer has been told and has to decide." + nothing +
                           (proposal.FilePlan.Losses.Count > 0 ? " The person has to agree to each point under \"protections\"; without them it would be easier to accept." : "");
                case ProposalState.Shown:
                    return "The person is looking at the changes." + nothing;
                case ProposalState.Confirmed:
                    return "The person has confirmed. The file is being copied and changed now.";
                case ProposalState.Done:
                    return "The person has confirmed, and the file was changed. The file from before is under \"backup\".";
                case ProposalState.Failed:
                    return (proposal.Cause == ProposalCause.Log ? "The log cannot be written." : proposal.Cause == ProposalCause.Backup ? "The file could not be copied." :
                        proposal.Cause == ProposalCause.File ? "The file is not the one any more that was shown." : "The person has confirmed, but the file could not be saved.") + nothing;
                case ProposalState.Refused:
                    return "The person has refused." + nothing + " Do not propose the same again without a new reason.";
                case ProposalState.Withdrawn:
                    return "The proposal was taken back." + nothing;
                case ProposalState.Expired:
                    return "The person has not decided in time." + nothing;
                default:
                    return (proposal.Cause == ProposalCause.Permission ? "The person has taken away the permission." : proposal.Cause == ProposalCause.Session ? "The session has ended."
                        : "The open file is another one now, was changed, has changes that are not saved, or a device was connected.") + nothing;
            }
        }

        private static string GetMessage(Proposal proposal)
        {
            switch (proposal.State)
            {
                case ProposalState.Open:
                    return "The person at the computer has been told and has to decide. Nothing has been written."
                           + (proposal.Marked.Count > 0 ? " The person has to choose each parameter under \"needsChoice\" by itself; without that it is not written." : "");
                case ProposalState.Shown:
                    return proposal.Cause == ProposalCause.ValuesChanged ? "The device has other values now than those that the person saw. Nothing has been written, and the person has to decide again."
                        : "The person is looking at the list. Nothing has been written.";
                case ProposalState.Confirmed:
                    return "The person has confirmed. The values are being saved and written now.";
                case ProposalState.Done:
                    return "The person has confirmed, and writing began. The result of each change is under \"results\". If it is \"unknown\", read the parameter.";
                case ProposalState.Failed:
                    return proposal.Cause == ProposalCause.Log ? "Nothing has been written, because the log cannot be written." : "The person has confirmed, but nothing has been written.";
                case ProposalState.Refused:
                    return "The person has refused. Nothing has been written. Do not propose the same again without a new reason.";
                case ProposalState.Withdrawn:
                    return "The proposal was taken back. Nothing has been written.";
                case ProposalState.Expired:
                    return "The person has not decided in time. Nothing has been written.";
                default:
                    return proposal.Cause == ProposalCause.Permission ? "The person has taken away the permission. Nothing has been written."
                        : proposal.Cause == ProposalCause.Session ? "The session has ended. Nothing has been written." : "The device is not connected any more. Nothing has been written.";
            }
        }
    }
}
