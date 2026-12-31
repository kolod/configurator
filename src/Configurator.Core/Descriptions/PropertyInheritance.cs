using System.Linq;

namespace Configurator.Core.Descriptions
{
    /// <summary>The properties of a subparameter together with those of its parameter ("Inheritance" in data-model.md).</summary>
    internal static class PropertyInheritance
    {
        private static readonly string[] Inherited =
        {
            "name", "description", "address", "type", "length", "digits", "encoding", "access", "writeIf", "visibleIf", "unit",
            "options", "bits", "special", "display", "min", "max", "step", "default", "flags", "order", "pauseAfterMs"
        };

        /// <summary>One of these at the subparameter removes the inherited others.</summary>
        private static readonly string[] Exclusive = { "unit", "options", "bits" };

        /// <summary>A field that the subparameter has wins as a whole, even when it is wrong.</summary>
        public static ItemProperties Apply(ItemProperties parameter, ItemProperties own)
        {
            var hasExclusive = Exclusive.Any(own.Has);
            ItemProperties From(string field) =>
                own.Has(field) || (hasExclusive && Exclusive.Contains(field)) ? own : parameter;

            var result = new ItemProperties
            {
                Name = From("name").Name,
                Description = From("description").Description,
                Address = From("address").Address,
                Type = From("type").Type,
                Length = From("length").Length,
                Digits = From("digits").Digits,
                ByteOrder = From("encoding").ByteOrder,
                WordOrder = From("encoding").WordOrder,
                Access = From("access").Access,
                WriteIf = From("writeIf").WriteIf,
                VisibleIf = From("visibleIf").VisibleIf,
                Unit = From("unit").Unit,
                Options = From("options").Options,
                Bits = From("bits").Bits,
                SpecialField = From("special").SpecialField,
                DisplayNames = From("display").DisplayNames,
                Display = From("display").Display,
                Min = From("min").Min,
                Max = From("max").Max,
                Step = From("step").Step,
                DefaultField = From("default").DefaultField,
                Flags = From("flags").Flags,
                Order = From("order").Order,
                PauseAfterMs = From("pauseAfterMs").PauseAfterMs,
                IsRepresentationBroken = parameter.IsRepresentationBroken || own.IsRepresentationBroken
            };
            foreach (var field in Inherited)
            {
                if (From(field).Names.TryGetValue(field, out var name))
                    result.Names.Add(field, name);
            }

            return result;
        }
    }
}
