using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;

namespace Configurator.Core.Agents
{
    /// <summary>
    /// The tools for descriptions and parameter files (contracts/mcp-tools.md). An agent reaches only what the program itself offers, the open file, and new
    /// files in the folder of the settings. No tool takes a path.
    /// </summary>
    internal sealed class FileTools
    {
        /// <summary>Of the text of a description; the whole request has at most 4 MB.</summary>
        public const int MaxDescription = 2000000;

        private const int MaxLines = 1000;
        private const int MaxProblems = 100;
        private const int MaxValues = 2000;

        /// <summary>As the window permits.</summary>
        private const int MaxComment = 1000;

        private readonly Workspace _workspace;
        private readonly WindowThread _window;
        private readonly DeviceTools _device;
        private readonly IClock _clock;

        public FileTools(Workspace workspace, WindowThread window, DeviceTools device, IClock clock) => (_workspace, _window, _device, _clock) = (workspace, window, device, clock);

        /// <param name="getTools">Those of the access.</param>
        /// <param name="files">Of the access.</param>
        public IEnumerable<Tool> Create(Func<ToolCatalog> getTools, NewFiles files)
        {
            var from = ToolArgument.Text("from", "\"next\" of the part before.");
            var version = ToolArgument.Number("version", "The number of a version from get_open_file.", 1, 999999999, true);
            var settingsOnly = ToolArgument.Boolean("settingsOnly", "Without measured values and others that can only be read. This is usual.");
            var description = ToolArgument.Text("description", "An id from list_descriptions, or \"open-file\".");
            yield return new Tool
            {
                Name = "list_descriptions", Needs = new[] { AgentFunctions.Files }, Run = ListDescriptions, Arguments = new[] { from },
                Description = "Lists the device descriptions that the program has: shipped ones, those in its folder, and that of the open file. Those with mistakes have no id and cannot be used."
            };
            yield return new Tool
            {
                Name = "get_description", Needs = new[] { AgentFunctions.Files }, Run = GetDescription, ResultForLog = result => ChangeReader.HideText(result, "text"),
                Description = "Gives the YAML text of a description in parts, and the problems found in it. It is the example for a new description. Values of secret parameters are replaced by \"(hidden)\".",
                Arguments = new[]
                {
                    ToolArgument.Text("description", "An id from list_descriptions, or \"open-file\".", true),
                    ToolArgument.Number("firstLine", "From 1; \"next\" of the part before.", 1, 999999999),
                    ToolArgument.Number("lines", "At most so many lines.", 1, MaxLines)
                }
            };
            yield return new Tool
            {
                Name = "get_open_file", Needs = new[] { AgentFunctions.Files }, Run = call => _window.Run(() => DescribeFile(call)), Arguments = new[] { from },
                Description = "Tells which parameter file is open in the window, and its versions: number, time, origin, comment and device. Only the person can open another one."
            };
            yield return new Tool
            {
                Name = "read_saved_values", Needs = new[] { AgentFunctions.Files }, Run = call => _window.Run(() => ReadSaved(call)),
                Description = "Gives the values of one version in the open file. They are from the time of this version, not from now.",
                Arguments = new[]
                {
                    version, ToolArgument.Texts("numbers", "Only these numbers, for example \"P01.05\".", DeviceTools.PageRows),
                    ToolArgument.Text("search", "Only those with this text in number, name or description."), from
                }
            };
            yield return new Tool
            {
                Name = "compare_saved_versions", Needs = new[] { AgentFunctions.Files }, Run = call => _window.Run(() => CompareSaved(call)),
                Description = "Gives the differences between two versions in the open file.",
                Arguments = new[]
                {
                    ToolArgument.Number("first", "The number of a version.", 1, 999999999, true), ToolArgument.Number("second", "The number of another version.", 1, 999999999, true), settingsOnly, from
                }
            };
            yield return new Tool
            {
                Name = "compare_with_device", Needs = new[] { AgentFunctions.Files | AgentFunctions.Read }, IsLong = true, Run = CompareWithDevice,
                Description = "Reads the connected device now and gives the differences to one version in the open file. With \"from\" it goes on with what was read before.",
                Arguments = new[] { version, settingsOnly, from }
            };
            yield return new Tool
            {
                Name = "create_file", Needs = new[] { AgentFunctions.ChangeFiles }, IsLong = true, IsReadOnly = false, Run = call => CreateFile(call, getTools(), files),
                ForLog = arguments => ChangeReader.HideText(ChangeReader.HideSecrets(arguments, "values", null), "text"),
                Description = "Creates a new parameter file in the folder that the person has chosen, with a description and one version of values. It never replaces a file. Give either \"text\" or \"description\". " +
                              "The file is not opened, and nothing is written to a device. Mistakes in the text are told with line and column.",
                Arguments = new[]
                {
                    ToolArgument.Text("name", "Only a name, without a folder.", true),
                    ToolArgument.Text("text", "A whole new description as YAML, with \"verified: false\" and \"agent: true\" under \"device\".", false, null, MaxDescription),
                    description,
                    ChangeReader.CreateArgument("values", "Values for the version, each parameter once, with either \"value\" or \"raw\".", MaxValues, false),
                    ToolArgument.Boolean("fromDevice", "True to read all values from the connected device instead; only with its description. Needs the permission: read."),
                    ToolArgument.Text("comment", "For the version.", false, null, MaxComment)
                }
            };
        }

