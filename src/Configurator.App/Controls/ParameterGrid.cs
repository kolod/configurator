using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Configurator.App.Localization;
using Configurator.Core.Workspaces;

namespace Configurator.App.Controls
{
    /// <summary>
    /// The table with the tree. The grid knows only the number of rows and asks for the texts of the visible ones
    /// (virtual mode); <see cref="RowTree"/> holds the list.
    /// </summary>
    internal sealed class ParameterGrid : DataGridView
    {
        /// <summary>Removing more rows than this is much faster by clearing all (research R-1).</summary>
        private const int MaxRemovedOneByOne = 50;

        private static readonly string[] ColumnKeys = { "Column_Number", "Column_Name", "Column_Value", "Column_Unit", "Column_Description" };
        private static readonly double[] DefaultWidths = { 9, 16, 11, 5, 20 };
        private const int ValueColumn = 2;
        private const int UnitColumn = 3;
        private const int DescriptionColumn = 4;

        /// <summary>The value of the second source: the last column, but shown behind the first value.</summary>
        internal const int SecondColumn = 5;

        private RowColors _colors = RowColors.Get();

        /// <summary>For values that are not the default ones.</summary>
        private Font _bold;

        /// <summary>The one that <see cref="_bold"/> was made of.</summary>
        private Font _usual;

        private string _firstHeader;
        private string _secondHeader;
        private int _reportedTop = -1;
        private int _reportedCount;
        private IReadOnlyList<Row> _reportedRows;

        private RowTree _tree;
        private RowValues _values;
        private IReadOnlyList<Row> _shown = new Row[0];
        private bool _isReloading;

        /// <summary>The row whose value is being entered, and the column that was chosen before.</summary>
        private Row _editedRow;
        private int _formerColumn;

        /// <summary>A valid entry that has still to be given to the window: a text or a value from the list.</summary>
        private (Row Row, object Value)? _entry;

        /// <summary>The grid keeps it for the next entry.</summary>
        private TextEditor _textEditor;

        /// <summary>The list has changed during an entry.</summary>
        private bool _mustReload;

        public ParameterGrid()
        {
            DoubleBuffered = true;
            VirtualMode = true;
            EditMode = DataGridViewEditMode.EditProgrammatically;
            MultiSelect = false;
            StandardTab = true;
            AllowUserToAddRows = false;
            AllowUserToDeleteRows = false;
            AllowUserToResizeRows = false;
            RowHeadersVisible = false;
            SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            BackgroundColor = SystemColors.Window;
            GridColor = SystemColors.ControlLight;
            BorderStyle = BorderStyle.None;
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            for (var i = 0; i <= SecondColumn; i++)
            {
                Columns.Add(new DataGridViewColumn(i == 0 ? new TreeCell() : i == ValueColumn || i == SecondColumn ? (DataGridViewCell)new ValueCell() : new DataGridViewTextBoxCell())
                {
                    ReadOnly = i != ValueColumn && i != SecondColumn,
                    SortMode = DataGridViewColumnSortMode.NotSortable,
                    AutoSizeMode = i == DescriptionColumn ? DataGridViewAutoSizeColumnMode.Fill : DataGridViewAutoSizeColumnMode.None
                });
            }

            Columns[SecondColumn].Visible = false;
            Columns[SecondColumn].DisplayIndex = ValueColumn + 1;
        }

        /// <summary>Asked before each drawing, which every change of the theme brings.</summary>
        internal Func<RowColors> GetColors { get; set; } = RowColors.Get;

        /// <summary>Another row is chosen, or the chosen one may show something else.</summary>
        public event EventHandler CurrentTreeRowChanged;

        /// <summary>Other rows have come into view, or their list has changed.</summary>
        public event EventHandler DisplayedRowsChanged;

        /// <summary>What an editor for a row starts with, or null if nothing can be entered there now.</summary>
        public Func<Row, EntryOffer> GetOffer { get; set; } = row => null;

        /// <summary>Checks a text or a value from the list. False keeps the editor open.</summary>
        public Func<Row, object, bool> CheckEntry { get; set; } = (row, value) => true;

        /// <summary>The user has entered another value: a text or one from the list.</summary>
        public Action<Row, object> OnEntered { get; set; } = (row, value) => { };

