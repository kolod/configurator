using System.Globalization;
using System.Text;

namespace Configurator.Core.Routing
{
    /// <summary>What the other side of a route tells about itself. Nobody has checked it; each part may be null.</summary>
    public sealed class RouteIdentity
    {
        private const int MaxLength = 100;

        internal RouteIdentity(RouteKind kind, string name = null, string manufacturer = null, string model = null, string version = null, string greeting = null,
            string address = null)
        {
            Kind = kind;
            Name = Clean(name);
            Manufacturer = Clean(manufacturer);
            Model = Clean(model);
            Version = Clean(version);
            Greeting = Clean(greeting);
            Address = address;
        }

        internal RouteIdentity With(RouteKind kind) => new RouteIdentity(kind, Name, Manufacturer, Model, Version, Greeting, Address);

        public RouteKind Kind { get; }

        /// <summary>The name that was given to a router.</summary>
        public string Name { get; }

        public string Manufacturer { get; }
        public string Model { get; }

        /// <summary>Of the program of a router, or of the firmware of a converter.</summary>
        public string Version { get; }

        /// <summary>What a converter has sent on its own after the connection was made.</summary>
        public string Greeting { get; }

        /// <summary>From where it has called; null if the main program has called. This one is not its own statement.</summary>
        public string Address { get; }

        /// <summary>At most 100 characters that can be shown in one line and cannot disguise the text around them.</summary>
        internal static string Clean(string text)
        {
            if (text == null)
                return null;
            var result = new StringBuilder();
            foreach (var character in text)
            {
                var category = char.GetUnicodeCategory(character);
                result.Append(category == UnicodeCategory.Control || category == UnicodeCategory.Format || category == UnicodeCategory.LineSeparator ||
                              category == UnicodeCategory.ParagraphSeparator ? ' ' : character);
            }

            var cleaned = result.ToString().Trim();
            if (cleaned.Length > MaxLength)
                cleaned = cleaned.Substring(0, char.IsHighSurrogate(cleaned[MaxLength - 1]) ? MaxLength - 1 : MaxLength).TrimEnd();
            return cleaned.Length == 0 ? null : cleaned;
        }
    }
}
