using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Configurator.App.Localization;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;

namespace Configurator.App.Controls
{
    /// <summary>What a plan writes and what not. Marked parameters have a box to include them (FR-032).</summary>
    internal sealed class PlanGrid : DataGridView
    {
        internal const int IncludeColumn = 0;
        internal const int NameColumn = 2;
        internal const int PresentColumn = 3;
        internal const int NewColumn = 4;
        internal const int RemarkColumn = 5;
        private static readonly double[] Widths = { 5.5, 5, 13, 7, 7, 20 };

        public PlanGrid()
        {
            DoubleBuffered = true;
            // The boxes are changed by the owner, which makes a new list each time.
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
            // The reasons can be long and must be readable completely.
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCells;
            DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            for (var i = 0; i < Widths.Length; i++)
            {
                Columns.Add(new DataGridViewTextBoxColumn
                {
                    SortMode = DataGridViewColumnSortMode.NotSortable,
                    AutoSizeMode = i == RemarkColumn ? DataGridViewAutoSizeColumnMode.Fill : DataGridViewAutoSizeColumnMode.None
                });
            }

            CellContentClick += (sender, e) => Toggle(e.RowIndex);
        }

        /// <summary>The user wants to include a marked parameter, or not any more.</summary>
        public event Action<ItemKey> Toggled;

        /// <param name="newValues">The title of the column with the new values.</param>
        public void ApplyLanguage(string newValues)
        {
            var em = Font.Height;
            for (var i = 0; i < Widths.Length; i++)
            {
                if (i == RemarkColumn)
                    Columns[i].MinimumWidth = (int)(em * 10);
                else
                    Columns[i].Width = (int)(em * Widths[i]);
            }

            RowTemplate.Height = (int)(em * 1.4);
            Columns[IncludeColumn].HeaderText = AppText.Get("Write_Include");
            Columns[1].HeaderText = AppText.Get("Column_Number");
            Columns[NameColumn].HeaderText = AppText.Get("Column_Name");
            Columns[PresentColumn].HeaderText = AppText.Get("Source_Device");
            Columns[NewColumn].HeaderText = newValues;
            Columns[RemarkColumn].HeaderText = AppText.Get("Write_Remark");
        }

        /// <param name="marked">Everything that has a box.</param>
        /// <param name="included">Those that are ticked.</param>
        public void Show(ChangePlan plan, ICollection<ItemKey> marked, ICollection<ItemKey> included)
        {
            var values = new RowValues(plan.Description) { Language = AppText.Language };
            var top = FirstDisplayedScrollingRowIndex;
            var current = CurrentRow?.Tag as ItemKey;
            var rows = new List<DataGridViewRow> { CreateHeading(AppText.Format("Write_Changes", plan.Writes.Count)) };
            rows.AddRange(plan.Writes.Select(w => Create(w.Item.Key, w.Item, values.Format(w.Item, w.Present, plan.PresentValues),
                values.Format(w.Item, w.New, plan.PlannedValues), string.Join(Environment.NewLine, GetRemarks(w, plan.Attempt.Adapter.IsConverter)))));
            // Nearly all measured values differ, and among them the other exclusions would be overlooked.
            var excluded = plan.Exclusions.ToLookup(e => e.Reason == ExclusionReason.Volatile);
            AddExcluded("Write_Excluded", excluded[false].ToList());
            if (excluded[true].Any())
                AddExcluded("Write_Measured", excluded[true].ToList());

            SuspendLayout();
            Rows.Clear();
            Rows.AddRange(rows.ToArray());
            // The parameter may be in the other part now, and the user should not lose it.
            var index = current == null ? -1 : rows.FindIndex(r => r.Tag is ItemKey key && key.Equals(current));
            if (index >= 0)
                CurrentCell = Rows[index].Cells[IncludeColumn];
            else if (top >= 0 && top < Rows.Count)
                FirstDisplayedScrollingRowIndex = top;
            if (index < 0)
                ClearSelection();
            ResumeLayout();

            void AddExcluded(string heading, IReadOnlyCollection<Exclusion> exclusions)
            {
                rows.Add(CreateHeading(AppText.Format(heading, exclusions.Count)));
                rows.AddRange(exclusions.Select(e => Create(e.Key, e.Item, values.Format(e.Item, plan.PresentValues.Find(e.Key), plan.PresentValues),
                    values.Format(e.Item, plan.RequestedValues.Find(e.Key), plan.RequestedValues), DeviceText.Get(e, AppText.Language))));
            }

            DataGridViewRow Create(ItemKey key, Item item, string present, string newValue, string remark)
            {
                var row = new DataGridViewRow { Tag = key };
                row.Cells.Add(marked.Contains(key) ? new DataGridViewCheckBoxCell { Value = included.Contains(key) } : (DataGridViewCell)new DataGridViewTextBoxCell());
                foreach (var text in new[] { key.ToString(), item?.Name.Get(AppText.Language) ?? "", present, newValue, remark })
                    row.Cells.Add(new DataGridViewTextBoxCell { Value = text });
                return row;
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space && CurrentRow != null)
            {
                Toggle(CurrentRow.Index);
                e.Handled = true;
                return;
            }

            base.OnKeyDown(e);
        }

        private void Toggle(int index)
        {
            // Afterwards, because the list must not change while the grid handles its own message.
            if (index >= 0 && Rows[index].Cells[IncludeColumn] is DataGridViewCheckBoxCell && Rows[index].Tag is ItemKey key)
                BeginInvoke(new Action(() => Toggled?.Invoke(key)));
        }

        private DataGridViewRow CreateHeading(string text)
        {
            var row = new DataGridViewRow();
            row.DefaultCellStyle.BackColor = SystemColors.Control;
            row.DefaultCellStyle.ForeColor = SystemColors.ControlText;
            for (var i = 0; i < Widths.Length; i++)
                row.Cells.Add(new DataGridViewTextBoxCell { Value = i == NameColumn ? text : "" });
            return row;
        }

        private static IEnumerable<string> GetRemarks(PlannedWrite write, bool isConverter)
        {
            if (write.Item.Flags.HasFlag(ItemFlags.Dangerous))
                yield return AppText.Get("Mark_Dangerous");
            foreach (var flag in new[] { ItemFlags.Communication, ItemFlags.DeviceSpecific })
            {
                if (write.Item.Flags.HasFlag(flag))
                    yield return AppText.Get(flag);
            }

            if (isConverter && write.Item.Flags.HasFlag(ItemFlags.Communication))
                yield return AppText.Get("Converter_Communication");

            if (write.Condition == PlannedCondition.Unknown)
                yield return AppText.Format("Write_ConditionUnknown", write.ConditionText?.Get(AppText.Language) ?? "?");
            if (write.Condition == PlannedCondition.FalseUntilWritten)
                yield return AppText.Get("Write_AfterOthers");
        }
    }
}
