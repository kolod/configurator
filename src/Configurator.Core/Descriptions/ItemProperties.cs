using System;
using System.Collections.Generic;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Descriptions
{
    /// <summary>
    /// The inheritable fields as written at one level. A null property is absent or wrong; <see cref="Names"/>
    /// tells which fields are present, so that a wrong field is not reported as missing too.
    /// </summary>
    internal sealed class ItemProperties
    {
        /// <summary>The key nodes of the present fields by field name.</summary>
        public Dictionary<string, TextNode> Names { get; } = new Dictionary<string, TextNode>();

        /// <summary>The key nodes of the known fields inside "display".</summary>
        public Dictionary<string, TextNode> DisplayNames { get; set; } = new Dictionary<string, TextNode>();

        public LocalizedText Name { get; set; }
        public LocalizedText Description { get; set; }
        public AddressMap Address { get; set; }
        public DataType? Type { get; set; }
        public int? Length { get; set; }
        public int? Digits { get; set; }
        public ByteOrder? ByteOrder { get; set; }
        public ByteOrder? WordOrder { get; set; }
        public Access? Access { get; set; }
        public Condition WriteIf { get; set; }
        public Condition VisibleIf { get; set; }
        public LocalizedText Unit { get; set; }
        public OptionList Options { get; set; }
        public IReadOnlyDictionary<int, LocalizedText> Bits { get; set; }
        public OptionList Special { get; set; }
        public DisplayFormat Display { get; set; }
        public NumberOrReference Min { get; set; }
        public NumberOrReference Max { get; set; }
        public decimal? Step { get; set; }
        public DefaultValue Default { get; set; }
        public ItemFlags? Flags { get; set; }
        public int? Order { get; set; }
        public int? PauseAfterMs { get; set; }

        /// <summary>The fields that can be read only when the data type of the item is known.</summary>
        public TypedField<OptionList> SpecialField { get; set; }
        public TypedField<DefaultValue> DefaultField { get; set; }

        /// <summary>Type, options, scale, limits, step or default had an error.</summary>
        public bool IsRepresentationBroken { get; set; }

        public bool Has(string field) => Names.ContainsKey(field);

        /// <summary>The same properties for a further subparameter.</summary>
        public ItemProperties With(LocalizedText name, AddressMap address)
        {
            var result = (ItemProperties)MemberwiseClone();
            result.Name = name;
            result.Address = address;
            return result;
        }

        /// <summary>To be called when all other properties of the item are known, including inherited ones.</summary>
        public void ReadTypedFields()
        {
            var isBroken = false;
            Special = SpecialField?.Read(Type, ref isBroken);
            Default = DefaultField?.Read(Type, ref isBroken);
            IsRepresentationBroken |= isBroken;
        }
    }

    /// <summary>
    /// A field whose form depends on the data type, which subparameters can inherit or replace. It is read once
    /// for each type.
    /// </summary>
    internal sealed class TypedField<T> where T : class
    {
        private readonly ProblemList _problems;
        private readonly Func<DataType?, T> _read;
        private readonly Dictionary<int, KeyValuePair<T, bool>> _results = new Dictionary<int, KeyValuePair<T, bool>>();

        public TypedField(ProblemList problems, Func<DataType?, T> read)
        {
            _problems = problems;
            _read = read;
        }

        public T Read(DataType? type, ref bool isBroken)
        {
            var key = type == null ? -1 : (int)type;
            if (!_results.TryGetValue(key, out var result))
            {
                var errorsBefore = _problems.ErrorCount;
                var value = _read(type);
                result = new KeyValuePair<T, bool>(value, _problems.ErrorCount > errorsBefore);
                _results.Add(key, result);
            }

            isBroken |= result.Value;
            return result.Key;
        }

        /// <summary>Finds the mistakes of a field that every subparameter replaces.</summary>
        public void ReadIfUnused(DataType? type)
        {
            var isBroken = false;
            if (_results.Count == 0)
                Read(type, ref isBroken);
        }
    }
}
