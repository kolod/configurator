using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;

namespace Configurator.App.Forms
{
    /// <summary>
    /// Everything that is going to be written, and the decisions of the user (FR-032, FR-033 of feature 003). Nothing is decided in
    /// advance, and only the button "Write" gives a <see cref="Confirmation"/>, for exactly the list that is shown. A derived constructor ends
    /// with <see cref="Arrange"/>.
    /// </summary>
    internal abstract class PlanDialog : LocalizedForm
    {
        /// <summary>The marks that need an explicit choice.</summary>
        private static readonly ExclusionReason[] Marks = { ExclusionReason.Dangerous, ExclusionReason.Communication, ExclusionReason.DeviceSpecific };

        private readonly HashSet<ItemKey> _markedKeys;
        private readonly HashSet<ItemKey> _included = new HashSet<ItemKey>();
        private ChangePlan _plan;
        private bool _isShowing;

        private readonly TableLayoutPanel _layout = CreateColumn();
        private readonly Label _heading = CreateLabel();
        private readonly PlanGrid _grid = new PlanGrid { Dock = DockStyle.Fill };
        private readonly Label _steps = CreateLabel();

        /// <summary>What the user may choose; kept apart, so that nobody ticks it only to be able to write.</summary>
        private readonly TableLayoutPanel _choices = CreateColumn();

        private readonly Label _needed = CreateLabel();
        private readonly TableLayoutPanel _points = CreateColumn();
        private readonly TableLayoutPanel _conditions = CreateColumn();
        private readonly Dictionary<Decision, CheckBox> _decisions = new Dictionary<Decision, CheckBox>();
        private readonly List<(CheckBox Box, string Text, IReadOnlyList<ItemKey> Keys)> _conditionBoxes = new List<(CheckBox, string, IReadOnlyList<ItemKey>)>();
        private readonly List<(WriteStep Step, Label Label, TextBox Box)> _passwords = new List<(WriteStep, Label, TextBox)>();
        private readonly Label _hint = CreateLabel();
        private readonly Button _accept = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        private readonly Button _cancel = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, DialogResult = DialogResult.Cancel };
        private readonly TableLayoutPanel _end = CreateColumn();

        /// <param name="plan">Without any marked parameter.</param>
        protected PlanDialog(ChangePlan plan)
        {
            _plan = plan;
            Marked = plan.Exclusions.Where(e => Marks.Contains(e.Reason)).ToLookup(e => e.Reason, e => e.Key);
            _markedKeys = new HashSet<ItemKey>(Marked.SelectMany(m => m));
            foreach (var decision in new[] { Decision.ModelConfirmed, Decision.OtherDeviceAccepted, Decision.IncompleteCopyAccepted, Decision.ConverterAccepted })
            {
                if (plan.NeededDecisions.Contains(decision))
                    AddDecision(decision, _points);
            }

            _points.Controls.Add(_conditions);
            foreach (var step in plan.Unlock.Where(s => s.Ask != null))
            {
                var label = new Label { AutoSize = true, UseMnemonic = false, Anchor = AnchorStyles.Left };
                var box = new TextBox { UseSystemPasswordChar = true, Anchor = AnchorStyles.Left };
                box.TextChanged += (sender, e) => UpdateState();
                var line = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
                line.Controls.AddRange(new Control[] { label, box });
                _points.Controls.Add(line);
                _passwords.Add((step, label, box));
            }
        }