        private async Task<JsonTree> ListDescriptions(ToolCall call)
        {
            var entries = await _device.GetDescriptions().ConfigureAwait(false);
            var open = await _window.Run(() => _workspace.File != null ? _workspace.GetPresentEntry() : null).ConfigureAwait(false);
            var ids = DeviceTools.GetIds(entries).ToDictionary(i => i.Value, i => i.Key);
            var rows = entries.Select(e => (Id: ids.TryGetValue(e, out var id) ? id : null, Entry: e)).Concat(open == null ? new (string Id, DescriptionEntry Entry)[0] : new[] { (Id: DeviceTools.OpenFile, Entry: open) }).ToList();
            var numbered = rows.Select((r, i) => (Number: (i + 1).ToString(CultureInfo.InvariantCulture), r.Id, r.Entry)).ToList();
            var start = FindStart(numbered.Select(n => n.Number).ToList(), call);
            var result = new JsonTree { { "count", numbered.Count } };
            DeviceTools.AddPage(result, "descriptions", numbered.Skip(start).ToList(), r => Describe(r.Id, r.Entry), r => r.Number);
            return result;
        }

        private static JsonTree Describe(string id, DescriptionEntry entry)
        {
            var result = new JsonTree();
            var device = entry.Description?.Device;
            if (id != null)
                result.Add("id", id);
            if (device != null)
                AddDevice(result, device);
            result.Add("place", id == DeviceTools.OpenFile ? id : entry.Place == DescriptionPlace.Shipped ? "shipped" : "folder");
            result.Add("file", Path.GetFileName(entry.Name));
            result.Add("problems", entry.Problems.Count);
            if (entry.Error != null)
                result.Add("cause", DeviceText.Get(entry.Error, "en"));
            else if (device == null)
                // Without the messages: nobody knows which of its parameters are secret.
                result.Add("mistakes", JsonTree.List(entry.Problems.Take(10).Select(p => CreateProblem(p, null))));
            return result;
        }

        private static void AddDevice(JsonTree target, DeviceInfo device)
        {
            target.Add("device", device.Id);
            target.Add("name", device.Name.Get("en"));
            target.Add("manufacturer", device.Manufacturer);
            target.Add("revision", device.Revision);
            target.Add("verified", device.IsVerified);
            target.Add("fromAgent", device.IsFromAgent);
        }