        /// <summary>An editor was opened or closed.</summary>
        public event EventHandler EditingChanged;

        /// <summary>Values are entered in the second column.</summary>
        public bool EditsSecond { get; set; }

        /// <summary>For the editor that is open, or null.</summary>
        internal EntryOffer Offer { get; private set; }

        public bool IsEditing => Offer != null;

        /// <summary>The rows in view, from top to bottom, also those that are only partly visible.</summary>
        public IReadOnlyList<Row> DisplayedRows
        {
            get
            {
                var top = IsHandleCreated ? FirstDisplayedScrollingRowIndex : -1;
                return _shown.Skip(Math.Max(0, top)).Take(top < 0 ? 0 : DisplayedRowCount(true)).ToList();
            }
        }

        public Row CurrentTreeRow => CurrentCell == null ? null : GetRow(CurrentCell.RowIndex);

        /// <summary>The widths of all columns except the description, which takes the rest, and the second value.</summary>
        public IReadOnlyList<int> ColumnWidths
        {
            get => Columns.Cast<DataGridViewColumn>().Take(DescriptionColumn).Select(c => c.Width).ToList();
            set
            {
                if (value?.Count != DescriptionColumn)
                    return;
                for (var i = 0; i < value.Count; i++)
                    Columns[i].Width = Math.Max(Columns[i].MinimumWidth, value[i]);
            }
        }

        /// <summary>Shows other rows; null for none.</summary>
        public void SetSource(RowTree tree, RowValues values)
        {
            CancelEntry();
            if (_tree != null)
                _tree.Changed -= OnTreeChanged;
            _tree = tree;
            _values = values;
            if (_tree != null)
                _tree.Changed += OnTreeChanged;
            Reload();
        }

        /// <summary>
        /// Names the sources of the values.
        /// </summary>
        /// <param name="first">Null for the usual text.</param>
        /// <param name="second">Null hides the column of the second value.</param>
        public void SetHeaders(string first, string second)
        {
            if (first == _firstHeader && second == _secondHeader)
                return;
            var isNew = second != null && !Columns[SecondColumn].Visible;
            _firstHeader = first;
            _secondHeader = second;
            ApplyHeaders();
            Columns[SecondColumn].Visible = second != null;
            if (isNew)
                Columns[SecondColumn].Width = Math.Max(Columns[SecondColumn].MinimumWidth, Columns[ValueColumn].Width);
        }

