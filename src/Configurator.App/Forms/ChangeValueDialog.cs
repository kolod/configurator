using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    /// <summary>
    /// One value that is going to be written into the device (FR-037). What the program does not know has to be
    /// confirmed by the user; nothing is ticked in advance.
    /// </summary>
    internal sealed class ChangeValueDialog : QuestionDialog
    {
        private readonly ChangePlan _plan;
        private readonly PlannedWrite _write;
        private readonly Dictionary<Decision, CheckBox> _decisions = new Dictionary<Decision, CheckBox>();

        /// <param name="plan">With exactly one write and without blocks.</param>
        public ChangeValueDialog(ChangePlan plan)
        {
            _plan = plan;
            _write = plan.Writes.Single();
            foreach (var decision in plan.NeededDecisions.Where(d => d == Decision.ModelConfirmed || d == Decision.UnknownConditionsAccepted || d == Decision.ConverterAccepted))
            {
                var box = new WrappingCheckBox();
                box.CheckedChanged += (sender, e) => UpdateState();
                _decisions.Add(decision, box);
                Points.Controls.Add(box);
            }

            Accept.Click += (sender, e) => Confirmation = _plan.Confirm(CreateDecisions()).Confirmation;
            ApplyLanguage();
        }

        /// <summary>Null unless the user chose "Write".</summary>
        public Confirmation Confirmation { get; private set; }

        internal IReadOnlyDictionary<Decision, CheckBox> Decisions => _decisions;

        protected override string Question
        {
            get
            {
                var values = new RowValues(_plan.Description) { Language = AppText.Language };
                var present = values.Format(_write.Item, _write.Present, _plan.PresentValues);
                var lines = new List<string>
                {
                    AppText.Format("Write_Device", SourceNames.Describe(_plan)),
                    "",
                    _write.Item.Key + " " + _write.Item.Name.Get(AppText.Language),
                    AppText.Format("Change_Value", present.Length == 0 ? "?" : present, values.Format(_write.Item, _write.New, _plan.PlannedValues))
                };
                var remarks = new List<string>();
                if (_write.Item.Flags.HasFlag(ItemFlags.Dangerous))
                    remarks.Add(AppText.Get("Mark_Dangerous"));
                remarks.AddRange(new[] { ItemFlags.Communication, ItemFlags.DeviceSpecific }.Where(f => _write.Item.Flags.HasFlag(f)).Select(f => AppText.Get(f)));
                if (_plan.Attempt.Adapter.IsConverter && _write.Item.Flags.HasFlag(ItemFlags.Communication))
                    remarks.Add(AppText.Get("Converter_Communication"));
                if (SourceNames.DescribeDoubt(_plan.Description) is string doubt)
                    remarks.Add(doubt);
                if (remarks.Count > 0)
                    lines.Add("");
                return string.Join(Environment.NewLine, lines.Concat(remarks));
            }
        }

        protected override string AcceptText => AppText.Get("Write_Accept");
        protected override string CancelText => AppText.Get("Button_Cancel");

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("Change_Title");
            foreach (var decision in _decisions)
            {
                decision.Value.MaximumSize = new Size(Em(32), 0);
                decision.Value.Text = decision.Key == Decision.ModelConfirmed
                    ? AppText.Get("Write_ModelConfirmed")
                    : decision.Key == Decision.ConverterAccepted ? AppText.Get("Write_Converter")
                    : AppText.Format("Change_Condition", (_write.ConditionText ?? _plan.Description.GetText(_write.Item.WriteIf))?.Get(AppText.Language) ?? "?");
            }

            UpdateState();
        }

        private void UpdateState() => Accept.Enabled = _plan.Blocks.Count == 0 && _plan.Confirm(CreateDecisions()).Missing.Count == 0;

        private Decisions CreateDecisions() => new Decisions
        {
            ModelConfirmed = IsTicked(Decision.ModelConfirmed),
            ConverterAccepted = IsTicked(Decision.ConverterAccepted),
            UnknownConditionsAccepted = IsTicked(Decision.UnknownConditionsAccepted) ? new[] { _write.Item.Key } : new ItemKey[0]
        };

        private bool IsTicked(Decision decision) => _decisions.TryGetValue(decision, out var box) && box.Checked;
    }
}
