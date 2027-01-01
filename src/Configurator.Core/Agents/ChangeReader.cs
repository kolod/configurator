using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;

namespace Configurator.Core.Agents
{
    /// <summary>Reads a list of changes of an agent, for a device or a file, and collects everything that is wrong with it.</summary>
    internal sealed class ChangeReader
    {
        private readonly DeviceDescription _description;
        private readonly AgentValues _texts;
        private readonly List<JsonTree> _reasons = new List<JsonTree>();

        public ChangeReader(DeviceDescription description) => (_description, _texts) = (description, new AgentValues(description));

        /// <summary>"reasons" in contracts/mcp-tools.md.</summary>
        public List<JsonTree> Reasons => _reasons;

        /// <param name="isRequired">Whether the list has to be there.</param>
        public static ToolArgument CreateArgument(string name, string description, int max, bool isRequired = true) => ToolArgument.Objects(name, description, max, isRequired,
            ToolArgument.Text("number", "The number from list_parameters, for example \"P01.05\" or \"P01.05[2]\".", true),
            ToolArgument.Text("value", "The new value as read_parameters shows it, without the unit: a number with a decimal point, or the name of an option."),
            ToolArgument.Any("raw", "The new raw value, as in read_parameters."));

        /// <exception cref="ToolException">The form is wrong.</exception>
        public static void CheckForm(string name, IReadOnlyList<JsonTree> changes)
        {
            foreach (var change in changes)
                if (change["value"].IsMissing() == change["raw"].IsMissing())
                    throw ToolException.Argument(name, "Each change needs either \"value\" or \"raw\".");
            if (changes.GroupBy(c => c["number"].Text).Any(g => g.Count() > 1))
                throw ToolException.Argument(name, "A parameter is there twice.");
        }

        public ToolException CreateRefusal(string message = "The changes are not possible, so the person was not asked. Correct them and propose all of them again.") =>
            new ToolException("refused-proposal", message, ("reasons", JsonTree.List(_reasons)));

        /// <summary>The raw values of all changes that can be told already; whether they are possible is checked later.</summary>
        /// <param name="values">The present ones.</param>
        /// <param name="readMore">Reads what is needed of them, or null if all are there.</param>
        public async Task<Dictionary<ItemKey, RawValue>> Read(IReadOnlyList<JsonTree> changes, Func<IValueLookup> values, Func<IReadOnlyList<ItemKey>, Task> readMore = null)
        {
            var result = new Dictionary<ItemKey, RawValue>();
            var waiting = new Dictionary<Item, string>();
            foreach (var change in changes)
            {
                var number = change["number"].Text;
                var item = _description.Find(number);
                if (item == null)
                    _reasons.Add(AgentValues.CreateReason(Shorten(number), "unknown-item", _description.Parameters.Any(p => p.Number == number)
                        ? "This parameter has several values. Name each one, for example \"P01.05[2]\"." : "The device has no such parameter."));
                else if (AgentValues.IsSecret(item))
                    // Without looking at the value: any other answer would tell something about the secret one.
                    _reasons.Add(AgentValues.CreateReason(number, "secret", "A secret parameter can only be changed by the person."));
                else if (_texts.DependsOnSecret(item))
                    _reasons.Add(AgentValues.CreateReason(number, "depends-on-secret", "Whether a value is possible depends on a secret parameter, so only the person can change this one."));
                else if (!change["value"].IsMissing())
                    waiting.Add(item, change["value"].Text);
                else if (VersionReader.ReadRaw(change["raw"].ToString(), item) is RawValue raw)
                    result.Add(item.Key, raw);
                else
                    _reasons.Add(AgentValues.CreateReason(number, "invalid-value", "This is not a raw value of this parameter."));
            }

            // A text is a number in the scale that will be valid together with it, which can be the value of another parameter, also of a proposed one.
            var scales = waiting.Keys.ToDictionary(i => i, i => ItemDependencies.WithScales(_description, new[] { i }).Where(s => s != i).ToList());
            var unknown = scales.Values.SelectMany(s => s).Distinct().Where(s => !waiting.ContainsKey(s) && !result.ContainsKey(s.Key)).Select(s => s.Key).ToList();
            if (unknown.Count > 0 && readMore != null)
                await readMore(unknown);

            var input = new ValueInput(_description);
            var failed = new HashSet<Item>();
            while (waiting.Count > 0)
            {
                var item = waiting.Keys.FirstOrDefault(i => !scales[i].Any(waiting.ContainsKey)) ?? waiting.Keys.First();
                var raw = input.Read(item, waiting[item], new OverlaidValues(values(), result), out var checkedInput);
                waiting.Remove(item);
                if (raw != null)
                    result.Add(item.Key, raw);
                else if (scales[item].Any(failed.Contains))
                    _reasons.Add(AgentValues.CreateReason(item.Key.ToString(), "undetermined-value", "The new value of the parameter that is the scale of this one is not possible."));
                else
                    _reasons.Add(_texts.CreateReason(item, checkedInput));
                if (raw == null)
                    failed.Add(item);
            }

            return result;
        }

