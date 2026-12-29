using System;
using System.Collections.Generic;
using System.Drawing;

namespace Configurator.App.Localization
{
    /// <summary>A font that shows the language well on Windows 7 to 11.</summary>
    internal static class UiFont
    {
        private const float Size = 9;
        private static readonly string[] JapaneseFonts = { "Meiryo UI", "MS UI Gothic", "Yu Gothic UI" };
        private static readonly string[] OtherFonts = { "Segoe UI", "Tahoma" };

        // Kept until the program ends: windows share them.
        private static readonly Dictionary<string, Font> Fonts = new Dictionary<string, Font>();

        /// <summary>For the test of the layout with enlarged text.</summary>
        internal static float Scale { get; set; } = 1;

        public static Font Get(string language)
        {
            var key = language + Scale;
            if (!Fonts.TryGetValue(key, out var font))
                Fonts.Add(key, font = Create(language == "ja" ? JapaneseFonts : OtherFonts));
            return font;
        }

        private static Font Create(IEnumerable<string> names)
        {
            foreach (var name in names)
            {
                // Windows gives another font if this one is not installed.
                var font = new Font(name, Size * Scale);
                if (string.Equals(font.Name, name, StringComparison.OrdinalIgnoreCase))
                    return font;
                font.Dispose();
            }

            return new Font(SystemFonts.MessageBoxFont.FontFamily, Size * Scale);
        }
    }
}