        /// <summary>The rows are the same, but may show something else.</summary>
        public void ShowValues()
        {
            Invalidate();
            CurrentTreeRowChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Chooses a row of the list and brings it into view.</summary>
        public void Choose(Row row)
        {
            var index = IndexOf(row);
            if (index >= 0)
                CurrentCell = this[CurrentCell?.ColumnIndex ?? 0, index];
        }

        /// <summary>Opens the editor in the chosen row.</summary>
        /// <param name="typed">The first sign of the new value, or null to begin with the present one.</param>
        /// <returns>False if nothing can be entered there.</returns>
        public bool StartEdit(string typed = null)
        {
            var row = CurrentTreeRow;
            if (row == null || IsEditing || !FinishEntry())
                return false;
            var offer = GetOffer(row);
            // The answer may have changed the list.
            if (offer == null || CurrentTreeRow != row)
                return false;
            _formerColumn = CurrentCell.ColumnIndex;
            CurrentCell = this[EditsSecond && Columns[SecondColumn].Visible ? SecondColumn : ValueColumn, CurrentCell.RowIndex];
            Offer = offer;
            _editedRow = row;
            if (!BeginEdit(true))
            {
                Offer = null;
                return false;
            }

            if (typed != null && EditingControl is OptionEditor list && !offer.IsTextPossible)
                list.Find(typed);
            else if (typed != null)
            {
                EditingControl.Text = typed;
                (EditingControl as TextBox)?.Select(typed.Length, 0);
                (EditingControl as ComboBox)?.Select(typed.Length, 0);
            }

            EditingChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        /// <summary>Closes the editor and gives what was entered to the window. False if the entry is refused; then it stays open.</summary>
        public bool FinishEntry()
        {
            if (IsEditing)
            {
                if (!CheckEditor())
                    return false;
                EndEdit();
            }

            GiveEntry();
            return true;
        }

        /// <summary>Closes the editor without an entry.</summary>
        public void CancelEntry()
        {
            _entry = null;
            if (!IsEditing)
                return;
            CancelEdit();
            EndEdit();
        }

        /// <summary>The row at an index, or null.</summary>
        public Row GetRow(int index) => index >= 0 && index < _shown.Count ? _shown[index] : null;

        /// <summary>Texts and sizes for the present language and font.</summary>
        public void ApplyLanguage()
        {
            var em = Font.Height;
            RowTemplate.Height = em + em / 3;
            for (var i = 0; i <= DescriptionColumn; i++)
            {
                if (Columns[i].MinimumWidth <= 5 && i < DescriptionColumn) // it is shown for the first time
                    Columns[i].Width = (int)(em * DefaultWidths[i]);
            }

            ApplyHeaders();

            // Rows get the height of the template only when they are made.
            Reload(true);
        }

        /// <summary>A width that the user has chosen stays, unless the header would be cut off.</summary>
        private void ApplyHeaders()
        {
            var em = Font.Height;
            for (var i = 0; i < Columns.Count; i++)
            {
                Columns[i].HeaderText = i == SecondColumn ? _secondHeader ?? "" : i == ValueColumn && _firstHeader != null ? _firstHeader : AppText.Get(ColumnKeys[i]);
                var needed = TextRenderer.MeasureText(Columns[i].HeaderText, Font).Width + em;
                Columns[i].MinimumWidth = i == DescriptionColumn ? Math.Max(needed, (int)(em * DefaultWidths[i])) : needed;
            }
        }

        /// <summary>Opens or closes rows by the keyboard; false if the key has its usual meaning.</summary>
        internal bool HandleKey(Keys key)
        {
            var row = CurrentTreeRow;
            if (row == null || IsEditing)
                return false;
            if (key == Keys.Enter)
            {
                StartEdit();
                return true;
            }

            if (key == Keys.Right && row.HasChildren && !row.IsOpen)
            {
                _tree.Toggle(row);
                return true;
            }

            if (key != Keys.Left || CurrentCell.ColumnIndex != 0)
                return false;
            if (row.HasChildren && row.IsOpen)
                _tree.Toggle(row);
            else if (row.Parent != null)
                CurrentCell = this[0, IndexOf(row.Parent)];
            return true;
        }

        protected override bool ProcessDataGridViewKey(KeyEventArgs e) => e.Modifiers == Keys.None && HandleKey(e.KeyCode) || base.ProcessDataGridViewKey(e);

        /// <summary>Enter would go to the next row, which is also a surprise when the entry was refused.</summary>
        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (!IsEditing || keyData != Keys.Enter)
                return base.ProcessDialogKey(keyData);
            FinishEntry();
            return true;
        }

        /// <summary>Typing begins an entry, as in other tables.</summary>
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (e.Handled || IsEditing || char.IsControl(e.KeyChar) || char.IsWhiteSpace(e.KeyChar))
                return;
            e.Handled = true;
            StartEdit(e.KeyChar.ToString());
        }

        /// <summary>Leaving the row or the table is only possible with a valid entry.</summary>
        protected override void OnCellValidating(DataGridViewCellValidatingEventArgs e)
        {
            base.OnCellValidating(e);
            if (IsEditing && !CheckEditor())
                e.Cancel = true;
        }

        protected override void OnCellEndEdit(DataGridViewCellEventArgs e)
        {
            base.OnCellEndEdit(e);
            Offer = null;
            // Afterwards, because the cells must not change while the grid closes the editor.
            if (IsHandleCreated)
                BeginInvoke(new Action(GiveEntry));
            EditingChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnCellMouseDown(DataGridViewCellMouseEventArgs e)
        {
            base.OnCellMouseDown(e);
            if (e.Button == MouseButtons.Left && IsBox(e))
                _tree.Toggle(GetRow(e.RowIndex));
        }

        protected override void OnCellMouseDoubleClick(DataGridViewCellMouseEventArgs e)
        {
            base.OnCellMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left || GetRow(e.RowIndex) == null)
                return;
            if (GetRow(e.RowIndex).HasChildren != true)
                StartEdit();
            else if (!IsBox(e))
                _tree.Toggle(GetRow(e.RowIndex));
        }