        private async Task<JsonTree> GetDescription(ToolCall call)
        {
            var entries = await _device.GetDescriptions().ConfigureAwait(false);
            var bytes = await _window.Run(() => _device.FindDescription(call.GetText("description"), entries).GetBytes()).ConfigureAwait(false);
            return await Task.Run(() =>
            {
                // Again, because the open file does not keep the problems.
                var read = DescriptionReader.Read(bytes, SafeZipReader.DescriptionName);
                var text = new DescriptionText(bytes, read.Value);
                var lines = text.Text.Split('\n');
                // The end of the last line begins no other one.
                var count = lines.Length > 1 && lines.Last().Length == 0 ? lines.Length - 1 : lines.Length;
                var first = call.GetInteger("firstLine") ?? 1;
                if (first > count)
                    throw ToolException.Argument("firstLine", $"The text has {count} lines.");
                var part = new StringBuilder();
                var next = first;
                for (; next <= count && next - first < (call.GetInteger("lines") ?? MaxLines); next++)
                {
                    var line = lines[next - 1].TrimEnd('\r');
                    if (part.Length > 0 && part.Length + line.Length > DeviceTools.PageCharacters)
                        break;
                    part.Append(line).Append('\n');
                }

                var result = new JsonTree { { "lines", count }, { "firstLine", first }, { "text", part.ToString() } };
                if (next <= count)
                    result.Add("next", next);
                if (text.HasSecrets)
                    result.Add("note", $"Values of secret parameters are replaced by \"{DescriptionText.Replacement}\", so this text cannot be given back.");
                result.Add("problems", CreateProblems(read.Problems, text));
                return result;
            }).ConfigureAwait(false);
        }

        /// <param name="text">Takes out secret values; null if the agent has made the text.</param>
        internal static JsonTree CreateProblems(IReadOnlyList<Problem> problems, DescriptionText text = null) =>
            JsonTree.List(problems.OrderBy(p => p.Severity).Take(MaxProblems).Select(p => CreateProblem(p, text == null ? ProblemText.Get(p, "en") : text.Hide(p))));

        private static JsonTree CreateProblem(Problem problem, string message)
        {
            var result = new JsonTree();
            if (problem.Line != null)
                result.Add("line", problem.Line.Value);
            if (problem.Column != null)
                result.Add("column", problem.Column.Value);
            result.Add("severity", AgentValues.GetName(problem.Severity));
            result.Add("code", ProblemText.KeyOf(problem.Code));
            if (message == null)
                return result;
            if (problem.Subject != null)
                result.Add("subject", problem.Subject);
            result.Add("message", message);
            return result;
        }

        private ParameterArchive RequireFile() => _workspace.File ?? throw new ToolException("no-file", "No file is open in the window.");

        private static ValueVersion FindVersion(ParameterArchive file, ToolCall call, string argument) =>
            file.Versions.FirstOrDefault(v => v.Number == call.GetInteger(argument)) ?? throw ToolException.Argument(argument, "The open file has no such version.");

        private JsonTree DescribeFile(ToolCall call)
        {
            var file = RequireFile();
            var device = new JsonTree();
            AddDevice(device, file.Description.Device);
            var start = FindStart(file.Versions.Select(v => v.Number.ToString(CultureInfo.InvariantCulture)).ToList(), call);
            var result = new JsonTree { { "file", Path.GetFileName(file.Path) }, { "description", device }, { "count", file.Versions.Count } };
            DeviceTools.AddPage(result, "versions", file.Versions.Skip(start).ToList(), v => Describe(v, file.Description), v => v.Number.ToString(CultureInfo.InvariantCulture));
            return result;
        }

        private static JsonTree Describe(ValueVersion version, DeviceDescription description)
        {
            var result = new JsonTree
            {
                { "number", version.Number }, { "time", version.Created.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture) }, { "origin", AgentValues.GetName(version.Origin) }, { "complete", version.IsComplete }
            };
            if (version.Comment != null)
                result.Add("comment", version.Comment);
            if (version.Agent != null)
                result.Add("agent", version.Agent);
            if (version.Device != null)
            {
                var device = new JsonTree();
                new AgentValues(description).AddIdentity(device, version.Device);
                result.Add("device", device);
            }

            return result;
        }

