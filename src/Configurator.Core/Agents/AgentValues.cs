using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;

namespace Configurator.Core.Agents
{
    /// <summary>
    /// The only way for values, limits and texts of parameters to agents and their log (research R-10 of specs/008-mcp-server). A secret value never leaves
    /// this class, whatever its state is; not even whether there is one. Texts are English, with a decimal point.
    /// </summary>
    internal sealed class AgentValues
    {
        private const string Language = "en";
        private static readonly Regex WordStart = new Regex("(?<=[a-z0-9])[A-Z]", RegexOptions.CultureInvariant);

        private static readonly IReadOnlyDictionary<ItemFlags, string> Marks = new Dictionary<ItemFlags, string>
        {
            [ItemFlags.Dangerous] = "dangerous", [ItemFlags.Communication] = "communication", [ItemFlags.DeviceSpecific] = "device-specific",
            [ItemFlags.Secret] = "secret", [ItemFlags.Volatile] = "measured"
        };

        private readonly DeviceDescription _description;

        public AgentValues(DeviceDescription description) => _description = description ?? throw new ArgumentNullException(nameof(description));

        /// <summary>A name that does not depend on the language, for example "invalid-response".</summary>
        public static string GetName(Enum code) => WordStart.Replace(code.ToString(), m => "-" + m.Value).ToLowerInvariant();

        /// <summary>"Value" in contracts/mcp-tools.md.</summary>
        public JsonTree CreateValue(Item item, IRowSource source)
        {
            var result = new JsonTree { { "number", item.Key.ToString() }, { "name", item.Name?.Get(Language) } };
            if (IsSecret(item))
            {
                result.Add("hidden", true);
                return result;
            }

            // As the window shows it.
            var value = new RowValues(_description) { Source = source, Language = Language, Culture = CultureInfo.InvariantCulture }.Get(new Row(RowKind.Parameter, null, item: item));
            var raw = source.Find(item.Key);
            if (raw == null)
            {
                result.Add("unread", source.FindUnread(item.Key) is UnreadReason reason ? GetName(reason) : "not-read");
                return result;
            }

            if (HasSecretScale(item))
                // The value and the raw value together would tell the secret one.
                result.Add("note", "The scale of this value is held back.");
            else
            {
                result.Add("value", value.Text);
                if (value.Unit.Length > 0)
                    result.Add("unit", value.Unit);
                if (value.Reason != null)
                    result.Add("note", value.Reason);
            }

            result.Add("raw", CreateRaw(raw));
            return result;
        }

        /// <summary>A value of an item that is not secret: as the window shows it, and raw.</summary>
        /// <param name="values">Those that belong together with it, because they may be its scale.</param>
        public JsonTree CreateState(Item item, RawValue raw, IValueLookup values)
        {
            if (IsSecret(item))
                return new JsonTree { { "hidden", true } };
            if (raw == null)
                return JsonTree.Null;
            var result = new JsonTree();
            if (!HasSecretScale(item))
                result.Add("value", new RowValues(_description) { Language = Language, Culture = CultureInfo.InvariantCulture }.Format(item, raw, values));
            result.Add("raw", CreateRaw(raw));
            return result;
        }

        /// <summary>
        /// Whether scale, limits or condition of the item need a secret value. By trying values an agent could find that one out, so it must not learn
        /// whether a value is possible.
        /// </summary>
        public bool DependsOnSecret(Item item) =>
            ItemDependencies.OfValue(_description, item).Concat(ItemDependencies.OfCondition(_description, item)).Any(i => i != item && IsSecret(i));

        /// <summary>Why a change is refused, with the nearest values that are possible.</summary>
        public JsonTree CreateReason(Exclusion exclusion)
        {
            var result = CreateReason(exclusion.Key.ToString(), GetName(exclusion.Reason), DeviceText.Get(exclusion, Language));
            AddNearest(result, exclusion.Input);
            return result;
        }

        public JsonTree CreateReason(Item item, InputResult input)
        {
            var result = CreateReason(item.Key.ToString(), input.Status == InputStatus.Undetermined ? "undetermined-value" : "invalid-value", DeviceText.Get(input, Language));
            AddNearest(result, input);
            return result;
        }

        /// <param name="number">Null if it is not about one change.</param>
        public static JsonTree CreateReason(string number, string reason, string message)
        {
            var result = new JsonTree();
            if (number != null)
                result.Add("number", number);
            result.Add("reason", reason);
            result.Add("message", message);
            return result;
        }

        private static void AddNearest(JsonTree reason, InputResult input)
        {
            if (input?.Lower != null)
                reason.Add("below", input.Lower.GetText(Language));
            if (input?.Upper != null)
                reason.Add("above", input.Upper.GetText(Language));
        }

