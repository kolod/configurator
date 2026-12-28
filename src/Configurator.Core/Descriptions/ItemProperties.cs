using System.Collections.Generic;
using Configurator.Core.Interfaces;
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

        /// <summary>The key nodes of the fields inside "display".</summary>
        public Dictionary<string, TextNode> DisplayNames { get; } = new Dictionary<string, TextNode>();

        public LocalizedText Name { get; set; }
        public LocalizedText Description { get; set; }
        public AddressMap Address { get; set; }
        public DataType? Type { get; set; }
        public int? Length { get; set; }
        public ByteOrder? ByteOrder { get; set; }
        public ByteOrder? WordOrder { get; set; }
        public Access? Access { get; set; }
        public Condition WriteIf { get; set; }
        public Condition VisibleIf { get; set; }
        public LocalizedText Unit { get; set; }
        public OptionList Options { get; set; }
        public IReadOnlyDictionary<int, LocalizedText> Bits { get; set; }
        public IReadOnlyList<NamedValue> Special { get; set; }
        public DisplayFormat Display { get; set; }
        public NumberOrReference Min { get; set; }
        public NumberOrReference Max { get; set; }
        public decimal? Step { get; set; }
        public DefaultValue Default { get; set; }
        public ItemFlags? Flags { get; set; }
        public int? Order { get; set; }
        public int? PauseAfterMs { get; set; }

        /// <summary>Type, options, scale, limits, step or default had an error.</summary>
        public bool IsRepresentationBroken { get; set; }

        public bool Has(string field) => Names.ContainsKey(field);
    }
}
