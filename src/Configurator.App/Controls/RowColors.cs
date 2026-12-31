using System.Drawing;
using System.Windows.Forms;
using Configurator.Core.Workspaces;

namespace Configurator.App.Controls
{
    /// <summary>
    /// The colours of the table, and nothing else names them (research R-22). Every text has a contrast of at least 4.5 to 1
    /// with its background. No colour is the only sign of anything: the details name each emphasis.
    /// </summary>
    internal sealed class RowColors
    {
        private static readonly RowColors Own = new RowColors
        {
            Background = Color.White,
            Different = Color.FromArgb(0xFF, 0xE8, 0xB0),
            Text = Color.Black,
            NotDefault = Color.FromArgb(0x0B, 0x4F, 0xA8),
            ReadOnly = Color.FromArgb(0x5F, 0x5F, 0x5F),
            Restricted = Color.FromArgb(0x8A, 0x2A, 0x7A),
            // Darker than the usual colour of Windows, on which white cannot be read well enough.
            Chosen = Color.FromArgb(0x0A, 0x5C, 0xAD),
            ChosenDifferent = Color.FromArgb(0x7A, 0x52, 0x00),
            ChosenText = Color.White
        };

        /// <summary>These colours change by themselves with the theme.</summary>
        private static readonly RowColors Theme = new RowColors
        {
            Background = SystemColors.Window,
            Different = SystemColors.Window,
            Text = SystemColors.WindowText,
            NotDefault = SystemColors.WindowText,
            ReadOnly = SystemColors.WindowText,
            Restricted = SystemColors.WindowText,
            Chosen = SystemColors.Highlight,
            ChosenDifferent = SystemColors.Highlight,
            ChosenText = SystemColors.HighlightText
        };

        private Color Background { get; set; }
        private Color Different { get; set; }
        private Color NotDefault { get; set; }
        private Color ReadOnly { get; set; }
        private Color Restricted { get; set; }
        private Color Chosen { get; set; }
        private Color ChosenDifferent { get; set; }

        /// <summary>Of everything without an emphasis.</summary>
        public Color Text { get; private set; }

        /// <summary>Of everything in a chosen row.</summary>
        public Color ChosenText { get; private set; }

        /// <summary>The own colours fit only to black text on white.</summary>
        public static RowColors Get(bool isHighContrast, Color window, Color text) =>
            !isHighContrast && window.ToArgb() == Color.White.ToArgb() && text.ToArgb() == Color.Black.ToArgb() ? Own : Theme;

        /// <summary>For the present theme of Windows.</summary>
        public static RowColors Get() => Get(SystemInformation.HighContrast, SystemColors.Window, SystemColors.WindowText);

        public Color GetBackground(bool isDifferent) => isDifferent ? Different : Background;

        /// <summary>For something that needs attention: the emphasis of the table, or in a theme with high contrast that of Windows.</summary>
        public (Color Background, Color Text) GetWarning() => this == Own ? (Different, Text) : (Chosen, ChosenText);

        public Color GetChosenBackground(bool isDifferent) => isDifferent ? ChosenDifferent : Chosen;

        /// <summary>Of number and name.</summary>
        public Color GetText(RowAccess access) => access == RowAccess.ReadOnly ? ReadOnly : access == RowAccess.Restricted ? Restricted : Text;

        /// <summary>Of a value.</summary>
        public Color GetText(bool isNotDefault) => isNotDefault ? NotDefault : Text;
    }
}
