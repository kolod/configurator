using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Core.Agents;
using Configurator.Core.Descriptions;
using Configurator.Core.Text;
using Configurator.Core.Workspaces;
using AgentTexts = Configurator.App.Controls.AgentText;

namespace Configurator.App.Forms
{
    /// <summary>
    /// What an agent wants to change in the open file, and the decision of the person (contracts/screens.md of specs/008-mcp-server). Each protection that a new
    /// description takes away has a box of its own (FR-036d). The answers are those of <see cref="ProposalDialog"/>.
    /// </summary>
    internal sealed class FileProposalDialog : LocalizedForm
    {
        private const int MaxReasonLines = 4;
        private const int MaxMissingLines = 2;

        /// <summary>A longer line is continued in the next row, because every row has to be readable completely.</summary>
        private const int MaxLine = 300;

        private readonly AgentServer _server;
        private readonly Proposal _proposal;
        private readonly FileChangePlan _plan;
        private readonly TableLayoutPanel _layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        private readonly Label _agent = CreateLabel();
        private readonly TextBox _reason = CreateText();
        private readonly Label _target = CreateLabel();
        private readonly TextBox _file = CreatePath();
        private readonly Label _notes = CreateLabel();
        private readonly Label _toAccept = CreateLabel();
        private readonly TextGrid _losses = new TextGrid(true, 5.5, 5, 9, 0, 9, 9) { Dock = DockStyle.Fill };
        private readonly CheckBox _missing = new WrappingCheckBox();
        private readonly TextBox _missingItems = CreateText();
        private readonly Label _heading = CreateLabel();
        private readonly TextGrid _differences;
        private readonly Label _copy = CreateLabel();
        private readonly TextBox _folder = CreatePath();
        private readonly Label _time = new Label { AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
        private readonly Button _accept = CreateButton();
        private readonly Button _cancel = CreateButton();

        /// <param name="plan">That of the proposal.</param>
        /// <param name="folder">Where the file from before is kept.</param>
        public FileProposalDialog(AgentServer server, Proposal proposal, FileChangePlan plan, string folder)
        {
            (_server, _proposal, _plan) = (server, proposal, plan);
            _differences = (plan.Kind == FileChangeKind.Values ? new TextGrid(false, 5, 0, 12, 12) : new TextGrid(false, 5, 2, 0));
            _differences.Dock = DockStyle.Fill;
            (_file.Text, _folder.Text) = (plan.Path, folder);

            var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            buttons.Controls.AddRange(new Control[] { _cancel, _accept });
            var end = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Dock = DockStyle.Fill, Margin = Padding.Empty };
            end.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            end.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            end.Controls.Add(_time, 0, 0);
            end.Controls.Add(buttons, 1, 0);

            _layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var controls = new List<Control> { _agent, _reason, _target, _file, _notes };
            if (plan.Losses.Count > 0)
                controls.AddRange(new Control[] { _toAccept, _losses });
            if (plan.Missing.Count > 0)
                controls.AddRange(new Control[] { _missing, _missingItems });
            controls.AddRange(new Control[] { _heading, _differences, _copy, _folder, end });
            foreach (var control in controls)
            {
                _layout.RowStyles.Add(control is TextGrid ? new RowStyle(SizeType.Percent, 50) : new RowStyle(SizeType.AutoSize));
                // With its number, because otherwise the rows after a hidden control would move up.
                _layout.Controls.Add(control, 0, _layout.RowStyles.Count - 1);
            }

            Controls.Add(_layout);
            _layout.ClientSizeChanged += (sender, e) => WrapMissing();
            _losses.TickedChanged += (sender, e) => ShowState();
            _missing.CheckedChanged += (sender, e) => ShowState();
            _accept.Click += (sender, e) => Accept();
            server.Changed += OnServerChanged;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            // No AcceptButton: Enter in a list must neither write nor close the window.
            ApplyLanguage();
            Size = new Size(Math.Max(MinimumSize.Width, Em(64)), Math.Max(MinimumSize.Height, Em(44)));
            ActiveControl = _cancel;
        }

