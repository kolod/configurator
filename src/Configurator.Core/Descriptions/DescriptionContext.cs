using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Text;

namespace Configurator.Core.Descriptions
{
    /// <summary>What is already known while the rest of one description is being read.</summary>
    internal sealed class DescriptionContext
    {
        public DescriptionContext(ProblemList problems) => Problems = problems;

        public ProblemList Problems { get; }
        public ByteOrder ByteOrder { get; set; }
        public ByteOrder WordOrder { get; set; }
        public List<InterfaceDefinition> Interfaces { get; } = new List<InterfaceDefinition>();
        public List<Group> Groups { get; } = new List<Group>();
        public Dictionary<string, Group> GroupsById { get; } = new Dictionary<string, Group>(StringComparer.Ordinal);

        /// <summary>Options and special values already checked for a data type, so that a shared list is checked once.</summary>
        public HashSet<Tuple<OptionList, Values.DataType>> CheckedOptions { get; } = new HashSet<Tuple<OptionList, Values.DataType>>();

        /// <summary>Shared lists by id; a list with errors is present, so that using it is not an error too.</summary>
        public Dictionary<string, OptionList> OptionLists { get; } = new Dictionary<string, OptionList>(StringComparer.Ordinal);

        /// <summary>Shared names of subparameters by id.</summary>
        public Dictionary<string, SubparameterSet> Sets { get; } = new Dictionary<string, SubparameterSet>(StringComparer.Ordinal);

        /// <summary>Shared conditions in file order; the value is null when the condition has errors.</summary>
        public List<KeyValuePair<string, Condition>> Conditions { get; } = new List<KeyValuePair<string, Condition>>();

        public bool HasRunning { get; set; }
        public Condition Running { get; set; }
        public Identification Identification { get; set; } = Identification.None;
        public RestoreRules Restore { get; set; } = RestoreRules.None;
        public List<Parameter> Parameters { get; } = new List<Parameter>();

        public HashSet<string> ParameterNumbers { get; } = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Containers with reported errors, whose missing subparameters are not new mistakes.</summary>
        public HashSet<string> IncompleteContainers { get; } = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>All items in file order, including incomplete ones.</summary>
        public Dictionary<ItemKey, Item> Items { get; } = new Dictionary<ItemKey, Item>();

        /// <summary>Items read so far, including those that are not kept because of errors.</summary>
        public int ItemCount { get; private set; }

        public bool IsItemLimitExceeded { get; private set; }

        /// <summary>To be called before each item; false, with a problem, when there are too many.</summary>
        public bool CountItem(TextNode node, string subject)
        {
            if (ItemCount < ReadLimits.MaxItems)
            {
                ItemCount++;
                return true;
            }

            IsItemLimitExceeded = true;
            Report(ProblemCode.LimitExceeded, new SourcePosition(node), subject, Term.ItemCount, ReadLimits.MaxItems);
            return false;
        }

        public void Report(ProblemCode code, SourcePosition position, string subject, params object[] arguments) =>
            Problems.Add(Severity.Error, code, position.Line, position.Column, subject, arguments);

        /// <summary>Reads "address"; keys of unknown interface types are skipped.</summary>
        public AddressMap ReadAddress(NodeFields owner, bool required = false)
        {
            var node = owner.ValueNode("address", required);
            var fields = node == null ? null : NodeFields.Open(node, Problems, owner.Subject, "address");
            if (fields == null)
                return null;

            var result = new AddressMap(new SourcePosition(node));
            var hasUnknownType = Interfaces.Any(i => !i.IsSupported);
            foreach (var entry in node.Entries)
            {
                var key = entry.Key.Value;
                var definition = Interfaces.FirstOrDefault(i => i.Id == key) ??
                                 Interfaces.FirstOrDefault(i => i.Type?.AddressFamily == key);
                if (definition == null)
                {
                    if (!hasUnknownType)
                    {
                        fields.Report(ProblemCode.UnknownReference, entry.Key, key, Term.Interface);
                        result.IsBroken = true;
                    }

                    continue;
                }

                if (!definition.IsSupported)
                    continue;
                var value = fields.ValueNode(key);
                var address = value == null ? null : definition.Type.ReadAddress(value, fields);
                if (address == null)
                    result.IsBroken = true;
                else
                    result.Add(key, address, definition.Type, new SourcePosition(value));
            }

            return result;
        }

        /// <summary>Checks that at least one supported interface has an address and that it suits the value.</summary>
        public void CheckAddress(AddressMap map, Values.DataType? type, int length, Access? access, string subject)
        {
            var usable = Interfaces.Where(i => i.IsSupported).ToList();
            if (usable.Count == 0 || map == null)
                return;
            if (!map.IsBroken && usable.All(i => map.Find(i) == null))
                Report(ProblemCode.NoUsableInterface, map.Position, subject);
            if (type == null || access == null)
                return;
            foreach (var entry in map.Entries)
                entry.Type.CheckAddress(entry.Address, type.Value, length, access.Value,
                    (code, arguments) => Report(code, entry.Position, subject, arguments));
        }
    }
}