        /// <param name="above">Before the device and the list.</param>
        /// <param name="aboveSteps">What is told about the copy, before the other steps.</param>
        /// <param name="besideButtons">Or null.</param>
        protected void Arrange(IEnumerable<Control> above, IEnumerable<Control> aboveSteps, Control besideButtons)
        {
            var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            buttons.Controls.AddRange(new Control[] { _cancel, _accept });
            if (besideButtons != null)
            {
                _end.ColumnCount = 2;
                _end.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                _end.Controls.Add(besideButtons, 0, 0);
            }

            _end.Controls.Add(buttons, _end.ColumnCount - 1, 0);
            foreach (var control in above.Concat(new Control[] { _heading, _grid, _choices }).Concat(aboveSteps).Concat(new Control[] { _steps, _needed, _points, _hint, _end }))
            {
                _layout.RowStyles.Add(control == _grid ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
                // With its number, because otherwise the rows after a hidden control would move up.
                _layout.Controls.Add(control, 0, _layout.RowStyles.Count - 1);
            }

            _layout.AutoSize = false;
            Controls.Add(_layout);

            _points.ClientSizeChanged += (sender, e) => WrapPoints();
            _choices.ClientSizeChanged += (sender, e) => WrapPoints();
            _grid.Toggled += key => Include(key, !_included.Contains(key));
            _accept.Click += (sender, e) => Accept();
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            // No AcceptButton: Enter in a password must neither write nor close the window.
            ApplyLanguage();
            Size = new Size(Math.Max(MinimumSize.Width, Em(60)), Math.Max(MinimumSize.Height, Em(42)));
            ActiveControl = _cancel;
        }

        /// <summary>For the list that was shown last; null unless the user chose "Write".</summary>
        public Confirmation Confirmation { get; private set; }

        internal ChangePlan Plan => _plan;
        internal PlanGrid Grid => _grid;
        internal IReadOnlyDictionary<Decision, CheckBox> Decisions => _decisions;
        internal IEnumerable<CheckBox> Conditions => _conditionBoxes.Select(b => b.Box);
        internal IEnumerable<TextBox> Passwords => _passwords.Select(p => p.Box);
        internal Button AcceptChoice => _accept;
        internal Button CancelChoice => _cancel;
        internal string HeadingText => _heading.Text;
        internal string StepsText => _steps.Text;
        internal string HintText => _hint.Text;

        /// <summary>What needs an explicit choice, by its mark.</summary>
        protected ILookup<ExclusionReason, ItemKey> Marked { get; }

        protected ICollection<ItemKey> Included => _included;
        protected bool IsShowing => _isShowing;
        protected TableLayoutPanel Choices => _choices;
        protected Panel Points => _points;

        /// <summary>The title of the column with the new values.</summary>
        protected abstract string NewValuesText { get; }

        /// <summary>Above the list.</summary>
        protected abstract IEnumerable<string> GetHeading();

        /// <summary>What is done with the present values before writing; null if the derived window tells it by itself.</summary>
        protected abstract string GetCopyText();

        protected virtual bool IsCopyDeclined => false;

        /// <summary>Whether a confirmation would have any effect.</summary>
        protected virtual bool CanAccept => true;

        /// <summary>After the list was made again.</summary>
        protected virtual void ShowChoices()
        {
        }

        /// <summary>The boxes in <see cref="Choices"/> and <see cref="Points"/> of the derived window.</summary>
        protected virtual IEnumerable<CheckBox> Boxes => new CheckBox[0];

        /// <summary>Makes a new list, without asking the device (research R-15).</summary>
        internal void Include(ItemKey key, bool isIncluded) => Include(new[] { key }, isIncluded);

        protected override void ApplyTexts()
        {
            foreach (var decision in _decisions)
                decision.Value.Text = GetText(decision.Key);
            foreach (var (step, label, box) in _passwords)
            {
                label.Text = AppText.Format("Write_Password", step.Ask.Get(AppText.Language));
                box.Width = Em(10);
            }

            _accept.Text = AppText.Get("Write_Accept");
            _needed.Text = AppText.Get("Write_Needed");
            _layout.Padding = new Padding(Em(0.5));
            _accept.Padding = _cancel.Padding = new Padding(Em(0.5), 0, Em(0.5), 0);
            _heading.Margin = _steps.Margin = _needed.Margin = _hint.Margin = new Padding(Em(0.25));
            _points.MaximumSize = new Size(0, Em(22));
            _grid.MinimumSize = new Size(0, Em(9));
            _grid.ApplyLanguage(NewValuesText);
            ShowPlan();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            ForgetPasswords();
            base.OnFormClosed(e);
        }

        protected static TableLayoutPanel CreateColumn()
        {
            var panel = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Dock = DockStyle.Fill, Margin = Padding.Empty };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return panel;
        }

