using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Xunit;

namespace Configurator.App.Tests
{
    /// <summary>Finds texts that are cut off, and controls that lie over each other. Also for the tests of the router.</summary>
    internal static class LayoutCheck
    {
        public static IEnumerable<Control> Descendants(Control control) =>
            control.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(Descendants(c)));

        /// <summary>Of all controls that are visible now.</summary>
        public static void Check(Form form)
        {
            form.PerformLayout();
            Application.DoEvents();
            foreach (var control in Descendants(form).Where(c => c.Visible && (c.Text.Length > 0 || c is ToolStrip || c is DataGridView)))
            {
                var what = $"{control.GetType().Name} “{control.Text}” {control.Bounds} in {control.Parent.ClientRectangle}";
                switch (control)
                {
                    case Label label:
                        // The size with line breaks at the width that the label has.
                        var needed = label.GetPreferredSize(new Size(label.Width, 0));
                        Assert.True(needed.Width <= label.Width && needed.Height <= label.Height, what + " needs " + needed);
                        break;
                    case Button button:
                        Assert.True(button.PreferredSize.Width <= button.Width && button.PreferredSize.Height <= button.Height, what);
                        break;
                    case ButtonBase box:
                        // Boxes with a text, which may have several lines.
                        var size = box.GetPreferredSize(new Size(box.Width, 0));
                        Assert.True(size.Width <= box.Width && size.Height <= box.Height, what + " needs " + size);
                        // What Windows Forms says about them is not enough: it cuts a text that is too long.
                        var width = box.Width - SystemInformation.MenuCheckSize.Width;
                        var text = TextRenderer.MeasureText(box.Text, box.Font, new Size(width, int.MaxValue),
                            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | (box.UseMnemonic ? 0 : TextFormatFlags.NoPrefix));
                        Assert.True(text.Width <= width && text.Height <= box.Height, what + " needs " + text);
                        break;
                    case ComboBox list when list.DropDownStyle == ComboBoxStyle.DropDownList:
                        // The frame and the arrow need room too. Versions are described with what users have entered, which may have any length.
                        Assert.All(list.Items.Cast<object>().Select(list.GetItemText).Where(t => !t.Contains(" · ")), t => Assert.True(
                            TextRenderer.MeasureText(t, list.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width +
                            SystemInformation.VerticalScrollBarWidth + 2 * SystemInformation.Border3DSize.Width <= list.Width, what + " is too narrow for " + t));
                        break;
                    case ToolStrip strip:
                        Assert.All(strip.Items.Cast<ToolStripItem>(), i => Assert.True(strip.ClientRectangle.Contains(i.Bounds) && !i.IsOnOverflow, i.Text));
                        break;
                    case DataGridView grid:
                        Assert.All(grid.Columns.Cast<DataGridViewColumn>(), c =>
                            Assert.True(TextRenderer.MeasureText(c.HeaderText, grid.Font).Width < c.Width, c.HeaderText));
                        Assert.True(TextRenderer.MeasureText("Äg", grid.Font).Height <= grid.RowTemplate.Height);
                        break;
                }

                Assert.DoesNotContain(control.Parent.Controls.Cast<Control>(), c => c != control && c.Visible && c.Dock == DockStyle.None &&
                    control.Dock == DockStyle.None && c.Bounds.IntersectsWith(control.Bounds));

                for (var c = control; c != form; c = c.Parent)
                    Assert.True(c.Parent.ClientRectangle.Contains(c.Bounds), what + " is outside of " + c.Parent.GetType().Name);
            }
        }
    }
}
