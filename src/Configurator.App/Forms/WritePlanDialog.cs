using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Core.Communication;

namespace Configurator.App.Forms
{
    /// <summary>The list before a version is loaded into the device (FR-032, FR-033).</summary>
    internal sealed class WritePlanDialog : PlanDialog
    {
        /// <summary>The text for including all parameters of one kind.</summary>
        private static readonly Dictionary<ExclusionReason, string> KindTexts = new Dictionary<ExclusionReason, string>
        {
            [ExclusionReason.Dangerous] = "Write_IncludeDangerous",
            [ExclusionReason.Communication] = "Write_IncludeCommunication",
            [ExclusionReason.DeviceSpecific] = "Write_IncludeDeviceSpecific"
        };

        private readonly Dictionary<ExclusionReason, CheckBox> _kinds = new Dictionary<ExclusionReason, CheckBox>();

        /// <param name="plan">Without any marked parameter.</param>
        public WritePlanDialog(ChangePlan plan)
            : base(plan)
        {
            foreach (var kind in KindTexts.Keys.Where(Marked.Contains))
                _kinds.Add(kind, AddBox(Choices, (sender, e) => IncludeKind(kind)));
            if (plan.Copy != null)
                AddDecision(Decision.CopyDeclined, Choices);
            CancelButton = CancelChoice;
            Arrange(new Control[0], new Control[0], null);
        }

        internal IReadOnlyDictionary<ExclusionReason, CheckBox> Kinds => _kinds;

        protected override string NewValuesText => AppText.Format("Header_Version", Plan.Version.Number);
        protected override bool IsCopyDeclined => Decisions.TryGetValue(Decision.CopyDeclined, out var decline) && decline.Checked;
        protected override IEnumerable<CheckBox> Boxes => _kinds.Values;

        protected override void ApplyTexts()
        {
            Text = AppText.Get("Write_Title");
            foreach (var kind in _kinds)
                kind.Value.Text = AppText.Format(KindTexts[kind.Key], Marked[kind.Key].Count());
            CancelChoice.Text = AppText.Get("Button_Cancel");
            base.ApplyTexts();
        }

        protected override IEnumerable<string> GetHeading() => new[]
        {
            AppText.Format("Write_Device", SourceNames.Describe(Plan)), AppText.Format("Write_Version", SourceNames.Describe(Plan.Version)),
            AppText.Format("Write_Equal", Plan.EqualCount), SourceNames.DescribeDoubt(Plan.Description)
        }.Where(l => l != null);

        protected override string GetCopyText() => AppText.Get("Write_CopyFirst");

        protected override void ShowChoices()
        {
            foreach (var kind in _kinds)
                kind.Value.Checked = Marked[kind.Key].All(Included.Contains);
        }

        private void IncludeKind(ExclusionReason kind)
        {
            if (!IsShowing)
                Include(Marked[kind].ToList(), _kinds[kind].Checked);
        }
    }
}