        protected static Label CreateLabel() => new Label { AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false };

        /// <summary>A box that is never ticked in advance.</summary>
        protected static CheckBox AddBox(TableLayoutPanel panel, EventHandler onChanged)
        {
            var box = new WrappingCheckBox();
            box.CheckedChanged += onChanged;
            panel.Controls.Add(box);
            return box;
        }

        protected void AddDecision(Decision decision, TableLayoutPanel panel) => _decisions.Add(decision, AddBox(panel, (sender, e) => UpdateState()));

        /// <summary>A box breaks its text into lines only if it has a largest width.</summary>
        private void WrapPoints()
        {
            foreach (var box in Boxes.Concat(_decisions.Values).Concat(Conditions))
                box.MaximumSize = new Size(Math.Max((box.Parent == _choices ? _choices : _points).ClientSize.Width - box.Margin.Horizontal, 1), 0);
        }

        private string GetText(Decision decision)
        {
            switch (decision)
            {
                case Decision.ModelConfirmed:
                    return AppText.Get("Write_ModelConfirmed");
                case Decision.OtherDeviceAccepted:
                    return AppText.Get("Write_OtherDevice");
                case Decision.IncompleteCopyAccepted:
                    // The other reasons belong to a complete copy, and so do measured values without one.
                    return AppText.Format("Write_IncompleteCopy", GetMissing().Count());
                case Decision.ConverterAccepted:
                    return AppText.Get("Write_Converter");
                default:
                    return AppText.Get("Write_DeclineCopy");
            }
        }

        /// <summary>What the copy should have and does not have.</summary>
        protected IEnumerable<Item> GetMissing() => _plan.Copy.Unread.Where(u => u.Value != UnreadReason.WriteOnly && u.Value != UnreadReason.Secret)
            .Select(u => _plan.Description.Find(u.Key)).Where(i => !i.Flags.HasFlag(ItemFlags.Volatile));

        protected void Include(IReadOnlyCollection<ItemKey> keys, bool isIncluded)
        {
            if (isIncluded)
                _included.UnionWith(keys.Where(_markedKeys.Contains));
            else
                _included.ExceptWith(keys);
            _plan = ChangePlanner.WithIncluded(_plan, _included.ToList());
            ShowPlan();
        }

        private void ShowPlan()
        {
            _isShowing = true;
            _heading.Text = string.Join(Environment.NewLine, GetHeading());
            _grid.Show(_plan, _markedKeys, _included);
            ShowChoices();
            ShowConditions();
            _isShowing = false;
            UpdateState();
            var frame = Size - ClientSize;
            var width = Em(48);
            // Only then, because a scroll bar takes width from the texts.
            WrapPoints();
            _points.AutoScroll = _points.GetPreferredSize(new Size(width - frame.Width - _layout.Padding.Horizontal, 0)).Height > _points.MaximumSize.Height;
            var needed = _layout.GetPreferredSize(new Size(width - frame.Width, 0)).Height + frame.Height;
            MinimumSize = new Size(width, Math.Min(needed, Screen.FromControl(this).WorkingArea.Height));
        }