        private JsonTree ReadSaved(ToolCall call)
        {
            var file = RequireFile();
            var version = FindVersion(file, call, "version");
            var numbers = call.GetTexts("numbers");
            if (numbers != null && call.Has("search"))
                throw ToolException.Argument("search", "Either \"numbers\" or \"search\" is possible.");
            var items = numbers != null ? numbers.SelectMany(n => DeviceTools.FindItems(file.Description, n)).Distinct().ToList() : DeviceTools.Filter(file.Description.Items, call.GetText("search"));
            var start = DeviceTools.FindStart(items, call);
            var (values, source) = (new AgentValues(file.Description), new VersionSource(version));
            var result = new JsonTree { { "version", version.Number }, { "count", items.Count } };
            DeviceTools.AddPage(result, "values", items.Skip(start).ToList(), i => values.CreateValue(i, source), i => i.Key.ToString());
            if (numbers == null && start == 0)
                AddKeys(result, "unknown", GetUnknown(file.Description, version));
            return result;
        }

        private JsonTree CompareSaved(ToolCall call)
        {
            var file = RequireFile();
            return Compare(call, file.Description, FindVersion(file, call, "first"), FindVersion(file, call, "second"), null);
        }

        private Task<JsonTree> CompareWithDevice(ToolCall call) => _device.WhenFree(call, async (entries, adapters) =>
        {
            var file = RequireFile();
            var version = FindVersion(file, call, "version");
            if (_workspace.Connection != ConnectionState.Online)
                throw DeviceTools.CreateNotConnected();
            var items = file.Description.Items.Where(i => i.Access != Access.Write && !AgentValues.IsSecret(i) && VersionComparer.IsCompared(i, GetMode(call))).ToList();
            if (!call.Has("from"))
                await ReadDevice(call, items);
            var values = _workspace.DeviceValues;
            if (items.Any(i => values.Find(i.Key) == null && values.FindUnread(i.Key) == null))
                throw ToolException.Argument("from", "The values from before are not there any more. Begin again without \"from\".");
            return Compare(call, file.Description, version, CreateVersion(items, ValueOrigin.Device), _device.CreateDevice());
        });

        /// <summary>Reads these items now; it ends with their values, or reasons, in the workspace.</summary>
        private async Task ReadDevice(ToolCall call, IReadOnlyList<Item> items)
        {
            var read = await _device.Operate(call, () => _workspace.ReadItems(items.Select(i => i.Key).ToList()));
            if (read == null)
                throw _workspace.Connection == ConnectionState.Lost ? DeviceTools.CreateLost(_workspace.LossReason == null ? null : DeviceText.Get(_workspace.LossReason, null, "en")) : DeviceTools.CreateCancelled(call);
            if (read.End == ReadEnd.Cancelled)
                throw DeviceTools.CreateCancelled(call);
            if (read.End != ReadEnd.Finished)
                throw DeviceTools.CreateLost(read.PortFailure != null ? DeviceText.Get(read.PortFailure, "en") : DeviceText.Get(read.End, "en"));
        }

        /// <summary>A draft with the values of the device for these items only; for every other one it says why there is none.</summary>
        private ValueVersion CreateVersion(IReadOnlyList<Item> items, ValueOrigin origin, string agent = null)
        {
            var (session, source) = (_workspace.Session, _workspace.DeviceValues);
            var values = items.Where(i => source.Find(i.Key) != null).ToDictionary(i => i.Key, i => source.Find(i.Key));
            var unread = session.Description.Items.Where(i => !values.ContainsKey(i.Key)).ToDictionary(i => i.Key,
                i => i.Access == Access.Write ? UnreadReason.WriteOnly : AgentValues.IsSecret(i) ? UnreadReason.Secret : source.FindUnread(i.Key) ?? UnreadReason.Cancelled);
            return DeviceReader.CreateVersion(session, new ItemValues(values, unread, ReadEnd.Finished, null), _clock.Now, origin, _workspace.Program, agent);
        }

        private static ComparisonMode GetMode(ToolCall call) => call.GetBoolean("settingsOnly", true) ? ComparisonMode.Settings : ComparisonMode.Everything;

