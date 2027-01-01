using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Configurator.App.Controls
{
    /// <summary>A list of texts to read, which can be very long; on request each row has a box, which is never ticked in advance.</summary>
    internal sealed class TextGrid : DataGridView
    {
        private readonly double[] _widths;
        private readonly bool _hasBoxes;
        private readonly HashSet<int> _ticked = new HashSet<int>();
        private IReadOnlyList<string[]> _rows = new string[0][];
        private ICollection<int> _marked = new int[0];

        /// <param name="widths">In heights of the font; 0 for the column that takes the rest. With boxes the first one is for them.</param>
        public TextGrid(bool hasBoxes, params double[] widths)
        {
            (_hasBoxes, _widths) = (hasBoxes, widths);
            DoubleBuffered = true;
            VirtualMode = true;
            ReadOnly = true;
            MultiSelect = false;
            StandardTab = true;
            AllowUserToAddRows = false;
            AllowUserToDeleteRows = false;
            AllowUserToResizeRows = false;
            RowHeadersVisible = false;
            SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            BackgroundColor = SystemColors.Window;
            GridColor = SystemColors.ControlLight;
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            // What a person decides about must be readable completely.
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCells;
            DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            for (var i = 0; i < widths.Length; i++)
            {
                var column = hasBoxes && i == 0 ? new DataGridViewCheckBoxColumn() : (DataGridViewColumn)new DataGridViewTextBoxColumn();
                column.SortMode = DataGridViewColumnSortMode.NotSortable;
                column.AutoSizeMode = widths[i] > 0 ? DataGridViewAutoSizeColumnMode.None : DataGridViewAutoSizeColumnMode.Fill;
                Columns.Add(column);
            }

            CellContentClick += (sender, e) => Toggle(e.RowIndex, e.ColumnIndex);
            CellContentDoubleClick += (sender, e) => Toggle(e.RowIndex, e.ColumnIndex);
        }

        /// <summary>The person has ticked a box, or not any more.</summary>
        public event EventHandler TickedChanged;

        /// <summary>The numbers of the rows, from 0.</summary>
        public IReadOnlyCollection<int> Ticked => _ticked;

        internal IReadOnlyList<string[]> Texts => _rows;

        /// <summary>To be called again after a change of the language; the boxes stay as they are.</summary>
        /// <param name="rows">Without the boxes.</param>
        /// <param name="marked">The rows that are shown in another colour.</param>
        public void Show(string[] titles, IReadOnlyList<string[]> rows, ICollection<int> marked)
        {
            (_rows, _marked) = (rows, marked);
            for (var i = 0; i < _widths.Length; i++)
            {
                Columns[i].HeaderText = titles[i];
                if (_widths[i] > 0)
                    Columns[i].Width = (int)(Font.Height * _widths[i]);
                else
                    Columns[i].MinimumWidth = Font.Height * 10;
            }

            RowTemplate.Height = (int)(Font.Height * 1.4);
            RowCount = rows.Count;
            ClearSelection();
            Invalidate();
        }

        public void Toggle(int row)
        {
            if (!_hasBoxes || row < 0 || row >= _rows.Count)
                return;
            if (!_ticked.Remove(row))
                _ticked.Add(row);
            InvalidateRow(row);
            TickedChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnCellValueNeeded(DataGridViewCellValueEventArgs e)
        {
            if (e.RowIndex >= _rows.Count)
                return;
            if (_hasBoxes && e.ColumnIndex == 0)
                e.Value = _ticked.Contains(e.RowIndex);
            else
                e.Value = _rows[e.RowIndex][_hasBoxes ? e.ColumnIndex - 1 : e.ColumnIndex];
        }

        protected override void OnCellFormatting(DataGridViewCellFormattingEventArgs e)
        {
            base.OnCellFormatting(e);
            if (!_marked.Contains(e.RowIndex))
                return;
            var colors = RowColors.Get();
            (e.CellStyle.BackColor, e.CellStyle.ForeColor) = (colors.GetBackground(true), colors.Text);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space && _hasBoxes && CurrentRow != null)
            {
                Toggle(CurrentRow.Index);
                e.Handled = true;
                return;
            }

            base.OnKeyDown(e);
        }

        private void Toggle(int row, int column)
        {
            if (column == 0)
                Toggle(row);
        }
    }
}
