using System.Drawing;
using System.Windows.Forms;
using Configurator.Core.Workspaces;

namespace Configurator.App.Controls
{
    /// <summary>The first column: indent, [+] or [-], and the number. The name of a heading is drawn by the grid.</summary>
    internal sealed class TreeCell : DataGridViewTextBoxCell
    {
        /// <summary>The box with [+] or [-] within the cell; it follows the size of the font.</summary>
        public static Rectangle GetBox(Row row, Font font, int rowHeight)
        {
            var size = (font.Height * 3 / 5) | 1;
            return new Rectangle(size / 2 + row.Level * size * 2, (rowHeight - size) / 2, size, size);
        }

        /// <summary>Where the text begins within the cell.</summary>
        public static int GetTextLeft(Row row, Font font, int rowHeight)
        {
            var box = GetBox(row, font, rowHeight);
            return box.Right + box.Width / 2;
        }

        protected override void Paint(Graphics graphics, Rectangle clipBounds, Rectangle cellBounds, int rowIndex,
            DataGridViewElementStates cellState, object value, object formattedValue, string errorText,
            DataGridViewCellStyle cellStyle, DataGridViewAdvancedBorderStyle advancedBorderStyle, DataGridViewPaintParts paintParts)
        {
            base.Paint(graphics, clipBounds, cellBounds, rowIndex, cellState, value, formattedValue, errorText, cellStyle,
                advancedBorderStyle, paintParts & ~DataGridViewPaintParts.ContentForeground);
            var row = (DataGridView as ParameterGrid)?.GetRow(rowIndex);
            if (row == null || !paintParts.HasFlag(DataGridViewPaintParts.ContentForeground))
                return;

            var color = cellState.HasFlag(DataGridViewElementStates.Selected) ? cellStyle.SelectionForeColor : cellStyle.ForeColor;
            if (row.HasChildren)
            {
                var box = GetBox(row, cellStyle.Font, cellBounds.Height);
                box.Offset(cellBounds.Location);
                var middle = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
                using (var pen = new Pen(color))
                {
                    graphics.DrawRectangle(pen, box.X, box.Y, box.Width - 1, box.Height - 1);
                    graphics.DrawLine(pen, box.X + 2, middle.Y, box.Right - 3, middle.Y);
                    if (!row.IsOpen)
                        graphics.DrawLine(pen, middle.X, box.Y + 2, middle.X, box.Bottom - 3);
                }
            }

            if (row.Number.Length == 0)
                return;
            var text = cellBounds;
            text.X += GetTextLeft(row, cellStyle.Font, cellBounds.Height);
            text.Width = cellBounds.Right - text.X;
            TextRenderer.DrawText(graphics, row.Number, cellStyle.Font, text, color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}
