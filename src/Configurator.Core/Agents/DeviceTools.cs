using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Workspaces;

namespace Configurator.Core.Agents
{
    /// <summary>
    /// The tools for interfaces and devices (contracts/mcp-tools.md). They act through the workspace on the thread of the window, as the window does, and
    /// only read. The person comes first (research R-8).
    /// </summary>
    internal sealed class DeviceTools
    {
        internal const string OpenFile = "open-file";
        private const string ConverterName = "converter";
        internal const int PageRows = 100;

        /// <summary>About 10,000 tokens; agents refuse much longer results.</summary>
        internal const int PageCharacters = 40000;

        private static readonly TimeSpan LookAgain = TimeSpan.FromMilliseconds(50);

        private readonly Workspace _workspace;
        private readonly WindowThread _window;
        private readonly Func<IReadOnlyList<DescriptionEntry>> _getDescriptions;
        private readonly TimeSpan _patience;

        /// <summary>The connection that an agent made, or null.</summary>
        private DeviceSession _own;

        /// <param name="patience">How long a request waits for the person.</param>
        public DeviceTools(Workspace workspace, WindowThread window, Func<IReadOnlyList<DescriptionEntry>> getDescriptions, TimeSpan patience) =>
            (_workspace, _window, _getDescriptions, _patience) = (workspace, window, getDescriptions, patience);

        /// <param name="getFunctions">Those that are permitted now.</param>
        public IEnumerable<Tool> Create(Func<AgentFunctions> getFunctions)
        {
            var description = ToolArgument.Text("description", "The id of the description of the device with its place, for example \"shipped:example.device\", or \"open-file\" for that of the open file. After an unknown one the possible ones are told.", true);
            var definition = ToolArgument.Text("interface", "The id of an interface in the description. Without it the first one that can be used.");
            yield return new Tool
            {
                Name = "list_interfaces", Needs = new[] { AgentFunctions.Interfaces }, Run = ListInterfaces,
                Description = "Lists the serial adapters of this computer, or those of the router that the person has connected. Nothing is opened."
            };
            yield return new Tool
            {
                Name = "search_devices", Needs = new[] { AgentFunctions.Search }, IsLong = true, Run = Search,
                Description = "Looks for devices of one description on serial adapters. It only reads, but can take minutes; other devices on the line receive the requests too. Give what you know, to make it shorter.",
                Arguments = new[]
                {
                    description, definition,
                    ToolArgument.Texts("adapters", "Names from list_interfaces. Without it all.", PageRows),
                    ToolArgument.Number("baudRate", "Only this speed.", 1, 4000000),
                    ToolArgument.Text("frame", "Only this form of a character, for example \"8N1\"."),
                    ToolArgument.Number("address", "Only this address of the device.", 0, 65535)
                }
            };
            yield return new Tool
            {
                Name = "get_connection", Needs = new[] { AgentFunctions.Read }, Run = call => _window.Run(() => Describe()),
                Description = "Tells whether a device is connected, which one, how, and who has connected it."
            };
            yield return new Tool
            {
                Name = "connect_device", Needs = new[] { AgentFunctions.Read }, IsLong = true, Run = Connect,
                Description = "Connects one device and compares it with its description. The window shows it too. There is one connection at a time.",
                Arguments = new[]
                {
                    description, definition,
                    ToolArgument.Text("adapter", "A name from list_interfaces or search_devices.", true),
                    ToolArgument.Number("baudRate", "The speed.", 1, 4000000, true),
                    ToolArgument.Text("frame", "The form of a character, for example \"8N1\".", true),
                    ToolArgument.Number("address", "The address of the device.", 0, 65535, true)
                }
            };
            yield return new Tool
            {
                Name = "disconnect_device", Needs = new[] { AgentFunctions.Read }, IsLong = true, Run = Disconnect,
                Description = "Ends a connection that was made by connect_device. That of the person cannot be ended."
            };
            yield return new Tool
            {
                Name = "read_parameters", Needs = new[] { AgentFunctions.Read }, IsLong = true, Run = Read,
                Description = "Reads values from the connected device now. Give either numbers of parameters or a group.",
                Arguments = new[]
                {
                    ToolArgument.Texts("numbers", "Numbers from list_parameters, for example \"P01.05\" or \"P01.05[2]\".", PageRows),
                    ToolArgument.Text("group", "A group from list_parameters."),
                    ToolArgument.Text("from", "\"next\" of the part before; only with a group.")
                }
            };
            yield return new Tool
            {
                Name = "list_parameters", Needs = new[] { AgentFunctions.Files, AgentFunctions.Read }, Run = call => List(call, getFunctions()),
                Description = "Lists the parameters of a description: type, unit, limits, options, default value and access, but no values. Without \"description\" it is that of the connected device, " +
                              "or of the open file. A limit can be the value of another parameter.",
                Arguments = new[]
                {
                    ToolArgument.Text("description", "An id from list_descriptions. Needs the permission: files."),
                    ToolArgument.Text("search", "Only those with this text in number, name or description."),
                    ToolArgument.Text("group", "Only this group."),
                    ToolArgument.Text("from", "\"next\" of the part before.")
                }
            };
        }