        /// <summary>For the change that was shown; null unless the person chose "Write".</summary>
        public FileConfirmation Confirmation { get; private set; }

        internal string AgentText => _agent.Text;
        internal TextBox ReasonField => _reason;
        internal string FileText => _file.Text;
        internal string TargetText => _target.Text;
        internal string NotesText => _notes.Text;
        internal string ToAcceptText => _toAccept.Text;
        internal TextGrid Losses => _losses;
        internal CheckBox MissingBox => _missing;
        internal string MissingText => _missingItems.Text;
        internal TextGrid Differences => _differences;
        internal string FolderText => _folder.Text;
        internal string TimeText => _time.Text;
        internal Button AcceptChoice => _accept;
        internal Button CancelChoice => _cancel;

        protected override void ApplyTexts()
        {
            Text = AppText.Get("Proposal_Title");
            _agent.Text = _proposal.Agent == null ? AppText.Get("Proposal_Unnamed") : AppText.Format("Proposal_Agent", _proposal.Agent);
            SetText(_reason, AgentTexts.ToPlainText(_proposal.Reason), MaxReasonLines);
            _target.Text = _plan.Kind == FileChangeKind.Values ? AppText.Format("FileProposal_Values", _plan.BaseVersion.Number) : AppText.Get("FileProposal_Description");
            _notes.Text = SourceNames.DescribeDoubt(_plan.Description) ?? "";
            _notes.Visible = _notes.Text.Length > 0;
            (_notes.BackColor, _notes.ForeColor) = RowColors.Get().GetWarning();
            _missing.Text = _plan.Missing.Count == 0 ? "" : AppText.Format("FileProposal_Missing", _plan.BaseVersion.Number, _plan.Missing.Count);
            SetText(_missingItems, string.Join(", ", _plan.Missing.Select(k => k + " " + AgentTexts.ToLine(_plan.Description.Find(k)?.Name.Get(AppText.Language) ?? ""))), MaxMissingLines);
            _copy.Text = AppText.Get("FileProposal_Copy");
            _accept.Text = AppText.Get("Write_Accept");
            _accept.Padding = _cancel.Padding = new Padding(Em(0.5), 0, Em(0.5), 0);
            _layout.Padding = new Padding(Em(0.5));
            foreach (var control in new Control[] { _agent, _reason, _target, _file, _notes, _toAccept, _losses, _missing, _missingItems, _heading, _differences, _copy, _folder, _time })
                control.Margin = new Padding(Em(0.25));
            _losses.MinimumSize = _differences.MinimumSize = new Size(0, Em(6));
            ShowLosses();
            ShowDifferences();
            ShowState();

            var width = Em(54);
            var frame = Size - ClientSize;
            WrapMissing();
            var needed = _layout.GetPreferredSize(new Size(width - frame.Width, 0)).Height + frame.Height;
            MinimumSize = new Size(width, Math.Min(needed, Screen.FromControl(this).WorkingArea.Height));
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

        private static Label CreateLabel() => new Label { AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false };
        private static TextBox CreateText() => new TextBox { Multiline = true, ReadOnly = true, WordWrap = true, Dock = DockStyle.Fill, BackColor = SystemColors.Window };
        private static TextBox CreatePath() => new TextBox { ReadOnly = true, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill };
        private static Button CreateButton() => new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };

        /// <summary>As high as its text in the narrowest window, but not more than the number of lines.</summary>
        private void SetText(TextBox field, string text, int maxLines)
        {
            field.Text = text;
            var width = Em(50) - SystemInformation.VerticalScrollBarWidth;
            var lines = text.Split('\n').Sum(l => 1 + TextRenderer.MeasureText(l, Font, Size.Empty, TextFormatFlags.NoPrefix).Width / width);
            field.ScrollBars = lines > maxLines ? ScrollBars.Vertical : ScrollBars.None;
            field.Height = field.PreferredHeight - field.Font.Height + field.Font.Height * Math.Min(lines, maxLines);
        }

