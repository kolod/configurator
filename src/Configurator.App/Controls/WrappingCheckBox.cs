using System;
using System.Drawing;
using System.Windows.Forms;

namespace Configurator.App.Controls
{
    /// <summary>
    /// A check box whose text has as many lines as it needs at its largest width. The usual one cuts a long text off
    /// when it chooses its size itself.
    /// </summary>
    internal sealed class WrappingCheckBox : CheckBox
    {
        private const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

        public WrappingCheckBox()
        {
            AutoSize = true;
            UseMnemonic = false;
            UseCompatibleTextRendering = false;
            CheckAlign = ContentAlignment.TopLeft;
            TextAlign = ContentAlignment.TopLeft;
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var width = MaximumSize.Width > 0 ? MaximumSize.Width : int.MaxValue;
            if (proposedSize.Width > 1)
                width = Math.Min(width, proposedSize.Width);
            // The box with its distances to the text and to the border.
            var box = SystemInformation.MenuCheckSize.Width + Font.Height / 2;
            var text = TextRenderer.MeasureText(Text, Font, new Size(Math.Max(width - box, 1), int.MaxValue), Flags);
            return new Size(Math.Min(text.Width + box, width), text.Height + Font.Height / 2);
        }
    }
}