        private async Task<JsonTree> ListInterfaces(ToolCall call)
        {
            // It asks Windows, which can take a moment.
            var adapters = await Task.Run(() => _workspace.GetAdapters()).ConfigureAwait(false);
            return new JsonTree
            {
                {
                    "adapters", JsonTree.List(adapters.Select(a =>
                    {
                        var adapter = new JsonTree { { "name", GetName(a) } };
                        if (a.Name != null)
                            adapter.Add("description", a.Name);
                        adapter.Add("router", a.Route != null);
                        return adapter;
                    }))
                }
            };
        }

        private Task<JsonTree> Search(ToolCall call) => WhenFree(call, async (entries, adapters) =>
        {
            RequireOffline();
            var proposal = Propose(call, entries);
            var definition = FindInterface(call, proposal);
            var frame = GetFrame(call);
            var names = call.GetTexts("adapters");
            var chosen = names == null ? adapters.Where(definition.Accepts).ToList() : names.Distinct().Select(n => FindAdapter(adapters, definition, n, "adapters")).ToList();
            if (chosen.Any(a => a.IsConverter) && (call.Has("baudRate") || frame != null))
                throw ToolException.Argument(call.Has("baudRate") ? "baudRate" : "frame", "A converter has its own speed and form of characters.");
            CheckSettings(definition, call.GetInteger("baudRate"), frame, call.GetInteger("address"));
            var request = new SearchRequest(proposal, definition, chosen, call.GetInteger("baudRate"), frame, call.GetInteger("address"), proposal.Options);
            var result = await Operate(call, () => _workspace.Search(request));
            var values = new AgentValues(proposal.Description.Description);
            var devices = JsonTree.List(_workspace.FoundDevices.Select(d =>
            {
                var device = new JsonTree { { "kind", AgentValues.GetName(d.Kind) } };
                AddSettings(device, d.Attempt);
                values.AddIdentity(device, d.Identity);
                return device;
            }));
            if (result.End == SearchEnd.Cancelled)
                throw CreateCancelled(call, ("devices", devices));
            var found = new JsonTree { { "end", AgentValues.GetName(result.End) }, { "attempts", result.AttemptCount }, { "devices", devices } };
            if (result.UnusablePorts.Count > 0)
                found.Add("unusable", JsonTree.List(result.UnusablePorts.Select(p => new JsonTree { { "adapter", GetName(p.Adapter) }, { "cause", DeviceText.Get(p.Failure, "en") } })));
            return found;
        });

