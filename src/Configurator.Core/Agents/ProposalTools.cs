using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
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
            var number = ToolArgument.Number("proposal", "The number from propose_device_changes.", 1, 999999999, true);
            yield return new Tool
            {
                Name = "propose_device_changes", Needs = new[] { AgentFunctions.Write }, IsLong = true, IsReadOnly = false, Run = call => Propose(call, getLog()), ForLog = HideSecrets,
                Description = "Proposes new values for parameters of the connected device. Nothing is written by this: a person has to look at the list and confirm it at the computer within 10 minutes, " +
                              "and all present values are saved before. All changes are checked together, and one that is not possible refuses all of them with the reasons. One proposal at a time. " +
                              "Afterwards ask get_proposal what the person has decided.",
                Arguments = new[]
                {
                    ToolArgument.Objects("changes", "Each parameter once, with either \"value\" or \"raw\".", Proposal.MaxChanges,
                        ToolArgument.Text("number", "The number from list_parameters, for example \"P01.05\" or \"P01.05[2]\".", true),
                        ToolArgument.Text("value", "The new value as read_parameters shows it, without the unit: a number with a decimal point, or the name of an option."),
                        ToolArgument.Any("raw", "The new raw value, as in read_parameters.")),
                    ToolArgument.Text("reason", "Why the changes are useful and what they do to the machine, for the person who decides. Plain text.", true, null, Proposal.MaxReason)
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
            foreach (var change in changes)
                if (change["value"].IsMissing() == change["raw"].IsMissing())
                    throw ToolException.Argument("changes", "Each change needs either \"value\" or \"raw\".");
            var twice = changes.GroupBy(c => c["number"].Text).FirstOrDefault(g => g.Count() > 1);
            if (twice != null)
                throw ToolException.Argument("changes", "A parameter is there twice.");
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
                var reasons = new List<JsonTree>();
                var values = await Read(call, changes, reasons);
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
                    throw new ToolException("refused-proposal", "The changes are not possible, so the person was not asked. Correct them and propose all of them again.", ("reasons", JsonTree.List(reasons)));
                // The agent does not know the answer any more, or the permission was taken away.
                call.Token.ThrowIfCancellationRequested();
                if (_workspace.Session != session || _workspace.Connection != ConnectionState.Online)
                    throw DeviceTools.CreateLost(null);
                return Describe(_proposals.Add(call, log, values, marked, call.GetText("reason")));
            }).ConfigureAwait(false);
        }

        /// <summary>The raw values of all changes that can be told already; whether they are possible is checked later.</summary>
        private async Task<IReadOnlyDictionary<ItemKey, RawValue>> Read(ToolCall call, IReadOnlyList<JsonTree> changes, List<JsonTree> reasons)
        {
            var description = _workspace.Session.Description;
            var texts = new AgentValues(description);
            var result = new Dictionary<ItemKey, RawValue>();
            var waiting = new Dictionary<Item, string>();
            foreach (var change in changes)
            {
                var number = change["number"].Text;
                var item = description.Find(number);
                if (item == null)
                    reasons.Add(AgentValues.CreateReason(Shorten(number), "unknown-item", description.Parameters.Any(p => p.Number == number)
                        ? "This parameter has several values. Name each one, for example \"P01.05[2]\"." : "The device has no such parameter."));
                else if (AgentValues.IsSecret(item))
                    // Without looking at the value: any other answer would tell something about the secret one.
                    reasons.Add(AgentValues.CreateReason(number, "secret", "A secret parameter can only be changed by the person."));
                else if (texts.DependsOnSecret(item))
                    reasons.Add(AgentValues.CreateReason(number, "depends-on-secret", "Whether a value is possible depends on a secret parameter, so only the person can change this one."));
                else if (!change["value"].IsMissing())
                    waiting.Add(item, change["value"].Text);
                else if (ReadRaw(change["raw"], item) is RawValue raw)
                    result.Add(item.Key, raw);
                else
                    reasons.Add(AgentValues.CreateReason(number, "invalid-value", "This is not a raw value of this parameter."));
            }

            // A text is a number in the scale that will be valid together with it, which can be the value of another parameter, also of a proposed one.
            var scales = waiting.Keys.ToDictionary(i => i, i => ItemDependencies.WithScales(description, new[] { i }).Where(s => s != i).ToList());
            var unknown = scales.Values.SelectMany(s => s).Distinct().Where(s => !waiting.ContainsKey(s) && !result.ContainsKey(s.Key)).Select(s => s.Key).ToList();
            if (unknown.Count > 0)
            {
                var read = await _device.Operate(call, () => _workspace.ReadItems(unknown)) ?? throw CreateEnded(call);
                RequireFinished(call, read.End, read.PortFailure);
            }

            var input = new ValueInput(description);
            var failed = new HashSet<Item>();
            while (waiting.Count > 0)
            {
                var item = waiting.Keys.FirstOrDefault(i => !scales[i].Any(waiting.ContainsKey)) ?? waiting.Keys.First();
                var raw = input.Read(item, waiting[item], new OverlaidValues(_workspace.DeviceValues, result), out var checkedInput);
                waiting.Remove(item);
                if (raw != null)
                    result.Add(item.Key, raw);
                else if (scales[item].Any(failed.Contains))
                    reasons.Add(AgentValues.CreateReason(item.Key.ToString(), "undetermined-value", "The new value of the parameter that is the scale of this one is not possible."));
                else
                    reasons.Add(texts.CreateReason(item, checkedInput));
                if (raw == null)
                    failed.Add(item);
            }

            return result;
        }

        private static RawValue ReadRaw(JsonTree raw, Item item) => VersionReader.ReadRaw(raw.ToString(), item);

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
            result.Add("message", GetMessage(proposal));
            if (proposal.Results.Count > 0)
                result.Add("results", JsonTree.List(proposal.Results.Select(r => Describe(proposal, r))));
            if (proposal.BackupPath != null)
                result.Add("backup", new JsonTree { { "file", proposal.BackupPath }, { "version", proposal.BackupVersion.Value } });
            if (proposal.State == ProposalState.Done)
                result.Add("restartNeeded", proposal.IsRestartNeeded);
            return result;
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

        /// <summary>
        /// An agent can propose a value for a secret parameter, or for one that does not exist and was perhaps meant to be secret. It is refused, but must not be
        /// in the log.
        /// </summary>
        private JsonTree HideSecrets(JsonTree arguments)
        {
            var description = _workspace.Session?.Description;
            var result = new JsonTree();
            foreach (var argument in arguments.Members)
                result.Add(argument.Key, argument.Key != "changes" ? argument.Value : argument.Value.Kind != JsonKind.List ? Hidden()
                    : JsonTree.List(argument.Value.Items.Select(c => c.Kind != JsonKind.Object ? Hidden() : Hide(c))));
            return result;

            JsonTree Hidden() => new JsonTree { { "hidden", true } };

            JsonTree Hide(JsonTree change)
            {
                var number = change["number"];
                var item = number?.Kind == JsonKind.Text ? description?.Find(number.Text) : null;
                if (item != null && !AgentValues.IsSecret(item))
                    return change;
                var hidden = Hidden();
                if (number?.Kind == JsonKind.Text)
                    hidden.Add("number", Shorten(number.Text));
                return hidden;
            }
        }

        private static string Shorten(string number) => number.Length > 60 ? number.Substring(0, 60) : number;
    }

    internal static class JsonTreeExtensions
    {
        public static bool IsMissing(this JsonTree value) => value == null || value.Kind == JsonKind.Null;
    }
}
