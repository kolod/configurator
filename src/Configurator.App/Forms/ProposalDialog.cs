using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Core.Agents;
using Configurator.Core.Communication;
using AgentTexts = Configurator.App.Controls.AgentText;

namespace Configurator.App.Forms
{
    /// <summary>
    /// What an agent wants to change, and the decision of the person (contracts/screens.md of specs/008-mcp-server). "OK" comes with a
    /// <see cref="PlanDialog.Confirmation"/>, "No" is a refusal, and "Cancel" leaves the proposal open.
    /// </summary>
    internal sealed class ProposalDialog : PlanDialog
    {
        private const int MaxLines = 6;
        private const int MaxMissingLines = 3;

        private readonly AgentServer _server;
        private readonly Proposal _proposal;
        private readonly Label _agent = CreateLabel();
        private readonly TextBox _reason = CreateText();

        /// <summary>What the person has to know before looking at the list.</summary>
        private readonly Label _notes = CreateLabel();

        private readonly Label _toChoose = CreateLabel();

        private readonly Label _copy = CreateLabel();

        /// <summary>A path can be longer than the window is wide.</summary>
        private readonly TextBox _target = new TextBox { ReadOnly = true, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill };

        private readonly TextBox _missing;
        private readonly Label _time = new Label { AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };

        /// <param name="plan">The list that was made last for the proposal.</param>
        public ProposalDialog(AgentServer server, Proposal proposal, ChangePlan plan)
            : base(plan)
        {
            (_server, _proposal) = (server, proposal);
            Choices.Controls.Add(_toChoose);
            if (Decisions.TryGetValue(Decision.IncompleteCopyAccepted, out var incomplete))
            {
                _missing = CreateText();
                Points.Controls.Add(_missing);
                Points.Controls.SetChildIndex(_missing, Points.Controls.IndexOf(incomplete) + 1);
            }

            server.Changed += OnServerChanged;
            Arrange(new Control[] { _agent, _reason, _notes }, new Control[] { _copy, _target }, _time);
        }

        internal string AgentText => _agent.Text;
        internal TextBox ReasonField => _reason;
        internal string NotesText => _notes.Text;
        internal string ToChooseText => _toChoose.Text;
        internal string CopyText => _copy.Text;
        internal string TargetText => _target.Text;
        internal string MissingText => _missing?.Text;
        internal string TimeText => _time.Text;

        protected override string NewValuesText => AppText.Get("Header_Proposed");
        protected override bool CanAccept => _proposal.IsOpen;

        protected override void ApplyTexts()
        {
            Text = AppText.Get("Proposal_Title");
            _agent.Text = _proposal.Agent == null ? AppText.Get("Proposal_Unnamed") : AppText.Format("Proposal_Agent", _proposal.Agent);
            // Nothing in it is interpreted. The field needs the line ends of Windows.
            SetText(_reason, AgentTexts.ToPlainText(_proposal.Reason), MaxLines);
            var notes = new List<string>();
            if (_proposal.Cause == ProposalCause.ValuesChanged)
                notes.Add(AppText.Get("Proposal_ValuesChanged"));
            if (!Plan.Description.Device.IsVerified)
                notes.Add(SourceNames.DescribeDoubt(Plan.Description) ?? AppText.Get("Proposal_NotVerified"));
            _notes.Text = string.Join(Environment.NewLine, notes);
            _notes.Visible = notes.Count > 0;
            (_notes.BackColor, _notes.ForeColor) = RowColors.Get().GetWarning();
            _copy.Text = AppText.Get(_proposal.Target.IsNewFile ? "Proposal_CopyToNewFile" : "Proposal_CopyToFile");
            _target.Text = _proposal.Target.Path;
            if (_missing != null)
                SetText(_missing, string.Join(", ", GetMissing().Select(i => i.Key + " " + i.Name.Get(AppText.Language))), MaxMissingLines);
            _agent.Margin = _reason.Margin = _notes.Margin = _toChoose.Margin = _copy.Margin = _target.Margin = _time.Margin = new Padding(Em(0.25));
            ShowState();
            base.ApplyTexts();
            // So that the window fits on a small screen.
            Points.MaximumSize = new Size(0, Em(12));
        }

        protected override IEnumerable<string> GetHeading()
        {
            yield return AppText.Format("Write_Device", SourceNames.Describe(Plan));
            if (Plan.EqualCount > 0)
                yield return AppText.Format("Write_Equal", Plan.EqualCount);
        }

        protected override string GetCopyText() => null;

        protected override void ShowChoices()
        {
            var count = Marked.Sum(m => m.Count(k => !Included.Contains(k)));
            _toChoose.Text = count == 0 ? "" : AppText.Format("Proposal_ToChoose", count);
            _toChoose.Visible = count > 0;
        }

        /// <summary>Esc decides nothing.</summary>
        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData != Keys.Escape)
                return base.ProcessDialogKey(keyData);
            DialogResult = DialogResult.Cancel;
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _server.Changed -= OnServerChanged;
            base.Dispose(disposing);
        }

        private static TextBox CreateText() => new TextBox { Multiline = true, ReadOnly = true, WordWrap = true, Dock = DockStyle.Fill, BackColor = SystemColors.Window };

        /// <summary>As high as its text in the narrowest window, but not more than the number of lines.</summary>
        private void SetText(TextBox field, string text, int maxLines)
        {
            field.Text = text;
            var width = Em(44) - SystemInformation.VerticalScrollBarWidth;
            var lines = text.Split('\n').Sum(l => 1 + TextRenderer.MeasureText(l, Font, Size.Empty, TextFormatFlags.NoPrefix).Width / width);
            field.ScrollBars = lines > maxLines ? ScrollBars.Vertical : ScrollBars.None;
            field.Height = field.PreferredHeight - field.Font.Height + field.Font.Height * Math.Min(lines, maxLines);
        }

        private void OnServerChanged(object sender, EventArgs e)
        {
            ShowState();
            UpdateState();
        }

        /// <summary>The time left, or why nothing can be decided any more.</summary>
        private void ShowState()
        {
            _time.Text = _proposal.IsOpen ? AppText.Format("Proposal_TimeLeft", AgentTexts.GetMinutes(_server, _proposal)) : AgentTexts.Describe(_proposal);
            CancelChoice.Text = AppText.Get(_proposal.IsOpen ? "Proposal_Refuse" : "Button_Close");
            CancelChoice.DialogResult = _proposal.IsOpen ? DialogResult.No : DialogResult.Cancel;
        }
    }
}
