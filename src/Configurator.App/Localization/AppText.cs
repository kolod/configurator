using System;
using System.Collections.Generic;
using System.Globalization;
using Configurator.Core.Resources;

namespace Configurator.App.Localization
{
    /// <summary>The texts of the program in the chosen language, from the tables Resources/App*.resx.</summary>
    internal static class AppText
    {
        public const string Family = "App";

        /// <summary>The languages by their own names.</summary>
        public static IReadOnlyList<KeyValuePair<string, string>> Languages { get; } = new[]
        {
            new KeyValuePair<string, string>("en", "English"), new KeyValuePair<string, string>("uk", "Українська"),
            new KeyValuePair<string, string>("de", "Deutsch"), new KeyValuePair<string, string>("fr", "Français"),
            new KeyValuePair<string, string>("es", "Español"), new KeyValuePair<string, string>("ja", "日本語")
        };

        /// <summary>Every open window applies its texts again.</summary>
        public static event EventHandler Changed;

        public static string Language { get; private set; } = TextTables.GetSupported(null);

        /// <param name="language">Null follows the system; one that is not supported gives English.</param>
        public static void SetLanguage(string language)
        {
            language = TextTables.GetSupported(language ?? CultureInfo.InstalledUICulture.Name);
            if (language == Language)
                return;
            Language = language;
            Changed?.Invoke(null, EventArgs.Empty);
        }

        public static string Get(string key) => GetTable(Language)[key];

        public static string Get(Enum code) => Get(code.GetType().Name + "_" + code);

        /// <summary>Numbers and times are formatted by the regional settings, not by the language.</summary>
        public static string Format(string key, params object[] arguments) => string.Format(CultureInfo.CurrentCulture, Get(key), arguments);

        internal static IReadOnlyDictionary<string, string> GetTable(string language) =>
            TextTables.Get(typeof(AppText).Assembly, Family, language);
    }
}