        private Task<JsonTree> Connect(ToolCall call) => WhenFree(call, async (entries, adapters) =>
        {
            RequireOffline();
            var proposal = Propose(call, entries);
            var definition = FindInterface(call, proposal);
            var adapter = FindAdapter(adapters, definition, call.GetText("adapter"), "adapter");
            var settings = CheckSettings(definition, call.GetInteger("baudRate"), GetFrame(call), call.GetInteger("address"));
            // One that was found tells more, as when the person chooses it from the list.
            var attempt = _workspace.FoundDevices.Select(d => d.Attempt).FirstOrDefault(a => a.Interface.Id == definition.Id && a.Settings.Equals(settings) && GetName(a.Adapter) == GetName(adapter) &&
                Equals(a.Adapter.Route, adapter.Route)) ?? ConnectionAttempt.Manual(definition, settings, adapter);
            var result = await Operate(call, () => _workspace.Connect(ConnectionRequest.Direct(proposal.Description, attempt, proposal.Options)));
            if (result.IsCancelled)
                throw CreateCancelled(call);
            if (!result.Succeeded)
                throw new ToolException("connection-failed", "The device was not reached.", ("cause", JsonTree.Of(result.GetText("en"))));
            _own = _workspace.Session;
            return Describe();
        });

        private Task<JsonTree> Disconnect(ToolCall call) => WhenFree(call, async (entries, adapters) =>
        {
            if (_workspace.Session == null)
                throw CreateNotConnected();
            if (!IsOwn)
                throw new ToolException("busy", "The person has made this connection, so only the person can end it.");
            if (_workspace.PendingLoss.HasFlag(PendingLoss.ChangedInDevice))
                throw new ToolException("busy", "Values in this device have been changed and are not saved, so only the person can end the connection.");
            await _workspace.Disconnect();
            return Describe();
        });

        private Task<JsonTree> Read(ToolCall call) => WhenFree(call, async (entries, adapters) =>
        {
            if (_workspace.Connection != ConnectionState.Online)
                throw CreateNotConnected();
            var description = _workspace.Session.Description;
            var numbers = call.GetTexts("numbers");
            if (numbers == null == !call.Has("group"))
                throw ToolException.Argument("numbers", "Either \"numbers\" or \"group\" is needed.");
            if (numbers != null && call.Has("from"))
                throw ToolException.Argument("from", "\"from\" is only possible with a group.");
            var items = numbers == null ? FindGroup(description, call.GetText("group")) : numbers.SelectMany(n => FindItems(description, n)).Distinct().ToList();
            if (numbers != null && items.Count > PageRows)
                throw ToolException.Argument("numbers", $"These are {items.Count} values with all subparameters; at most {PageRows} are possible at once.");
            var start = FindStart(items, call);
            var part = items.Skip(start).Take(PageRows).ToList();

            var read = await Operate(call, () => _workspace.ReadItems(part.Select(i => i.Key).ToList()));
            if (read == null)
                throw _workspace.Connection == ConnectionState.Lost ? CreateLost(_workspace.LossReason == null ? null : DeviceText.Get(_workspace.LossReason, null, "en")) : CreateCancelled(call);
            if (read.End == ReadEnd.Cancelled)
                throw CreateCancelled(call);
            if (read.End != ReadEnd.Finished)
                throw CreateLost(read.PortFailure != null ? DeviceText.Get(read.PortFailure, "en") : DeviceText.Get(read.End, "en"));
            var values = new AgentValues(description);
            var result = new JsonTree { { "device", CreateDevice() } };
            AddPage(result, "values", part, i => values.CreateValue(i, _workspace.DeviceValues), i => i.Key.ToString(),
                start + part.Count < items.Count ? items[start + part.Count].Key.ToString() : null);
            return result;
        });

        /// <summary>Only what is known already, so it does not wait.</summary>
        private async Task<JsonTree> List(ToolCall call, AgentFunctions functions)
        {
            var canReadFiles = functions.HasFlag(AgentFunctions.Files);
            if (call.Has("description") && !canReadFiles)
                throw ToolCatalog.CreateNotPermitted("files");
            var entries = call.Has("description") ? await GetDescriptions().ConfigureAwait(false) : null;
            return await _window.Run(() => List(call, entries != null ? FindDescription(call.GetText("description"), entries).Description :
                _workspace.Session?.Description ?? (!canReadFiles ? throw CreateNotConnected() :
                    _workspace.File?.Description ?? throw new ToolException("no-description", "No device is connected and no file is open. Give \"description\".")))).ConfigureAwait(false);
        }

