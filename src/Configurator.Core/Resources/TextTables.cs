using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Resources;

namespace Configurator.Core.Resources
{
    /// <summary>The text tables embedded in the assembly: one family for each kind of text, one table for each language.</summary>
    internal static class TextTables
    {
        /// <summary>Problems of files.</summary>
        public const string Messages = "Messages";

        /// <summary>Results of the communication with devices.</summary>
        public const string Device = "Device";

        private const string Default = "en";

        private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Tables =
            new ConcurrentDictionary<string, IReadOnlyDictionary<string, string>>();

        public static IReadOnlyList<string> Languages { get; } = new[] { "en", "uk", "de", "fr", "es", "ja" };

        /// <summary>The table of the language or of its base language; unknown languages give English.</summary>
        public static IReadOnlyDictionary<string, string> Get(string family, string language)
        {
            var code = (language ?? Default).Split('-')[0].ToLowerInvariant();
            return Tables.GetOrAdd($"Configurator.{family}.{(Languages.Contains(code) ? code : Default)}.resources", Load);
        }

        private static IReadOnlyDictionary<string, string> Load(string resource)
        {
            using (var stream = typeof(TextTables).Assembly.GetManifestResourceStream(resource))
            using (var reader = new ResourceReader(stream))
                return reader.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value);
        }
    }
}