        /// <summary>One box for each condition; a consent is kept only while it is for the same parameters.</summary>
        private void ShowConditions()
        {
            var accepted = _conditionBoxes.Where(b => b.Box.Checked).ToList();
            foreach (var (box, _, _) in _conditionBoxes)
                box.Dispose();
            _conditionBoxes.Clear();
            foreach (var group in _plan.Writes.Where(w => w.Condition == PlannedCondition.Unknown)
                .GroupBy(w => (w.ConditionText ?? _plan.Description.GetText(w.Item.WriteIf))?.Get(AppText.Language) ?? "?"))
            {
                var keys = group.Select(w => w.Item.Key).ToList();
                var box = AddBox(_conditions, (sender, e) => UpdateState());
                box.Text = AppText.Format("Write_Condition", group.Key, keys.Count);
                _conditionBoxes.Add((box, group.Key, keys));
                box.Checked = accepted.Any(a => a.Keys.SequenceEqual(keys));
            }
        }

        protected void UpdateState()
        {
            if (_isShowing)
                return;
            if (_decisions.TryGetValue(Decision.IncompleteCopyAccepted, out var incomplete))
                incomplete.Enabled = !IsCopyDeclined;
            var steps = new List<string>();
            if (_plan.Copy != null && !IsCopyDeclined && GetCopyText() is string copy)
                steps.Add(copy);
            if (_plan.Unlock.Count > 0)
                steps.Add(AppText.Format("Write_Unlock", string.Join(", ", _plan.Unlock.Select(Describe))));
            if (_plan.Commit.Count > 0)
                steps.Add(AppText.Format("Write_Commit", string.Join(", ", _plan.Commit.Select(Describe))));
            if (_plan.Description.Restore.Restart)
                steps.Add(AppText.Get("Write_Restart"));
            _steps.Text = string.Join(Environment.NewLine, steps);
            _steps.Visible = steps.Count > 0;

            _accept.Enabled = CanAccept && _plan.Blocks.Count == 0 && _plan.Confirm(CreateDecisions()).Missing.Count == 0;
            _needed.Visible = _points.Visible = _plan.NeededDecisions.Count > 0;
            _hint.Text = string.Join(Environment.NewLine, _plan.Blocks.Select(b => DeviceText.Get(b, AppText.Language)));
        }

        private string Describe(WriteStep step)
        {
            var item = step.Item == null ? null : _plan.Description.Find(step.Item.Key);
            var isHidden = step.Ask != null || item?.Flags.HasFlag(ItemFlags.Secret) == true;
            var target = item != null ? item.Key + " " + item.Name.Get(AppText.Language) : step.GetAddress(_plan.Attempt.Interface).ToString();
            return target + " = " + (isHidden ? Core.Workspaces.RowValues.Mask : step.Value.ToString());
        }

        private Decisions CreateDecisions()
        {
            var passwords = _passwords.Select(p => _plan.ReadPassword(p.Step, p.Box.Text)).ToList();
            return new Decisions
            {
                ModelConfirmed = IsTicked(Decision.ModelConfirmed),
                OtherDeviceAccepted = IsTicked(Decision.OtherDeviceAccepted),
                IncompleteCopyAccepted = IsTicked(Decision.IncompleteCopyAccepted),
                ConverterAccepted = IsTicked(Decision.ConverterAccepted),
                CopyDeclined = IsTicked(Decision.CopyDeclined),
                UnknownConditionsAccepted = _conditionBoxes.Where(b => b.Box.Checked).SelectMany(b => b.Keys).ToList(),
                Passwords = passwords.Contains(null) ? new RawValue[0] : passwords.ToArray()
            };

            bool IsTicked(Decision decision) => _decisions.TryGetValue(decision, out var box) && box.Checked;
        }

        private void Accept()
        {
            if (!CanAccept || _plan.Blocks.Count > 0)
                return;
            Confirmation = _plan.Confirm(CreateDecisions()).Confirmation;
            if (Confirmation == null)
                return;
            DialogResult = DialogResult.OK;
            ForgetPasswords();
        }

        private void ForgetPasswords()
        {
            foreach (var (_, _, box) in _passwords)
                box.Clear();
        }
    }
}
