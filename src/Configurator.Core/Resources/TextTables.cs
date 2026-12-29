using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Resources;

namespace Configurator.Core.Resources
{
    /// <summary>The text tables embedded in the assembly: one family for each kind of text, one table for each language.</summary>
    public static class TextTables
    {
        /// <summary>Problems of files.</summary>
        public const string Messages = "Messages";

        /// <summary>Results of the communication with devices.</summary>
        public const string Device = "Device";

        private const string Default = "en";

        private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Tables =
            new ConcurrentDictionary<string, IReadOnlyDictionary<string, string>>();

        public static IReadOnlyList<string> Languages { get; } = new[] { "en", "uk", "de", "fr", "es", "ja" };

        /// <summary>The supported language of a code such as "uk-UA"; unknown languages give English.</summary>
        public static string GetSupported(string language)
        {
            var code = (language ?? Default).Split('-')[0].ToLowerInvariant();
            return Languages.Contains(code) ? code : Default;
        }

        /// <summary>The table of the language or of its base language; unknown languages give English.</summary>
        public static IReadOnlyDictionary<string, string> Get(string family, string language) =>
            Get(typeof(TextTables).Assembly, family, language);

        /// <summary>A table of another assembly, embedded as "Configurator.{family}.{language}.resources".</summary>
        public static IReadOnlyDictionary<string, string> Get(Assembly assembly, string family, string language)
        {
            var resource = $"Configurator.{family}.{GetSupported(language)}.resources";
            return Tables.GetOrAdd(assembly.GetName().Name + "/" + resource, _ => Load(assembly, resource));
        }

        private static IReadOnlyDictionary<string, string> Load(Assembly assembly, string resource)
        {
            using (var stream = assembly.GetManifestResourceStream(resource))
            using (var reader = new ResourceReader(stream))
            {
                // The files of the tables may have either line end, depending on the computer that built the program.
                return reader.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key,
                    e => ((string)e.Value).Replace("\r\n", "\n").Replace("\n", Environment.NewLine));
            }
        }
    }
}