        protected override void OnCellValueNeeded(DataGridViewCellValueEventArgs e)
        {
            var row = GetRow(e.RowIndex);
            e.Value = row == null ? "" : GetText(row, e.ColumnIndex);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            _colors = GetColors();
            base.OnPaint(e);
        }

        /// <summary>The emphases of the row, for drawing and for the editor (FR-009a).</summary>
        protected override void OnCellFormatting(DataGridViewCellFormattingEventArgs e)
        {
            var row = GetRow(e.RowIndex);
            // While the rows are taken away the grid still asks for the last one.
            if (row != null && _values != null)
            {
                var value = _values.Get(row);
                var shown = e.ColumnIndex == ValueColumn ? value : e.ColumnIndex == SecondColumn ? value.Second : null;
                var style = e.CellStyle;
                style.BackColor = _colors.GetBackground(value.IsDifferent);
                style.ForeColor = e.ColumnIndex <= 1 ? _colors.GetText(row.Access) : _colors.GetText(shown?.IsNotDefault == true);
                style.SelectionBackColor = _colors.GetChosenBackground(value.IsDifferent);
                style.SelectionForeColor = _colors.ChosenText;
                if (shown?.IsNotDefault == true)
                    style.Font = GetBold(style.Font);
            }

            base.OnCellFormatting(e);
        }

        private Font GetBold(Font font)
        {
            if (_usual != font)
                (_usual, _bold) = (font, new Font(font, FontStyle.Bold));
            return _bold;
        }

        protected override void OnCellToolTipTextNeeded(DataGridViewCellToolTipTextNeededEventArgs e)
        {
            var row = GetRow(e.RowIndex);
            if (row != null)
                e.ToolTipText = e.ColumnIndex == ValueColumn ? RowText.Explain(row, _values.Get(row)) :
                    e.ColumnIndex == SecondColumn ? RowText.ExplainSecond(row, _values.Get(row)) : GetText(row, e.ColumnIndex);
        }

        protected override void OnScroll(ScrollEventArgs e)
        {
            base.OnScroll(e);
            ReportDisplayedRows();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            ReportDisplayedRows();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            ReportDisplayedRows();
        }