        /// <summary>What the description tells about a parameter.</summary>
        public JsonTree CreateParameter(Item item)
        {
            var r = item.Representation;
            var result = new JsonTree { { "number", item.Key.ToString() }, { "name", item.Name?.Get(Language) } };
            AddText("group", item.Parameter.Group?.Name.Get(Language));
            result.Add("type", DataTypes.Names.First(n => n.Value == r.Type).Key);
            if (r.Type == DataType.Text)
                result.Add("length", r.Length);
            AddText("unit", r.Unit?.Get(Language));
            AddLimit("min", r.Min);
            AddLimit("max", r.Max);
            if (r.Step != null)
                result.Add("step", Format(r.Step.Value));
            if (r.Options != null)
                result.Add("options", CreateNames(r.Options.Values));
            if (r.Special.Count > 0)
                result.Add("special", CreateNames(r.Special));
            if (r.Bits != null)
                result.Add("bits", JsonTree.List(r.Bits.Select(b => new JsonTree { { "bit", b.Key }, { "name", b.Value.Get(Language) } })));
            if (r.Default != null)
                result.Add("default", IsSecret(item) ? new JsonTree { { "hidden", true } } : CreateDefault(r));
            result.Add("access", item.Access == Access.Read ? "read" : item.Access == Access.Write ? "write" : "read-write");
            var marks = Marks.Where(m => item.Flags.HasFlag(m.Key)).Select(m => m.Value).ToList();
            if (marks.Count > 0)
                result.Add("marks", JsonTree.List(marks));
            AddText("description", item.Description?.Get(Language));
            // Only the texts: whether a condition is fulfilled could tell a secret value.
            AddCondition("visibleIf", item.VisibleIf);
            AddCondition("writeIf", item.WriteIf);
            return result;

            void AddText(string name, string text)
            {
                if (!string.IsNullOrWhiteSpace(text))
                    result.Add(name, text.Trim());
            }

            void AddCondition(string name, Condition condition)
            {
                if (condition != null)
                    result.Add(name, _description.GetText(condition)?.Get(Language) ?? "There is a condition without an explanation.");
            }

            void AddLimit(string name, NumberOrReference limit)
            {
                if (limit?.Reference != null)
                    result.Add(name, new JsonTree { { "parameter", limit.Reference.GetKey(item).ToString() } });
                else if (limit?.Constant != null)
                    result.Add(name, Format(limit.Constant.Value));
            }
        }

        /// <summary>What a device told about itself.</summary>
        public void AddIdentity(JsonTree target, DeviceIdentity identity)
        {
            var rules = _description.Identification;
            var hidden = new List<string>();
            Add("model", rules.Model, identity?.Model);
            Add("serial", rules.Serial, identity?.Serial);
            Add("firmware", rules.Firmware, identity?.Firmware);
            if (hidden.Count > 0)
                target.Add("hidden", JsonTree.List(hidden));

            void Add(string name, ItemReference reference, string text)
            {
                if (IsSecret(reference))
                    hidden.Add(name);
                else if (text != null)
                    target.Add(name, text);
            }
        }

        /// <summary>The comparison of the device with its description and with the file.</summary>
        public JsonTree CreateIdentity(IdentityResult result) => new JsonTree
        {
            { "state", GetName(result.State) },
            {
                "checks", JsonTree.List(result.Checks.Select(c =>
                {
                    var rules = _description.Identification;
                    var reference = c.Property == IdentityProperty.Rule ? c.Rule.Item : c.Property == IdentityProperty.Model ? rules.Model : c.Property == IdentityProperty.Serial ? rules.Serial : rules.Firmware;
                    var check = new JsonTree { { "property", GetName(c.Property) }, { "state", GetName(c.State) } };
                    if (c.Property == IdentityProperty.Rule)
                        check.Add("parameter", c.Rule.Item.Key.ToString());
                    if (IsSecret(reference))
                        check.Add("hidden", true);
                    else
                    {
                        if (c.Expected != null)
                            check.Add("expected", c.Expected);
                        if (c.Actual != null)
                            check.Add("actual", c.Actual);
                    }

                    return check;
                }))
            }
        };

        /// <summary>As in values-json.md of specs/001-device-file-format.</summary>
        private static JsonTree CreateRaw(RawValue raw) => JsonTree.Parse(Encoding.UTF8.GetBytes(VersionWriter.ToJson(raw)));

        private static JsonTree CreateNames(IEnumerable<NamedValue> values) =>
            JsonTree.List(values.Select(v => new JsonTree { { "raw", CreateRaw(v.Value) }, { "name", v.Name.Get(Language) } }));

        private static JsonTree CreateDefault(Representation r)
        {
            var (constant, special) = (r.Default.Constant, r.Default.Special);
            if (special != null)
                return JsonTree.Of(r.FindSpecial(special)?.Name.Get(Language) ?? special.ToString());
            var option = r.Options == null || !(constant.Number is decimal number) || number != decimal.Truncate(number) || Math.Abs(number) > uint.MaxValue ? null : r.Options.Find(RawValue.FromInteger((long)number));
            return JsonTree.Of(option?.Name.Get(Language) ?? (constant.Boolean != null ? constant.Boolean.Value ? "1" : "0" :
                r.Type != DataType.Text && constant.Number != null ? Format(constant.Number.Value) : constant.Text));
        }

        private static string Format(decimal number) => number.ToString("0.#############################", CultureInfo.InvariantCulture);

        public static bool IsSecret(Item item) => item.Flags.HasFlag(ItemFlags.Secret);

        private bool IsSecret(ItemReference reference) => reference != null && _description.Find(reference.Key) is Item item && (IsSecret(item) || HasSecretScale(item));

        private bool HasSecretScale(Item item) => ItemDependencies.WithScales(_description, new[] { item }).Any(IsSecret);
    }
}
