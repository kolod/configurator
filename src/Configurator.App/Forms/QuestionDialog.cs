using System.Drawing;
using System.Windows.Forms;

namespace Configurator.App.Forms
{
    /// <summary>
    /// A question that is answered by naming what will be done. "Cancel" is preselected and also the answer to Esc
    /// and to closing the window.
    /// </summary>
    internal abstract class QuestionDialog : LocalizedForm
    {
        private readonly Label _question = new Label { AutoSize = true, UseMnemonic = false };
        private readonly Button _accept = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, DialogResult = DialogResult.OK };
        private readonly Button _cancel = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, DialogResult = DialogResult.Cancel };

        protected QuestionDialog()
        {
            var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.AddRange(new Control[] { _cancel, _accept });
            var layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 2, Padding = new Padding(Em(0.5)) };
            layout.Controls.Add(_question, 0, 0);
            layout.Controls.Add(buttons, 0, 1);
            Controls.Add(layout);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            CancelButton = _cancel;
            AcceptButton = _cancel;
            ActiveControl = _cancel;
        }

        protected abstract string Question { get; }
        protected abstract string AcceptText { get; }
        protected abstract string CancelText { get; }

        internal Button Accept => _accept;

        protected override void ApplyTexts()
        {
            _question.MaximumSize = new Size(Em(32), 0);
            _question.Margin = new Padding(Em(0.25), Em(0.25), Em(0.25), Em(1));
            _accept.Padding = _cancel.Padding = new Padding(Em(0.5), 0, Em(0.5), 0);
            _question.Text = Question;
            _accept.Text = AcceptText;
            _cancel.Text = CancelText;
        }
    }
}
