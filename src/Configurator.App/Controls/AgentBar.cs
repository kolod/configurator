using System;
using System.Drawing;
using System.Windows.Forms;
using Configurator.App.Localization;
using Configurator.Core.Agents;

namespace Configurator.App.Controls
{
    /// <summary>Shows below the toolbar what agents do, only while they have access, and ends it (FR-006). It never takes the keyboard focus.</summary>
    internal sealed class AgentBar : TableLayoutPanel
    {
        /// <summary>The menu has the same command for the keyboard.</summary>
        private sealed class QuietButton : Button
        {
            public QuietButton()
            {
                SetStyle(ControlStyles.Selectable, false);
                TabStop = false;
            }
        }

        private readonly Label _state = new Label { AutoSize = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
        private readonly Button _stop = new QuietButton { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.Right, UseVisualStyleBackColor = true };

        public AgentBar()
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Dock = DockStyle.Top;
            ColumnCount = 2;
            RowCount = 1;
            Visible = false;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Controls.Add(_state, 0, 0);
            Controls.Add(_stop, 1, 0);
            _stop.Click += (sender, e) => StopClicked?.Invoke(this, EventArgs.Empty);
        }

        public event EventHandler StopClicked;

        internal string StateText => _state.Text;
        internal Button StopButton => _stop;
        internal bool IsWarning { get; private set; }

        /// <summary>To be called again after a change of the language.</summary>
        public void ShowStatus(AccessStatus status)
        {
            // No layout of the window for each step of the progress.
            var text = status.State == AccessState.Off ? "" : AgentText.DescribeShort(status);
            if (_state.Text != text)
                _state.Text = text;
            _stop.Text = AppText.Get("AgentAccess_Stop");
            IsWarning = !status.IsLogWorking;
            (BackColor, ForeColor) = IsWarning ? RowColors.Get().GetWarning() : (SystemColors.Control, SystemColors.ControlText);
            Visible = status.State != AccessState.Off;
        }
    }
}
