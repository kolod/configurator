using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.App.Localization;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    /// <summary>
    /// What is missing after loading from the device, with the reasons (FR-024). Without saving the values stay. Measured
    /// values are named only if the reading did not finish, because a version is complete without them.
    /// </summary>
    internal sealed class IncompleteReadingDialog : QuestionDialog
    {
        private readonly SaveOffer _offer;
        private readonly ReadEnd _end;
        private readonly IReadOnlyList<KeyValuePair<Item, UnreadReason?>> _missing;

        public IncompleteReadingDialog(SaveOffer offer, ReadEnd end)
        {
            _offer = offer;
            _end = end;
            _missing = end == ReadEnd.Finished ? offer.Missing : offer.Missing.Concat(offer.MissingMeasured).ToList();
            ApplyLanguage();
        }

        private bool IsComplete => _offer.Missing.Count == 0;

        protected override string Question => (_end == ReadEnd.Finished ? "" : DeviceText.Get(_end, AppText.Language) + Environment.NewLine + Environment.NewLine) +
                                              (IsComplete ? AppText.Format("Incomplete_OnlyMeasured", _missing.Count) : AppText.Format("Incomplete_Question", _missing.Count, _offer.Version.Values.Count));

        protected override string Details => string.Join(Environment.NewLine, _missing.Select(m => AppText.Format("Detail_Line",
            m.Key.Key + " " + m.Key.Name.Get(AppText.Language), m.Value == null ? "?" : DeviceText.Get(m.Value.Value, AppText.Language))));

        protected override string AcceptText => AppText.Get(IsComplete ? "Unsaved_Save" : "Incomplete_Save");
        protected override string CancelText => AppText.Get("Incomplete_DoNotSave");

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("Incomplete_Title");
        }
    }
}