        private static JsonTree List(ToolCall call, DeviceDescription description)
        {
            var search = call.GetText("search");
            var items = Filter(call.Has("group") ? FindGroup(description, call.GetText("group")) : description.Items, search);
            var start = FindStart(items, call);
            var values = new AgentValues(description);
            // Without what the device told: this tool is also permitted without reading.
            var result = new JsonTree
            {
                { "device", new JsonTree { { "name", description.Device.Name.Get("en") }, { "verified", description.Device.IsVerified }, { "fromAgent", description.Device.IsFromAgent } } }, { "count", items.Count }
            };
            if (start == 0 && search == null && !call.Has("group"))
                result.Add("groups", JsonTree.List(description.Parameters.GroupBy(p => p.Group).Select(g => new JsonTree
                {
                    { "id", g.Key?.Id ?? OtherGroup }, { "name", g.Key?.Name.Get("en") ?? "Other" }, { "count", g.Sum(p => p.Items.Count) }
                })));
            AddPage(result, "parameters", items.Skip(start).ToList(), values.CreateParameter, i => i.Key.ToString());
            return result;
        }

        /// <param name="search">Null for all.</param>
        internal static IReadOnlyList<Item> Filter(IReadOnlyList<Item> items, string search) => search == null ? items :
            items.Where(i => new[] { i.Key.ToString(), i.Name?.Get("en"), i.Description?.Get("en") }.Any(t => t?.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();

        private const string OtherGroup = "other";

        /// <param name="getKey">What "from" can name.</param>
        /// <param name="next">What follows these rows, or null.</param>
        internal static void AddPage<T>(JsonTree result, string name, IReadOnlyList<T> items, Func<T, JsonTree> create, Func<T, string> getKey, string next = null)
        {
            var rows = new List<JsonTree>();
            var length = 0;
            foreach (var item in items)
            {
                var row = create(item);
                length += row.ToString().Length;
                if (rows.Count == PageRows || rows.Count > 0 && length > PageCharacters)
                {
                    next = getKey(item);
                    break;
                }

                rows.Add(row);
            }

            result.Add(name, JsonTree.List(rows));
            if (next != null)
                result.Add("next", next);
        }

        /// <summary>Which device a value comes from, and how far its description can be trusted (FR-022).</summary>
        internal JsonTree CreateDevice()
        {
            var description = _workspace.Session.Description;
            var result = new JsonTree { { "name", description.Device.Name.Get("en") } };
            new AgentValues(description).AddIdentity(result, _workspace.Device);
            result.Add("verified", description.Device.IsVerified);
            if (description.Device.IsFromAgent)
                result.Add("fromAgent", true);
            return result;
        }

        private JsonTree Describe()
        {
            var result = new JsonTree { { "state", AgentValues.GetName(_workspace.Connection) } };
            if (_workspace.Session == null)
                return result;
            result.Add("device", CreateDevice());
            AddSettings(result, _workspace.Attempt);
            result.Add("identity", new AgentValues(_workspace.Session.Description).CreateIdentity(_workspace.CompareDevice()));
            result.Add("identified", _workspace.IsIdentified);
            result.Add("connectedBy", IsOwn ? "agent" : "person");
            if (_workspace.LossReason != null)
                result.Add("cause", DeviceText.Get(_workspace.LossReason, null, "en"));
            return result;
        }

        private static void AddSettings(JsonTree target, ConnectionAttempt attempt)
        {
            target.Add("interface", attempt.Interface.Id);
            target.Add("adapter", GetName(attempt.Adapter));
            target.Add("router", attempt.Adapter.Route != null);
            var settings = (SerialConnection)attempt.Settings;
            if (!attempt.Adapter.IsConverter)
            {
                target.Add("baudRate", settings.BaudRate);
                target.Add("frame", settings.Frame.ToString());
            }

            target.Add("address", settings.Address);
        }

        private bool IsOwn => _own != null && _own == _workspace.Session;

        private void RequireOffline()
        {
            if (_workspace.CanDo(WorkspaceCommand.Connect) != MissingStep.None)
                throw new ToolException("busy", IsOwn ? "A device is connected. End this connection with disconnect_device first." : "The person has connected a device. Use this one, or wait until the person ends the connection.");
        }

        private static string GetName(AdapterInfo adapter) => adapter.IsConverter ? ConverterName : adapter.Port;

        private static AdapterInfo FindAdapter(IReadOnlyList<AdapterInfo> adapters, InterfaceDefinition definition, string name, string argument)
        {
            var adapter = adapters.FirstOrDefault(a => string.Equals(GetName(a), name, StringComparison.OrdinalIgnoreCase)) ?? throw ToolException.Argument(argument, "There is no such adapter now.");
            return definition.Accepts(adapter) ? adapter : throw ToolException.Argument(argument, "This interface cannot be used through this adapter.");
        }

        private static SerialFrame? GetFrame(ToolCall call) => !call.Has("frame") ? (SerialFrame?)null :
            SerialFrame.TryParse(call.GetText("frame")) ?? throw ToolException.Argument("frame", "It has to be 8, then N, E or O, then 1 or 2.");

        private static SerialConnection CheckSettings(InterfaceDefinition definition, int? baudRate, SerialFrame? frame, int? address)
        {
            var usual = ((SerialSettings)definition.Settings).Factory;
            foreach (var (name, settings) in new[] { ("baudRate", usual.With(baudRate)), ("frame", usual.With(frame: frame)), ("address", usual.With(address: address)) })
                if (!definition.Accepts(settings))
                    throw ToolException.Argument(name, "This is not possible with this interface.");
            return usual.With(baudRate, frame, address);
        }

        /// <summary>The description that the agent names. It must not be another one than that of the open file (research R-8).</summary>
        private ConnectionProposal Propose(ToolCall call, IReadOnlyList<DescriptionEntry> entries)
        {
            var id = call.GetText("description");
            var present = _workspace.GetPresentEntry();
            var entry = FindDescription(id, entries);
            if (present != null && !present.HasSameBytes(entry))
                throw new ToolException("other-description", _workspace.File != null ? "The open file belongs to another description. Use \"open-file\"." : "The window shows values of another device.");
            var proposal = _workspace.GetProposal(null, entry);
            return proposal.Interfaces.Count > 0 ? proposal : throw ToolException.Argument("description", "This program cannot use any interface of this description.");
        }

        /// <summary>One of the catalog or that of the open file. On the thread of the window.</summary>
        internal DescriptionEntry FindDescription(string id, IReadOnlyList<DescriptionEntry> entries)
        {
            if (id == OpenFile)
                return _workspace.File != null ? _workspace.GetPresentEntry() : throw new ToolException("no-file", "No file is open.");
            var known = GetIds(entries);
            return known.TryGetValue(id, out var entry) ? entry : throw new ToolException("invalid-argument", "There is no such description.", ("argument", JsonTree.Of("description")),
                ("possible", JsonTree.List(known.Keys.Concat(_workspace.File == null ? new string[0] : new[] { OpenFile }))));
        }

        /// <summary>It can take a moment, so not on the thread of the window.</summary>
        internal Task<IReadOnlyList<DescriptionEntry>> GetDescriptions() => Task.Run(_getDescriptions);

        /// <summary>The same device can be there several times in the folder.</summary>
        internal static IReadOnlyDictionary<string, DescriptionEntry> GetIds(IReadOnlyList<DescriptionEntry> entries)
        {
            var result = new Dictionary<string, DescriptionEntry>();
            foreach (var entry in entries.Where(e => e.Description != null))
            {
                var id = $"{(entry.Place == DescriptionPlace.Shipped ? "shipped" : "folder")}:{entry.Description.Device.Id}";
                var count = 1;
                var unique = id;
                while (result.ContainsKey(unique))
                    unique = $"{id}#{++count}";
                result.Add(unique, entry);
            }

            return result;
        }

        private static InterfaceDefinition FindInterface(ToolCall call, ConnectionProposal proposal) => !call.Has("interface") ? proposal.Interface :
            proposal.Interfaces.FirstOrDefault(i => i.Id == call.GetText("interface")) ??
            throw new ToolException("invalid-argument", "There is no such interface that can be used.", ("argument", JsonTree.Of("interface")), ("possible", JsonTree.List(proposal.Interfaces.Select(i => i.Id))));

        private static IReadOnlyList<Item> FindGroup(DeviceDescription description, string name)
        {
            var groups = description.Parameters.GroupBy(p => p.Group).ToList();
            var group = groups.FirstOrDefault(g => (g.Key?.Id ?? OtherGroup) == name) ?? groups.FirstOrDefault(g => string.Equals(g.Key?.Name.Get("en"), name, StringComparison.OrdinalIgnoreCase)) ??
                        throw ToolException.Argument("group", "There is no such group.");
            return group.SelectMany(p => p.Items).ToList();
        }

        /// <summary>One value, or all of a parameter with subparameters.</summary>
        internal static IEnumerable<Item> FindItems(DeviceDescription description, string number)
        {
            var item = description.Find(number);
            return item != null ? new[] { item } : description.Parameters.FirstOrDefault(p => p.Number == number)?.Items ??
                throw ToolException.Argument("numbers", $"The device has no parameter {(number.Length > 60 ? number.Substring(0, 60) : number)}.");
        }

        internal static int FindStart(IReadOnlyList<Item> items, ToolCall call)
        {
            if (!call.Has("from"))
                return 0;
            var index = items.ToList().FindIndex(i => i.Key.ToString() == call.GetText("from"));
            return index >= 0 ? index : throw ToolException.Argument("from", "It has to be \"next\" of the part before.");
        }

        /// <summary>Waits until neither the person nor another request uses the program, and then acts at once.</summary>
        internal async Task<JsonTree> WhenFree(ToolCall call, Func<IReadOnlyList<DescriptionEntry>, IReadOnlyList<AdapterInfo>, Task<JsonTree>> action)
        {
            var needsPlaces = call.Tool.Arguments.Any(a => a.Name == "description");
            // Both can take a moment, so not on the thread of the window.
            var entries = needsPlaces ? await Task.Run(_getDescriptions).ConfigureAwait(false) : null;
            var adapters = needsPlaces ? await Task.Run(() => _workspace.GetAdapters()).ConfigureAwait(false) : null;
            return await _window.Run(async () =>
            {
                var watch = Stopwatch.StartNew();
                while (_workspace.IsReserved || _workspace.IsBusy)
                {
                    if (watch.Elapsed >= _patience)
                        throw new ToolException("busy", _workspace.IsReserved || !_workspace.IsYielding ? "The person is using the program. Try again later." : "Another request is using the device. Try again later.");
                    await Task.Delay(LookAgain, call.Token);
                }

                call.Token.ThrowIfCancellationRequested();
                return await action(entries, adapters);
            }).ConfigureAwait(false);
        }

        /// <summary>An operation that ends after the present request to the device, if the agent, the person or the end of the access wants it.</summary>
        internal async Task<T> Operate<T>(ToolCall call, Func<Task<T>> begin)
        {
            var isRunning = true;
            void Report(object sender, WorkspaceChangedEventArgs e)
            {
                if (e.Change.HasFlag(WorkspaceChange.Progress) && _workspace.Progress is OperationProgress progress)
                    call.Report(progress.Done, progress.Total);
            }

            _workspace.Changed += Report;
            var registration = call.Token.Register(() => _window.Post(() =>
            {
                if (isRunning && _workspace.CanDo(WorkspaceCommand.Cancel) == MissingStep.None)
                    _workspace.Cancel();
            }));
            try
            {
                return await _workspace.RunYielding(begin);
            }
            finally
            {
                isRunning = false;
                _workspace.Changed -= Report;
                registration.Dispose();
            }
        }

        /// <summary>If neither the agent nor the end of the access has cancelled it, it was the person.</summary>
        internal static ToolException CreateCancelled(ToolCall call, params (string Name, JsonTree Value)[] details)
        {
            if (call.Cause == CancelCause.None)
                call.Cancel(CancelCause.Person);
            return ToolCatalog.CreateCancelled(call.Cause, details);
        }

        internal static ToolException CreateNotConnected() => new ToolException("not-connected", "No device is connected.");

        internal static ToolException CreateLost(string cause) => new ToolException("device-lost", "The connection to the device was lost.", ("cause", JsonTree.Of(cause ?? "unknown")));
    }
}