        /// <param name="device">Null if the second one is a version too.</param>
        private static JsonTree Compare(ToolCall call, DeviceDescription description, ValueVersion first, ValueVersion second, JsonTree device)
        {
            var (values, mode) = (new AgentValues(description), GetMode(call));
            // Even whether a secret value has changed is not told. Neither are the values of an item that the description does not have.
            var differences = VersionComparer.Compare(description, first, second, mode)
                .Where(d => d.Item != null && !AgentValues.IsSecret(d.Item) && (device == null || d.Item.Access != Access.Write)).ToList();
            var start = 0;
            if (call.Has("from"))
            {
                // By its place in the description: a difference can be gone.
                var order = description.Items.Select((item, i) => (item.Key, i)).ToDictionary(p => p.Key, p => p.i);
                if (!ItemKey.TryParse(call.GetText("from"), out var key) || !order.TryGetValue(key, out var place))
                    throw ToolException.Argument("from", "It has to be \"next\" of the part before.");
                start = differences.TakeWhile(d => order[d.Key] < place).Count();
            }

            var result = new JsonTree { { "first", first.Number } };
            if (device == null)
                result.Add("second", second.Number);
            else
                result.Add("device", device);
            result.Add("count", differences.Count);
            DeviceTools.AddPage(result, "differences", differences.Skip(start).ToList(), d => new JsonTree
            {
                { "number", d.Key.ToString() }, { "name", d.Item.Name?.Get("en") }, { "kind", AgentValues.GetName(d.Kind) },
                { "first", CreateSide(d.Item, first) }, { device == null ? "second" : "present", CreateSide(d.Item, second) }
            }, d => d.Key.ToString());
            if (start == 0)
                AddKeys(result, "notCompared", description.Items.Where(AgentValues.IsSecret).Select(i => i.Key).Concat(GetUnknown(description, first)).Concat(GetUnknown(description, second)));
            return result;

            JsonTree CreateSide(Item item, ValueVersion version) => version.Find(item.Key) is RawValue raw ? values.CreateState(item, raw, version) :
                new JsonTree { { "unread", version.Unread.TryGetValue(item.Key, out var reason) ? AgentValues.GetName(reason) : "not-read" } };
        }

        private static IEnumerable<ItemKey> GetUnknown(DeviceDescription description, ValueVersion version) => version.Values.Keys.Where(k => description.Find(k) == null);

        private static void AddKeys(JsonTree target, string name, IEnumerable<ItemKey> keys)
        {
            var all = keys.Select(k => k.ToString()).Distinct().ToList();
            if (all.Count > 0)
                target.Add(name, JsonTree.List(all.Take(DeviceTools.PageRows)));
        }

        private static int FindStart(IReadOnlyList<string> keys, ToolCall call)
        {
            var index = call.Has("from") ? keys.ToList().IndexOf(call.GetText("from")) : 0;
            return index >= 0 ? index : throw ToolException.Argument("from", "It has to be \"next\" of the part before.");
        }

