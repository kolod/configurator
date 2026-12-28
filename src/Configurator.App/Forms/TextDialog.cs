using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Configurator.App.Localization;

namespace Configurator.App.Forms
{
    /// <summary>A dialog with an explanation and a text that can be read, selected and copied.</summary>
    internal abstract class TextDialog : LocalizedForm
    {
        private readonly Label _heading = new Label { AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false };
        private readonly TextBox _text = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = true, Dock = DockStyle.Fill, BackColor = SystemColors.Window };
        private readonly Button _copy = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        private readonly Button _close = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, DialogResult = DialogResult.Cancel };

        protected TextDialog()
        {
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.AddRange(new Control[] { _close, _copy });
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(Em(0.5)) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(_heading, 0, 0);
            layout.Controls.Add(_text, 0, 1);
            layout.Controls.Add(buttons, 0, 2);
            Controls.Add(layout);
            _heading.Margin = _text.Margin = new Padding(Em(0.25));
            _copy.Padding = _close.Padding = new Padding(Em(0.5), 0, Em(0.5), 0);

            _copy.Click += (sender, e) => Copy();
            CancelButton = _close;
            AcceptButton = _close;
            ClientSize = new Size(Em(45), Em(25));
            MinimumSize = new Size(Em(25), Em(15));
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ActiveControl = _close;
        }

        public string Heading
        {
            get => _heading.Text;
            protected set => _heading.Text = value;
        }

        /// <summary>The text that can be copied.</summary>
        public string Content
        {
            get => _text.Text;
            protected set => _text.Text = value;
        }

        protected override void ApplyTexts()
        {
            _copy.Text = AppText.Get("Button_Copy");
            _close.Text = AppText.Get("Button_Close");
        }

        private void Copy()
        {
            try
            {
                Clipboard.SetDataObject(Heading + System.Environment.NewLine + Content, true, 5, 100);
            }
            catch (ExternalException)
            {
                MessageBox.Show(this, AppText.Get("Copy_Failed"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
