using System;
using System.Windows.Forms;

namespace Configurator.App.Controls
{
    /// <summary>A cell with a value. The row that is being edited decides whether it gets a list or a text box (research R-2).</summary>
    internal sealed class ValueCell : DataGridViewTextBoxCell
    {
        public override Type EditType => HasList ? typeof(OptionEditor) : typeof(TextEditor);

        private bool HasList => (DataGridView as ParameterGrid)?.Offer?.Choices.Count > 0;

        public override void InitializeEditingControl(int rowIndex, object initialFormattedValue, DataGridViewCellStyle dataGridViewCellStyle)
        {
            // It gives the control the text of the table, with its signs, which is no entry.
            base.InitializeEditingControl(rowIndex, initialFormattedValue, dataGridViewCellStyle);
            var offer = ((ParameterGrid)DataGridView).Offer;
            if (DataGridView.EditingControl is TextEditor box)
                box.Start(offer);
            else
                ((OptionEditor)DataGridView.EditingControl).Start(offer);
        }
    }
}