        protected override void OnCurrentCellChanged(EventArgs e)
        {
            base.OnCurrentCellChanged(e);
            if (!_isReloading)
                CurrentTreeRowChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>The name of a heading runs over all columns.</summary>
        protected override void OnRowPostPaint(DataGridViewRowPostPaintEventArgs e)
        {
            base.OnRowPostPaint(e);
            var row = GetRow(e.RowIndex);
            if (row == null || row.Key != null || row.Parameter != null)
                return;
            var left = TreeCell.GetTextLeft(row, Font, e.RowBounds.Height);
            var bounds = new Rectangle(e.RowBounds.Left + left - HorizontalScrollingOffset, e.RowBounds.Top, GetNameWidth(row) - left, e.RowBounds.Height);
            TextRenderer.DrawText(e.Graphics, RowText.GetName(row), Font, bounds,
                e.State.HasFlag(DataGridViewElementStates.Selected) ? _colors.ChosenText : _colors.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        /// <summary>The number of differences needs its column.</summary>
        private int GetNameWidth(Row row) => Columns[SecondColumn].Visible && GetText(row, SecondColumn).Length > 0
            ? Columns[0].Width + Columns[1].Width + Columns[ValueColumn].Width
            : Columns.GetColumnsWidth(DataGridViewElementStates.Visible);

        protected override void Dispose(bool disposing)
        {
            if (disposing && _tree != null)
                _tree.Changed -= OnTreeChanged;
            base.Dispose(disposing);
            if (disposing)
                _bold?.Dispose();
        }

        private string GetText(Row row, int column)
        {
            switch (column)
            {
                case 0:
                    return row.Number.Length > 0 ? row.Number : RowText.GetName(row);
                case 1:
                    return row.Number.Length > 0 ? RowText.ToOneLine(RowText.GetName(row)) : "";
                case ValueColumn:
                    return RowText.GetValue(row, _values.Get(row));
                case SecondColumn:
                    return RowText.GetSecond(row, _values.Get(row));
                case UnitColumn:
                    return _values.Get(row).Unit;
                default:
                    return RowText.ToOneLine(row.Description?.Get(AppText.Language) ?? "");
            }
        }

        private bool IsBox(DataGridViewCellMouseEventArgs e)
        {
            var row = e.ColumnIndex == 0 ? GetRow(e.RowIndex) : null;
            if (row?.HasChildren != true)
                return false;
            // The whole height counts, and a little more on both sides, so that it is easy to hit.
            var box = TreeCell.GetBox(row, Font, Rows.SharedRow(e.RowIndex).Height);
            return e.X >= box.Left - box.Width / 2 && e.X < box.Right + box.Width / 2;
        }

        private int IndexOf(Row row)
        {
            for (var i = 0; i < _shown.Count; i++)
            {
                if (_shown[i] == row)
                    return i;
            }

            return -1;
        }

        /// <summary>The place of a row, or of the nearest row above it in the tree that is shown.</summary>
        private int IndexOfNearest(Row row)
        {
            var index = -1;
            for (; row != null && index < 0; row = row.Parent)
                index = IndexOf(row);
            return index;
        }

        private void ReportDisplayedRows()
        {
            if (_isReloading || !IsHandleCreated)
                return;
            var (top, count) = (FirstDisplayedScrollingRowIndex, DisplayedRowCount(true));
            if (top == _reportedTop && count == _reportedCount && _reportedRows == _shown)
                return;
            _reportedTop = top;
            _reportedCount = count;
            _reportedRows = _shown;
            DisplayedRowsChanged?.Invoke(this, EventArgs.Empty);
        }

        private void OnTreeChanged(object sender, EventArgs e)
        {
            // The editor must not lose its row.
            if (IsEditing)
                _mustReload = true;
            else
                Reload();
        }

        /// <summary>Keeps what is in the editor if it is another value and a valid one. False if it is refused.</summary>
        private bool CheckEditor()
        {
            _entry = null;
            var value = ReadEditor();
            if (value == null)
                return true;
            if (!CheckEntry(_editedRow, value))
                return false;
            _entry = (_editedRow, value);
            return true;
        }

        /// <summary>A text or a value from the list; null if it is the one from before.</summary>
        private object ReadEditor()
        {
            var chosen = (EditingControl as OptionEditor)?.Chosen;
            if (chosen != null)
                return Offer.Chosen >= 0 && Offer.Choices[Offer.Chosen].Value.Equals(chosen) ? null : chosen;
            return EditingControl == null || !Offer.IsTextPossible || EditingControl.Text == Offer.Text ? null : EditingControl.Text;
        }

        private void GiveEntry()
        {
            if (IsEditing || IsDisposed)
                return;
            // Now the grid has put it aside.
            _textEditor?.Forget();
            if (CurrentTreeRow != null && CurrentTreeRow == _editedRow)
                CurrentCell = this[_formerColumn, CurrentCell.RowIndex];
            _editedRow = null;
            if (_mustReload)
            {
                _mustReload = false;
                Reload();
            }

            if (_entry == null)
                return;
            var (row, value) = _entry.Value;
            _entry = null;
            OnEntered(row, value);
        }

        protected override void OnEditingControlShowing(DataGridViewEditingControlShowingEventArgs e)
        {
            base.OnEditingControlShowing(e);
            _textEditor = e.Control as TextEditor ?? _textEditor;
        }

        /// <summary>Takes over the list; the chosen row and the position stay where they were.</summary>
        private void Reload(bool makeAllRowsAgain = false)
        {
            var current = CurrentTreeRow;
            var column = CurrentCell?.ColumnIndex ?? 0;
            var top = GetRow(FirstDisplayedScrollingRowIndex);
            _isReloading = true;
            try
            {
                var rows = _tree?.Rows ?? new Row[0];
                if (makeAllRowsAgain || RowCount - rows.Count > MaxRemovedOneByOne)
                    Rows.Clear();
                _shown = rows;
                RowCount = rows.Count;
                var index = IndexOfNearest(current);
                if (index < 0 && rows.Count > 0)
                    index = 0;
                if (index >= 0)
                    CurrentCell = this[column, index];
                var topIndex = IndexOfNearest(top);
                if (topIndex >= 0 && DisplayedRowCount(false) > 0)
                    FirstDisplayedScrollingRowIndex = topIndex;
            }
            finally
            {
                _isReloading = false;
            }

            ShowValues();
            ReportDisplayedRows();
        }
    }
}
