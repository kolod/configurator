using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Descriptions
{
    /// <summary>Reads and checks a device description (contracts/device-description.md).</summary>
    public static class DescriptionReader
    {
        private static readonly Regex DeviceId = new Regex("^[A-Za-z0-9._-]{1,100}$", RegexOptions.CultureInvariant);

        private static readonly Dictionary<string, ByteOrder> Orders = new Dictionary<string, ByteOrder>
        {
            ["big"] = ByteOrder.Big,
            ["little"] = ByteOrder.Little
        };

        /// <summary>All problems of the file; the value is null when there is at least one error.</summary>
        public static ReadResult<DeviceDescription> Read(Stream stream, string fileName)
        {
            // One byte over the limit is enough to know that the file is too large.
            var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int count;
            while (buffer.Length <= ReadLimits.MaxFileBytes && (count = stream.Read(chunk, 0, chunk.Length)) > 0)
                buffer.Write(chunk, 0, count);
            return Read(buffer.ToArray(), fileName);
        }

        internal static ReadResult<DeviceDescription> Read(byte[] content, string fileName)
        {
            var problems = new ProblemList(fileName);
            var root = YamlNodeReader.Read(content, problems);
            var fields = root == null ? null : NodeFields.Open(root, problems, null, fileName);
            DeviceDescription description = null;
            if (fields != null && CheckFormat(fields))
                description = ReadContent(fields, problems);
            return new ReadResult<DeviceDescription>(problems.HasErrors ? null : description, problems.Items);
        }

        private static bool CheckFormat(NodeFields fields)
        {
            var format = fields.Integer("format", 1, int.MaxValue, true);
            if (format == null || format <= DeviceDescription.FormatVersion)
                return true;
            fields.Report(ProblemCode.FormatTooNew, fields.ValueNode("format"), format, DeviceDescription.FormatVersion);
            return false;
        }

        private static DeviceDescription ReadContent(NodeFields root, ProblemList problems)
        {
            var context = new DescriptionContext(problems);
            var device = ReadDevice(root.Mapping("device", true));
            ReadEncoding(root, out var byteOrder, out var wordOrder);
            context.ByteOrder = byteOrder ?? ByteOrder.Big;
            context.WordOrder = wordOrder ?? ByteOrder.Big;
            ReadInterfaces(root, context);
            ReadGroups(root, context);
            ReadOptionLists(root, context);

            RulesReader.ReadConditions(root, context);
            ParameterReader.ReadAll(root, context);
            RulesReader.ReadIdentification(root, context);
            RulesReader.ReadRestore(root, context);
            root.ReportUnknown();
            ReferenceChecker.Check(context);

            if (problems.HasErrors)
                return null;
            return new DeviceDescription(device, context.Interfaces, context.Groups,
                context.Conditions.ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal), context.Running,
                context.Identification, context.Restore, context.Parameters);
        }

        private static DeviceInfo ReadDevice(NodeFields fields)
        {
            if (fields == null)
                return null;
            fields.Subject = "device";
            var info = new DeviceInfo
            {
                Id = fields.Text("id", true),
                Revision = fields.Integer("revision", 1, int.MaxValue, true) ?? 0,
                Name = fields.Localized("name", true),
                Manufacturer = fields.Text("manufacturer", true),
                Category = fields.Text("category"),
                Author = fields.Text("author", true),
                License = fields.Text("license"),
                Source = fields.Text("source", true),
                IsVerified = fields.Boolean("verified", true) ?? false
            };
            if (info.Id != null && !DeviceId.IsMatch(info.Id))
                fields.OutOfRange(fields.ValueNode("id"), "id", info.Id, "A-Z a-z 0-9 . - _");

            var firmware = fields.Mapping("firmware");
            if (firmware != null)
            {
                info.FirmwareMin = firmware.Text("min");
                info.FirmwareMax = firmware.Text("max");
                firmware.ReportUnknown();
            }

            var changes = new List<DescriptionChange>();
            foreach (var node in fields.List("changes"))
            {
                var change = NodeFields.Open(node, fields.Problems, fields.Subject, "changes");
                if (change == null)
                    continue;
                changes.Add(new DescriptionChange(change.Integer("revision", 1, int.MaxValue, true) ?? 0,
                    change.Localized("text", true)));
                change.ReportUnknown();
            }

            info.Changes = changes;
            fields.ReportUnknown();
            return info;
        }

        internal static void ReadEncoding(NodeFields owner, out ByteOrder? byteOrder, out ByteOrder? wordOrder)
        {
            var fields = owner.Mapping("encoding");
            byteOrder = fields?.Choice("byteOrder", Orders);
            wordOrder = fields?.Choice("wordOrder", Orders);
            fields?.ReportUnknown();
        }

        private static void ReadInterfaces(NodeFields root, DescriptionContext context)
        {
            var problemsBefore = context.Problems.HasErrors;
            foreach (var node in root.List("interfaces", true))
            {
                if (context.Interfaces.Count == ReadLimits.MaxInterfaces)
                {
                    root.Report(ProblemCode.LimitExceeded, node, Term.Interface, ReadLimits.MaxInterfaces);
                    break;
                }

                var fields = NodeFields.Open(node, context.Problems, null, "interfaces");
                if (fields == null)
                    continue;
                var id = fields.Text("id", true);
                fields.Subject = id ?? "interfaces";
                if (id != null && InterfaceTypes.IsFamily(id))
                {
                    fields.OutOfRange(fields.ValueNode("id"), "id", id, "≠ " + id);
                    id = null;
                }
                else if (id != null && context.Interfaces.Any(i => i.Id == id))
                {
                    fields.Report(ProblemCode.Duplicate, fields.ValueNode("id"), id);
                }

                var name = fields.Localized("name");
                var typeName = fields.Text("type", true);
                if (typeName == null)
                    continue;
                if (!InterfaceTypes.All.TryGetValue(typeName, out var type))
                {
                    var position = fields.ValueNode("type");
                    context.Problems.Add(Severity.Warning, ProblemCode.UnknownInterface, position.Line, position.Column,
                        fields.Subject, typeName);
                    context.Interfaces.Add(new InterfaceDefinition(id, typeName, name, null, null));
                    continue;
                }

                var settings = type.ReadSettings(fields);
                fields.ReportUnknown();
                context.Interfaces.Add(new InterfaceDefinition(id, typeName, name, type, settings));
            }

            if (context.Interfaces.Count > 0 && context.Interfaces.All(i => !i.IsSupported) &&
                context.Problems.HasErrors == problemsBefore)
                root.Report(ProblemCode.NoUsableInterface, root.NameNode("interfaces"));
        }

        private static void ReadGroups(NodeFields root, DescriptionContext context)
        {
            foreach (var node in root.List("groups"))
            {
                var fields = NodeFields.Open(node, context.Problems, "groups");
                if (fields == null)
                    continue;
                var id = fields.Text("id", true);
                var name = fields.Localized("name", true);
                fields.ReportUnknown();
                if (id == null)
                    continue;
                if (context.GroupsById.ContainsKey(id))
                {
                    fields.Report(ProblemCode.Duplicate, fields.ValueNode("id"), id);
                    continue;
                }

                var group = new Group(id, name);
                context.Groups.Add(group);
                context.GroupsById.Add(id, group);
            }
        }

        private static void ReadOptionLists(NodeFields root, DescriptionContext context)
        {
            var lists = root.Mapping("options");
            if (lists == null)
                return;
            foreach (var entry in lists.Node.Entries)
            {
                var id = entry.Key.Value;
                lists.Subject = "options." + id;
                var errorsBefore = context.Problems.ErrorCount;
                var values = ReadNamedValues(lists, id, false);
                context.OptionLists.Add(id, new OptionList(id, values, context.Problems.ErrorCount > errorsBefore));
            }
        }

        /// <summary>A list of { value, name }; values are raw integers, or floats for special values.</summary>
        internal static IReadOnlyList<NamedValue> ReadNamedValues(NodeFields owner, string name, bool isFloat)
        {
            var result = new List<NamedValue>();
            var values = new HashSet<RawValue>();
            foreach (var node in owner.List(name, true))
            {
                var fields = NodeFields.Open(node, owner.Problems, owner.Subject, name);
                if (fields == null)
                    continue;
                var valueNode = fields.ValueNode("value", true);
                var text = fields.Localized("name", true);
                fields.ReportUnknown();
                if (valueNode == null)
                    continue;
                RawValue value;
                if (isFloat)
                {
                    var number = fields.ReadNumber(valueNode, "value", decimal.MinValue, decimal.MaxValue);
                    value = number == null ? null : RawValue.FromFloat((float)number.Value);
                }
                else
                {
                    var number = fields.ReadInteger(valueNode, "value", int.MinValue, uint.MaxValue);
                    value = number == null ? null : RawValue.FromInteger(number.Value);
                }

                if (value == null)
                    continue;
                if (!values.Add(value))
                    fields.Report(ProblemCode.Duplicate, valueNode, valueNode.Value);
                else
                    result.Add(new NamedValue(value, text, new SourcePosition(valueNode)));
            }

            return result;
        }
    }
}
