using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Routing;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Archives
{
    /// <summary>Reads the values of one version (contracts/values-json.md).</summary>
    internal static class VersionReader
    {
        public const int FormatVersion = 1;

        private static readonly Regex Time = new Regex(
            @"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|[-+][0-9]{2}:[0-9]{2})\z",
            RegexOptions.CultureInvariant);

        private static readonly Regex Hex = new Regex(@"\A(?:[0-9A-Fa-f]{2})*\z", RegexOptions.CultureInvariant);

        /// <summary>The version, or null when there is at least one error.</summary>
        public static ValueVersion Read(byte[] content, int number, DeviceDescription description, ProblemList problems)
        {
            var root = JsonNodeReader.Read(content, problems);
            var fields = root == null ? null : NodeFields.Open(JsonNodeReader.WithoutNulls(root), problems, null, "{ }");
            if (fields == null)
                return null;

            var format = fields.Integer("format", 1, int.MaxValue, true);
            if (format > FormatVersion)
            {
                fields.Report(ProblemCode.FormatTooNew, fields.ValueNode("format"), format, FormatVersion);
                return null;
            }

            var id = ReadDescription(fields, description, out var revision);
            if (id != null && id != description.Device.Id)
                return null;

            var created = ReadTime(fields);
            var origin = fields.Choice("origin", VersionNames.Origins, true);
            var isMarkedComplete = fields.Boolean("complete", true);
            var program = ReadText(fields, "program", true);
            var comment = ReadText(fields, "comment");
            var author = ReadText(fields, "author");
            var agent = ReadAgent(fields);
            var device = ReadDevice(fields);
            var connection = ReadConnection(fields);
            var values = ReadValues(fields, description);
            var unread = ReadUnread(fields, description, values);
            fields.ReportUnknown(Severity.Warning);
            if (problems.HasErrors)
                return null;

            var isComplete = ValueVersion.HasEverything(description, values, unread);
            if (isMarkedComplete == true && !isComplete)
            {
                var node = fields.ValueNode("complete");
                problems.Add(Severity.Warning, ProblemCode.CompletenessMismatch, node.Line, node.Column, null);
            }

            return new ValueVersion(number, id, revision, created.Value, origin.Value, program, comment, author, device,
                connection, values, unread, isComplete && isMarkedComplete == true, agent);
        }

        /// <summary>One that cannot be shown as it is gives only a warning, because the values are more important.</summary>
        private static string ReadAgent(NodeFields fields)
        {
            var text = ReadText(fields, "agent");
            var agent = RouteIdentity.Clean(text);
            if (agent != text)
            {
                var node = fields.ValueNode("agent");
                fields.Problems.Add(Severity.Warning, ProblemCode.OutOfRange, node.Line, node.Column, fields.Subject, "agent", agent ?? "", "1 … 100");
            }

            return agent;
        }

        private static string ReadDescription(NodeFields root, DeviceDescription description, out int revision)
        {
            revision = 0;
            var fields = Open(root, "description", true);
            if (fields == null)
                return null;
            var id = ReadText(fields, "id", true);
            revision = fields.Integer("revision", 1, int.MaxValue, true) ?? 0;
            if (id != null && id != description.Device.Id)
                fields.Report(ProblemCode.ForeignVersion, fields.ValueNode("id"), id, description.Device.Id);
            fields.ReportUnknown(Severity.Warning);
            return id;
        }

        private static DateTimeOffset? ReadTime(NodeFields fields)
        {
            var text = ReadText(fields, "created", true);
            if (text == null)
                return null;
            if (Time.IsMatch(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                return time;
            fields.OutOfRange(fields.ValueNode("created"), "created", text, "YYYY-MM-DDThh:mm:ss+hh:mm");
            return null;
        }

        private static DeviceIdentity ReadDevice(NodeFields root)
        {
            var fields = Open(root, "device");
            if (fields == null)
                return null;
            var result = new DeviceIdentity(ReadText(fields, "model"), ReadText(fields, "firmware"), ReadText(fields, "serial"));
            fields.ReportUnknown(Severity.Warning);
            return result;
        }

        private static ConnectionData ReadConnection(NodeFields root)
        {
            var fields = Open(root, "connection");
            if (fields == null)
                return null;
            fields.Subject = "connection";
            var id = ReadText(fields, "interface", true);
            var typeName = ReadText(fields, "type", true);
            AdapterIdentity adapter = null;
            var adapterFields = Open(fields, "adapter");
            if (adapterFields != null)
            {
                adapter = new AdapterIdentity(ReadText(adapterFields, "serial"), ReadText(adapterFields, "vid"),
                    ReadText(adapterFields, "pid"), ReadText(adapterFields, "lastPort"));
                adapterFields.ReportUnknown(Severity.Warning);
            }

            if (typeName == null)
                return null;
            if (!InterfaceTypes.All.TryGetValue(typeName, out var type))
            {
                var node = fields.ValueNode("type");
                fields.Problems.Add(Severity.Warning, ProblemCode.UnknownInterface, node.Line, node.Column, fields.Subject, typeName);
                return new ConnectionData(id, typeName, null, adapter);
            }

            Route route = null;
            var isPossible = !type.UsesAdapter || TryReadRoute(fields, out route);
            var settings = type.ReadConnection(fields);
            fields.ReportUnknown(Severity.Warning);
            return new ConnectionData(id, typeName, isPossible ? settings : null, adapter, route);
        }

        /// <summary>
        /// False when there is a route, but not a usable one. That is only a warning, because the values are not affected; the connection
        /// must not be proposed then: without the route it would be a direct one, and lead to another device.
        /// </summary>
        private static bool TryReadRoute(NodeFields connection, out Route route)
        {
            route = null;
            var node = connection.ValueNode("route");
            if (node == null)
                return true;
            // Each mistake is an error for the reader of fields, but not here.
            var mistakes = new ProblemList(null);
            var fields = NodeFields.Open(JsonNodeReader.WithoutNulls(node), mistakes, connection.Subject, "route");
            if (fields != null)
            {
                var direction = fields.Choice("direction", VersionNames.Directions, true);
                var kind = fields.Choice("kind", VersionNames.RouteKinds, true);
                var host = ReadText(fields, "host", direction == RouteDirection.Calls);
                var port = fields.Integer("port", 1, 65535, true);
                var name = ReadText(fields, "name");
                var isHost = direction == RouteDirection.Waits ? !fields.Has("host") : host == null || Route.IsHost(host.Trim());
                if (!isHost)
                    fields.Report(ProblemCode.OutOfRange, fields.NameNode("host"), "host", host, "");
                if (!mistakes.HasErrors)
                    route = new Route(direction.Value, host, port.Value, kind.Value, name);
                fields.ReportUnknown(Severity.Warning);
            }

            foreach (var unknown in mistakes.Items.Where(p => p.Severity == Severity.Warning))
                connection.Problems.Add(unknown.Severity, unknown.Code, unknown.Line, unknown.Column, unknown.Subject, unknown.Arguments.ToArray());
            if (route != null)
                return true;
            var names = mistakes.Items.Where(p => p.Severity == Severity.Error).Select(p => p.Arguments.FirstOrDefault()).Distinct();
            connection.Problems.Add(Severity.Warning, ProblemCode.InvalidRoute, node.Line, node.Column, connection.Subject, string.Join(", ", names));
            return false;
        }

        private static Dictionary<ItemKey, RawValue> ReadValues(NodeFields root, DeviceDescription description)
        {
            var result = new Dictionary<ItemKey, RawValue>();
            foreach (var entry in Entries(root, "values", true))
            {
                root.Subject = entry.Key.Value;
                var key = FindKey(entry.Key, root, description, out var item);
                var value = item == null ? null : ReadKnown(entry.Value, item.Representation);
                if (value == null)
                {
                    value = ReadGeneric(entry.Value);
                    if (value == null)
                        root.WrongType(entry.Value, entry.Key.Value, Term.Number);
                }

                if (value == null || key == null)
                    continue;
                if (item != null && !value.Fits(item.Representation.Type, item.Representation.Length))
                    root.Problems.Add(Severity.Warning, ProblemCode.ValueMismatch, entry.Value.Line, entry.Value.Column,
                        root.Subject, value);
                result.Add(key, value);
            }

            root.Subject = null;
            return result;
        }

        private static Dictionary<ItemKey, UnreadReason> ReadUnread(NodeFields root, DeviceDescription description,
            Dictionary<ItemKey, RawValue> values)
        {
            var result = new Dictionary<ItemKey, UnreadReason>();
            foreach (var entry in Entries(root, "unread", false))
            {
                root.Subject = entry.Key.Value;
                var key = FindKey(entry.Key, root, description, out _);
                var reason = root.ReadChoice(entry.Value, entry.Key.Value, VersionNames.Reasons);
                if (key == null || reason == null)
                    continue;
                if (values.ContainsKey(key))
                    root.Report(ProblemCode.Duplicate, entry.Key, entry.Key.Value);
                else
                    result.Add(key, reason.Value);
            }

            root.Subject = null;
            return result;
        }

        /// <summary>No version can have more items than a description; more would only exhaust the memory.</summary>
        private static IReadOnlyList<KeyValuePair<TextNode, TextNode>> Entries(NodeFields root, string name, bool required)
        {
            var node = root.Mapping(name, required)?.Node;
            if (node == null)
                return Array.Empty<KeyValuePair<TextNode, TextNode>>();
            if (node.Entries.Count <= ReadLimits.MaxItems)
                return node.Entries;
            root.Report(ProblemCode.LimitExceeded, node, Term.ItemCount, ReadLimits.MaxItems);
            return Array.Empty<KeyValuePair<TextNode, TextNode>>();
        }

        /// <summary>The item number; a warning when the description does not have it.</summary>
        private static ItemKey FindKey(TextNode name, NodeFields fields, DeviceDescription description, out Item item)
        {
            item = ItemKey.TryParse(name.Value, out var key) ? description.Find(key) : null;
            if (item != null)
                return item.Key;
            fields.Problems.Add(Severity.Warning, ProblemCode.UnknownItem, name.Line, name.Column, name.Value, name.Value);
            return key;
        }

        /// <summary>One raw value of a known item, in the form of the contract.</summary>
        /// <param name="json">Valid JSON.</param>
        /// <returns>Null if it does not fit the item.</returns>
        internal static RawValue ReadRaw(string json, Item item)
        {
            var node = JsonNodeReader.Read(Encoding.UTF8.GetBytes("{\"raw\":" + json + "}"), new ProblemList("raw"))?.Entries[0].Value;
            var value = node == null ? null : ReadKnown(node, item.Representation) ?? ReadGeneric(node);
            return value?.Fits(item.Representation.Type, item.Representation.Length) == true ? value : null;
        }

        /// <summary>The value in the form that the data type requires, or null.</summary>
        private static RawValue ReadKnown(TextNode node, Representation r)
        {
            var bytes = ReadHex(node);
            if (r.Type == DataType.Text)
                return bytes != null ? RawValue.FromBytes(bytes) : null;
            if (r.Type == DataType.Decimal)
                return NodeFields.TryNumber(node) is decimal number ? RawValue.FromDecimal(number) : null;
            if (r.Type != DataType.Float32)
                return null;
            if (bytes?.Length == 4)
                return RawValue.FromFloatBits((uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]));
            return ReadFloat(node);
        }

        /// <summary>The value by its JSON form alone; null for a list, null or an unknown object.</summary>
        private static RawValue ReadGeneric(TextNode node)
        {
            if (node.Kind != NodeKind.Scalar)
            {
                var bytes = ReadHex(node);
                return bytes == null ? null : RawValue.FromBytes(bytes);
            }

            if (node.IsQuoted)
                return RawValue.FromText(node.Value);
            if (JsonNodeReader.IsNull(node))
                return null;
            var flag = NodeFields.TryBoolean(node);
            if (flag != null)
                return RawValue.FromBoolean(flag.Value);
            if (decimal.TryParse(node.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
                number == decimal.Truncate(number) && number >= long.MinValue && number <= long.MaxValue)
                return RawValue.FromInteger((long)number);
            // An integer that no data type can hold is kept as its text; a float would change it.
            return (node.Value.All(c => c == '-' || char.IsDigit(c)) ? null : ReadFloat(node)) ?? RawValue.FromText(node.Value);
        }

        private static RawValue ReadFloat(TextNode node) =>
            node.Kind == NodeKind.Scalar && !node.IsQuoted && NodeFields.TryBoolean(node) == null &&
            float.TryParse(node.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && !float.IsInfinity(number)
                ? RawValue.FromFloat(number)
                : null;

        private static byte[] ReadHex(TextNode node)
        {
            if (node.Kind != NodeKind.Mapping || node.Entries.Count != 1 || node.Entries[0].Key.Value != "hex")
                return null;
            var value = node.Entries[0].Value;
            if (value.Kind != NodeKind.Scalar || !value.IsQuoted || !Hex.IsMatch(value.Value))
                return null;
            return Enumerable.Range(0, value.Value.Length / 2)
                .Select(i => byte.Parse(value.Value.Substring(2 * i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture))
                .ToArray();
        }

        private static NodeFields Open(NodeFields owner, string name, bool required = false)
        {
            var node = owner.ValueNode(name, required);
            return node == null ? null : NodeFields.Open(JsonNodeReader.WithoutNulls(node), owner.Problems, owner.Subject, name);
        }

        /// <summary>A quoted text; unlike in YAML, a number is not a text.</summary>
        internal static string ReadText(NodeFields fields, string name, bool required = false)
        {
            var node = fields.ValueNode(name, required);
            if (node == null)
                return null;
            if (node.Kind == NodeKind.Scalar && node.IsQuoted)
                return node.Value;
            fields.WrongType(node, name, Term.Text);
            return null;
        }
    }
}