        private async Task<JsonTree> CreateFile(ToolCall call, ToolCatalog tools, NewFiles files)
        {
            var name = NewFiles.CheckName(call.GetText("name"));
            var isFromDevice = call.GetBoolean("fromDevice", false);
            var changes = call.GetObjects("values");
            if (call.Has("text") == call.Has("description"))
                throw ToolException.Argument("text", "Either \"text\" or \"description\" is needed.");
            if (isFromDevice && !tools.Functions.HasFlag(AgentFunctions.Read))
                throw ToolCatalog.CreateNotPermitted("read");
            if (isFromDevice && changes != null)
                throw ToolException.Argument("fromDevice", "Either \"values\" or \"fromDevice\" is possible.");
            if (isFromDevice && call.Has("text"))
                throw ToolException.Argument("fromDevice", "The device is connected with another description. Create the file without values; the person can open it and connect with it.");
            if (changes != null)
                ChangeReader.CheckForm("values", changes);

            if (isFromDevice)
                return await _device.WhenFree(call, async (entries, adapters) =>
                {
                    if (_workspace.Connection != ConnectionState.Online)
                        throw DeviceTools.CreateNotConnected();
                    var entry = _device.FindDescription(call.GetText("description"), entries);
                    if (_workspace.GetPresentEntry()?.HasSameBytes(entry) != true)
                        throw new ToolException("other-description", "The connected device belongs to another description.");
                    var items = _workspace.Session.Description.Items.Where(i => i.Access != Access.Write && !AgentValues.IsSecret(i)).ToList();
                    await ReadDevice(call, items);
                    call.Token.ThrowIfCancellationRequested();
                    var version = CreateVersion(items, ValueOrigin.Device, FileChangePlan.GetAgent(call.Session.AgentName)).WithComment(call.GetText("comment"));
                    return await Task.Run(() => Save(call, tools, files, name, entry.GetBytes(), version));
                }).ConfigureAwait(false);

            byte[] bytes;
            DeviceDescription description;
            if (call.Has("text"))
                (bytes, description) = await Task.Run(() => ReadText(call.GetText("text"))).ConfigureAwait(false);
            else
            {
                var entries = await _device.GetDescriptions().ConfigureAwait(false);
                (bytes, description) = await _window.Run(() =>
                {
                    var entry = _device.FindDescription(call.GetText("description"), entries);
                    return (entry.GetBytes(), entry.Description);
                }).ConfigureAwait(false);
            }

            var reader = new ChangeReader(description);
            var nothing = new ValueVersion(description, _clock.Now, ValueOrigin.Manual, _workspace.Program, new Dictionary<ItemKey, RawValue>());
            var values = changes == null ? nothing.Values : await reader.ReadForFile(changes, nothing).ConfigureAwait(false);
            if (reader.Reasons.Count > 0)
                throw reader.CreateRefusal("These values are not possible, so the file was not created.");
            call.Token.ThrowIfCancellationRequested();
            return Save(call, tools, files, name, bytes, new ValueVersion(description, _clock.Now, ValueOrigin.Manual, _workspace.Program, values, agent: FileChangePlan.GetAgent(call.Session.AgentName)).WithComment(call.GetText("comment")));
        }

        private static (byte[] Bytes, DeviceDescription Description) ReadText(string text)
        {
            var bytes = new UTF8Encoding(false).GetBytes(text);
            var read = DescriptionReader.Read(bytes, SafeZipReader.DescriptionName);
            try
            {
                if (read.Value == null)
                    throw new FileChangeException(FileObstacle.InvalidDescription, "The description has mistakes.", read.Problems);
                FileChangePlan.RequireMarks(read.Value);
            }
            catch (FileChangeException e)
            {
                throw CreateError(e);
            }

            return (bytes, read.Value);
        }

        private static JsonTree Save(ToolCall call, ToolCatalog tools, NewFiles files, string name, byte[] description, ValueVersion version)
        {
            var (file, length, problems) = files.Create(name, description, version);
            tools.Write("file", new JsonTree { { "request", call.Request }, { "name", name }, { "length", length }, { "sha256", file.Hash } }, true);
            return new JsonTree { { "path", file.Path }, { "version", 1 }, { "values", file.Versions[0].Values.Count }, { "complete", file.Versions[0].IsComplete }, { "warnings", CreateProblems(problems, call.Has("text") ? null : new DescriptionText(description, file.Description)) } };
        }

        /// <summary>The code for what the workspace refuses.</summary>
        internal static ToolException CreateError(FileChangeException error)
        {
            switch (error.Obstacle)
            {
                case FileObstacle.NoFile:
                    return new ToolException("no-file", error.Message);
                case FileObstacle.Busy:
                case FileObstacle.Connected:
                    return new ToolException("busy", error.Message);
                case FileObstacle.UnsavedChanges:
                    return new ToolException("unsaved-changes", error.Message);
                case FileObstacle.UnknownVersion:
                    return ToolException.Argument("version", error.Message);
                case FileObstacle.InvalidDescription:
                case FileObstacle.NotMarked:
                    return new ToolException("invalid-description", error.Message, ("problems", CreateProblems(error.Problems)));
                case FileObstacle.OtherDevice:
                    return new ToolException("other-description", error.Message);
                default:
                    return new ToolException("refused-proposal", "This is not possible, so the person was not asked.", ("reasons", JsonTree.List(new[]
                    {
                        AgentValues.CreateReason(null, error.Obstacle == FileObstacle.NoDifference ? "nothing-to-write" : error.Obstacle == FileObstacle.ValueLost ? "value-lost" : "invalid-value", error.Message)
                    })));
            }
        }
    }
}
