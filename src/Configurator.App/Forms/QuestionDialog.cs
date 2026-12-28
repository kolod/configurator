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
        private readonly TextBox _details = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, BackColor = SystemColors.Window };
        private readonly TableLayoutPanel _points = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Margin = Padding.Empty };
        private readonly Button _other = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, DialogResult = DialogResult.No };
        private readonly Button _accept = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, DialogResult = DialogResult.OK };
        private readonly Button _cancel = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, DialogResult = DialogResult.Cancel };

        protected QuestionDialog()
        {
            var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.AddRange(new Control[] { _cancel, _other, _accept });
            var layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 4, Padding = new Padding(Em(0.5)) };
            layout.Controls.Add(_question, 0, 0);
            layout.Controls.Add(_details, 0, 1);
            layout.Controls.Add(_points, 0, 2);
            layout.Controls.Add(buttons, 0, 3);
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

        /// <summary>A longer text to read or copy, or null.</summary>
        protected virtual string Details => null;

        /// <summary>A third answer, which gives <see cref="DialogResult.No"/>, or null.</summary>
        protected virtual string OtherText => null;

        /// <summary>For boxes that have to be ticked before the question can be accepted.</summary>
        protected TableLayoutPanel Points => _points;

        internal Button Accept => _accept;
        internal string QuestionText => _question.Text;
        internal string DetailsText => _details.Text;

        protected override void ApplyTexts()
        {
            _question.MaximumSize = new Size(Em(32), 0);
            _question.Margin = new Padding(Em(0.25), Em(0.25), Em(0.25), Em(1));
            _details.Size = new Size(Em(32), Em(12));
            _details.Text = Details ?? "";
            _details.Visible = Details != null;
            _other.Text = OtherText ?? "";
            _other.Visible = OtherText != null;
            _other.Padding = _accept.Padding = _cancel.Padding = new Padding(Em(0.5), 0, Em(0.5), 0);
            _question.Text = Question;
            _accept.Text = AcceptText;
            _cancel.Text = CancelText;
        }
    }
}
