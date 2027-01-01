using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Configurator.Core.Agents
{
    /// <summary>One argument of a tool, with its schema and its check.</summary>
    internal sealed class ToolArgument
    {
        private const int MaxText = 1000;
        private static readonly Regex Integer = new Regex(@"\A-?[0-9]{1,9}\z", RegexOptions.CultureInvariant);

        private readonly string _type;
        private readonly IReadOnlyList<string> _options;
        private readonly int _min;
        private readonly int _max;
        private readonly IReadOnlyList<ToolArgument> _parts;

        private ToolArgument(string type, string name, string description, bool isRequired, int min, int max, IReadOnlyList<string> options = null,
            IReadOnlyList<ToolArgument> parts = null)
        {
            _parts = parts;
            (_type, Name, Description, IsRequired) = (type, name, description, isRequired);
            (_min, _max, _options) = (min, max, options);
        }

        public string Name { get; }
        public string Description { get; }
        public bool IsRequired { get; }

        /// <param name="options">The only possible values, or null.</param>
        public static ToolArgument Text(string name, string description, bool isRequired = false, IReadOnlyList<string> options = null, int max = MaxText) =>
            new ToolArgument("string", name, description, isRequired, 1, max, options);

        public static ToolArgument Number(string name, string description, int min, int max, bool isRequired = false) =>
            new ToolArgument("integer", name, description, isRequired, min, max);

        public static ToolArgument Boolean(string name, string description) => new ToolArgument("boolean", name, description, false, 0, 0);

        /// <summary>At least one text and at most so many.</summary>
        public static ToolArgument Texts(string name, string description, int max, bool isRequired = false) =>
            new ToolArgument("array", name, description, isRequired, 1, max);

        /// <summary>A list of at least one and at most so many objects.</summary>
        public static ToolArgument Objects(string name, string description, int max, bool isRequired, params ToolArgument[] parts) =>
            new ToolArgument("objects", name, description, isRequired, 1, max, null, parts);

        /// <summary>Any value; whoever uses it checks it.</summary>
        public static ToolArgument Any(string name, string description) => new ToolArgument("any", name, description, false, 0, 0);

        /// <summary>For an object with these members and no others.</summary>
        public static JsonTree CreateSchema(IReadOnlyList<ToolArgument> members)
        {
            var properties = new JsonTree();
            foreach (var member in members)
                properties.Add(member.Name, member.CreateSchema());
            var schema = new JsonTree { { "type", "object" }, { "properties", properties } };
            if (members.Any(a => a.IsRequired))
                schema.Add("required", JsonTree.List(members.Where(a => a.IsRequired).Select(a => a.Name)));
            schema.Add("additionalProperties", false);
            return schema;
        }

        public JsonTree CreateSchema()
        {
            if (_type == "any")
                return new JsonTree { { "description", Description } };
            if (_type == "objects")
                return new JsonTree { { "type", "array" }, { "description", Description }, { "items", CreateSchema(_parts) }, { "minItems", _min }, { "maxItems", _max } };
            var schema = new JsonTree { { "type", _type }, { "description", Description } };
            if (_type == "string" && _max != MaxText)
                schema.Add("maxLength", _max);
            if (_options != null)
                schema.Add("enum", JsonTree.List(_options));
            if (_type == "integer")
            {
                schema.Add("minimum", _min);
                schema.Add("maximum", _max);
            }

            if (_type == "array")
            {
                schema.Add("items", new JsonTree { { "type", "string" } });
                schema.Add("minItems", _min);
                schema.Add("maxItems", _max);
            }

            return schema;
        }

        /// <exception cref="ToolException"/>
        public void Check(JsonTree value)
        {
            if (value == null || value.Kind == JsonKind.Null)
            {
                if (IsRequired)
                    throw ToolException.Argument(Name, $"\"{Name}\" is needed.");
                return;
            }

            switch (_type)
            {
                case "string":
                    if (!IsText(value, _max))
                        throw ToolException.Argument(Name, $"\"{Name}\" has to be a text of 1 to {_max} characters.");
                    if (_options != null && !_options.Contains(value.Text))
                        throw ToolException.Argument(Name, $"\"{Name}\" has to be one of: {string.Join(", ", _options)}.");
                    break;
                case "integer":
                    if (value.Kind != JsonKind.Number || !Integer.IsMatch(value.Text) || int.Parse(value.Text, System.Globalization.CultureInfo.InvariantCulture) is var number && (number < _min || number > _max))
                        throw ToolException.Argument(Name, $"\"{Name}\" has to be a whole number from {_min} to {_max}.");
                    break;
                case "any":
                    break;
                case "objects":
                    if (value.Kind != JsonKind.List || value.Items.Count < _min || value.Items.Count > _max || value.Items.Any(i => i.Kind != JsonKind.Object))
                        throw ToolException.Argument(Name, $"\"{Name}\" has to be a list of {_min} to {_max} objects.");
                    foreach (var item in value.Items)
                    {
                        if (item.Members.Any(m => _parts.All(p => p.Name != m.Key)))
                            throw ToolException.Argument(Name, $"In \"{Name}\" only these are possible: {string.Join(", ", _parts.Select(p => p.Name))}.");
                        foreach (var part in _parts)
                            part.Check(item[part.Name]);
                    }

                    break;
                case "boolean":
                    if (value.Kind != JsonKind.Boolean)
                        throw ToolException.Argument(Name, $"\"{Name}\" has to be true or false.");
                    break;
                default:
                    if (value.Kind != JsonKind.List || value.Items.Count < _min || value.Items.Count > _max || !value.Items.All(i => IsText(i, MaxText) || i.Kind == JsonKind.Number))
                        throw ToolException.Argument(Name, $"\"{Name}\" has to be a list of {_min} to {_max} texts.");
                    break;
            }
        }

        private static bool IsText(JsonTree value, int max) => value.Kind == JsonKind.Text && value.Text.Length >= 1 && value.Text.Length <= max;
    }

    /// <summary>One line of the table "Tools" in contracts/mcp-tools.md.</summary>
    internal sealed class Tool
    {
        public string Name { get; set; }

        /// <summary>For the language model.</summary>
        public string Description { get; set; }

        /// <summary>One of these sets of functions is enough; empty if it is always permitted.</summary>
        public IReadOnlyList<AgentFunctions> Needs { get; set; } = new AgentFunctions[0];

        public IReadOnlyList<ToolArgument> Arguments { get; set; } = new ToolArgument[0];

        /// <summary>It uses the device or waits, so that its answer is a stream with signs of life.</summary>
        public bool IsLong { get; set; }

        /// <summary>False if it leads to a change of a device or a file, which is not possible without the log (FR-043).</summary>
        public bool IsReadOnly { get; set; } = true;

        /// <summary>The arguments as they may be in the log; null if nothing has to be taken out. Called with arguments of any form, on any thread.</summary>
        public Func<JsonTree, JsonTree> ForLog { get; set; }

        /// <summary>The same for the result.</summary>
        public Func<JsonTree, JsonTree> ResultForLog { get; set; }

        /// <summary>
        /// Begun on any thread. Ends with the result, a <see cref="ToolException"/>, or an <see cref="OperationCanceledException"/> after
        /// <see cref="ToolCall.Token"/>.
        /// </summary>
        public Func<ToolCall, Task<JsonTree>> Run { get; set; }

        public bool IsPermitted(AgentFunctions functions) => Needs.Count == 0 || Needs.Any(n => (n & functions) == n);

        /// <summary>What the person has to permit, by name.</summary>
        public string GetMissing(AgentFunctions functions) => string.Join(" or ", Needs.Select(n => string.Join(" and ", FunctionNames.Get(n & ~functions))));

        public JsonTree CreateListing()
        {
            var description = Needs.Count == 0 ? Description : $"{Description} Needs the permission: {string.Join(" or ", Needs.Select(n => string.Join(" and ", FunctionNames.Get(n))))}.";
            return new JsonTree { { "name", Name }, { "description", description }, { "inputSchema", ToolArgument.CreateSchema(Arguments) }, { "annotations", new JsonTree { { "readOnlyHint", IsReadOnly }, { "openWorldHint", false } } } };
        }

        /// <exception cref="ToolException"/>
        public void Check(JsonTree arguments)
        {
            var unknown = arguments.Members.Select(m => m.Key).FirstOrDefault(n => Arguments.All(a => a.Name != n));
            if (unknown != null)
                throw ToolException.Argument(unknown.Length > 100 ? unknown.Substring(0, 100) : unknown, "This tool has no such argument.");
            foreach (var argument in Arguments)
                argument.Check(arguments[argument.Name]);
        }
    }
}