        /// <summary>The same for a version of a file, where every value is known, and the checks of an entry by hand.</summary>
        public async Task<IReadOnlyDictionary<ItemKey, RawValue>> ReadForFile(IReadOnlyList<JsonTree> changes, IValueLookup version)
        {
            var result = await Read(changes, () => version);
            var values = new OverlaidValues(version, result);
            var input = new ValueInput(_description);
            foreach (var key in result.Keys)
            {
                var item = _description.Find(key);
                if (item.IsDiagnostic || item.Access == Access.Write)
                    _reasons.Add(item.Access == Access.Read ? AgentValues.CreateReason(key.ToString(), "read-only", "This parameter can only be read, so it is no setting.")
                        : item.Access == Access.Write ? AgentValues.CreateReason(key.ToString(), "write-only", "This parameter cannot be read, so a file has no value of it.")
                        : AgentValues.CreateReason(key.ToString(), "volatile", "This is a measured value and no setting."));
                else if (input.Check(item, result[key], values) is InputResult check && check.Status != InputStatus.Valid)
                    _reasons.Add(_texts.CreateReason(item, check));
            }

            return result;
        }

        /// <summary>
        /// An agent can give a value for a secret parameter, or for one that does not exist and was perhaps meant to be secret. It is refused, but must not be
        /// in the log.
        /// </summary>
        /// <param name="name">Of the argument with the list.</param>
        /// <param name="description">Null hides every value.</param>
        public static JsonTree HideSecrets(JsonTree arguments, string name, DeviceDescription description)
        {
            return Replace(arguments, name, list => list.Kind != JsonKind.List ? Hidden() : JsonTree.List(list.Items.Select(c => c.Kind != JsonKind.Object ? Hidden() : Hide(c))));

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

        /// <summary>A description in the log: only how long it is, and which one (contracts/agent-log.md).</summary>
        public static JsonTree HideText(JsonTree tree, string name) => Replace(tree, name, value =>
        {
            var hidden = new JsonTree { { "hidden", true } };
            if (value.Kind != JsonKind.Text)
                return hidden;
            var bytes = Encoding.UTF8.GetBytes(value.Text);
            hidden.Add("length", bytes.Length);
            using (var sha = SHA256.Create())
                hidden.Add("sha256", string.Concat(sha.ComputeHash(bytes).Select(b => b.ToString("x2", CultureInfo.InvariantCulture))));
            return hidden;
        });

        /// <summary>The same object with another value of one member, if it is there.</summary>
        public static JsonTree Replace(JsonTree tree, string name, Func<JsonTree, JsonTree> change)
        {
            var result = new JsonTree();
            foreach (var member in tree.Members)
                result.Add(member.Key, member.Key == name && member.Value.Kind != JsonKind.Null ? change(member.Value) : member.Value);
            return result;
        }

        private static string Shorten(string number) => number.Length > 60 ? number.Substring(0, 60) : number;
    }

    internal static class JsonTreeExtensions
    {
        public static bool IsMissing(this JsonTree value) => value == null || value.Kind == JsonKind.Null;
    }
}
