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

        private readonly Label _proposal = new Label { AutoSize = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, Visible = false };
        private readonly Button _show = new QuietButton { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, UseVisualStyleBackColor = true };
        private readonly Button _refuse = new QuietButton { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, UseVisualStyleBackColor = true };
        private readonly FlowLayoutPanel _choices = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.Right, WrapContents = false, Margin = Padding.Empty, Visible = false
        };

        public AgentBar()
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Dock = DockStyle.Top;
            ColumnCount = 2;
            RowCount = 2;
            Visible = false;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Controls.Add(_state, 0, 0);
            Controls.Add(_stop, 1, 0);
            _choices.Controls.AddRange(new Control[] { _show, _refuse });
            Controls.Add(_proposal, 0, 1);
            Controls.Add(_choices, 1, 1);
            _show.Click += (sender, e) => ShowClicked?.Invoke(this, EventArgs.Empty);
            _refuse.Click += (sender, e) => RefuseClicked?.Invoke(this, EventArgs.Empty);
            _stop.Click += (sender, e) => StopClicked?.Invoke(this, EventArgs.Empty);
        }

        public event EventHandler StopClicked;
        public event EventHandler ShowClicked;
        public event EventHandler RefuseClicked;

        internal string StateText => _state.Text;
        internal Button StopButton => _stop;
        internal string ProposalText => _proposal.Visible ? _proposal.Text : "";
        internal Button ShowButton => _show;
        internal Button RefuseButton => _refuse;
        internal bool IsWarning { get; private set; }

        /// <summary>To be called again after a change of the language.</summary>
        /// <param name="proposal">What <see cref="AgentText.DescribeOpen"/> tells about a proposal that waits for the person, or null.</param>
        public void ShowStatus(AccessStatus status, string proposal)
        {
            // No layout of the window for each step of the progress.
            var text = status.State == AccessState.Off ? "" : AgentText.DescribeShort(status);
            if (_state.Text != text)
                _state.Text = text;
            _stop.Text = AppText.Get("AgentAccess_Stop");
            _show.Text = AppText.Get("AgentBar_Show");
            _refuse.Text = AppText.Get("Proposal_Refuse");
            if (proposal != null)
                _proposal.Text = proposal;
            _proposal.Visible = _choices.Visible = proposal != null;
            IsWarning = !status.IsLogWorking || status.Failure != null;
            (BackColor, ForeColor) = IsWarning ? RowColors.Get().GetWarning() : (SystemColors.Control, SystemColors.ControlText);
            Visible = status.State != AccessState.Off;
        }
    }
}