        /// <summary>A box breaks its text into lines only if it has a largest width.</summary>
        private void WrapMissing() => _missing.MaximumSize = new Size(Math.Max(_layout.ClientSize.Width - _layout.Padding.Horizontal - _missing.Margin.Horizontal, 1), 0);

        private void ShowLosses() => _losses.Show(
            new[] { "FileProposal_Accept", "Column_Number", "Column_Name", "FileProposal_Protection", "FileProposal_Before", "FileProposal_After" }.Select(AppText.Get).ToArray(),
            _plan.Losses.Select(l => new[]
            {
                l.Key?.ToString() ?? "", AgentTexts.ToLine(l.Name?.Get(AppText.Language) ?? ""),
                AppText.Get(l.Part) + (l.Part == ProtectionPart.SecretMark ? Environment.NewLine + AppText.Get("FileProposal_Secret") : ""), AgentTexts.ToLine(l.Before), AgentTexts.ToLine(l.After)
            }).ToList(), new int[0]);

        private void ShowDifferences()
        {
            _heading.Text = AppText.Format("FileProposal_Changes", _proposal.ChangeCount);
            if (_plan.Kind == FileChangeKind.Values)
            {
                var values = new RowValues(_plan.Description) { Language = AppText.Language };
                _differences.Show(new[] { AppText.Get("Column_Number"), AppText.Get("Column_Name"), AppText.Format("Header_Version", _plan.BaseVersion.Number), AppText.Get("Header_Proposed") },
                    _plan.Values.Select(c => new[]
                    {
                        c.Item.Key.ToString(), c.Item.Name.Get(AppText.Language), values.Format(c.Item, c.Before, _plan.BaseVersion), values.Format(c.Item, c.After, _plan.NewValues)
                    }).ToList(), new int[0]);
                return;
            }

            var rows = new List<string[]>();
            var marked = new HashSet<int>();
            foreach (var line in _plan.Lines)
            {
                var (sign, number) = (line.Change == LineChange.Added ? "+" : line.Change == LineChange.Removed ? "\u2212" : "", line.Number.ToString());
                foreach (var part in Split(AgentTexts.ToLine(line.Text)))
                {
                    if (line.Change != LineChange.None)
                        marked.Add(rows.Count);
                    rows.Add(new[] { number, sign, part });
                    number = "";
                }
            }

            _differences.Show(new[] { AppText.Get("FileProposal_Line"), "", AppText.Get("FileProposal_Text") }, rows, marked);
        }

        private static IEnumerable<string> Split(string line)
        {
            var start = 0;
            do
            {
                var length = Math.Min(MaxLine, line.Length - start);
                if (start + length < line.Length && char.IsHighSurrogate(line[start + length - 1]))
                    length--;
                yield return line.Substring(start, length);
                start += length;
            }
            while (start < line.Length);
        }

        private FileConfirmation CreateConfirmation() => _plan.Confirm(new FileDecisions
        {
            AcceptedLosses = _losses.Ticked.Select(i => _plan.Losses[i]).ToList(), MissingAccepted = _missing.Checked
        });

        private void OnServerChanged(object sender, EventArgs e) => ShowState();

        /// <summary>The time left, or why nothing can be decided any more, and what is missing for a decision.</summary>
        private void ShowState()
        {
            var isOpen = _proposal.IsOpen;
            _time.Text = isOpen ? AppText.Format("Proposal_TimeLeft", AgentTexts.GetMinutes(_server, _proposal)) : AgentTexts.Describe(_proposal);
            _cancel.Text = AppText.Get(isOpen ? "Proposal_Refuse" : "Button_Close");
            _cancel.DialogResult = isOpen ? DialogResult.No : DialogResult.Cancel;
            _toAccept.Text = AppText.Format("FileProposal_ToAccept", _plan.Losses.Count - _losses.Ticked.Count);
            _accept.Enabled = isOpen && CreateConfirmation() != null;
        }

        private void Accept()
        {
            if (!_proposal.IsOpen)
                return;
            Confirmation = CreateConfirmation();
            if (Confirmation != null)
                DialogResult = DialogResult.OK;
        }
    }
}
