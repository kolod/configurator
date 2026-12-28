using System;
using System.Linq;
using Configurator.App.Localization;
using Configurator.Core.Communication;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    /// <summary>What is missing after loading from the device, with the reasons (FR-024). Without saving the values stay.</summary>
    internal sealed class IncompleteReadingDialog : QuestionDialog
    {
        private readonly SaveOffer _offer;
        private readonly ReadEnd _end;

        public IncompleteReadingDialog(SaveOffer offer, ReadEnd end)
        {
            _offer = offer;
            _end = end;
            ApplyLanguage();
        }

        protected override string Question => (_end == ReadEnd.Finished ? "" : DeviceText.Get(_end, AppText.Language) + Environment.NewLine + Environment.NewLine) +
                                              AppText.Format("Incomplete_Question", _offer.Missing.Count, _offer.Version.Values.Count);

        protected override string Details => string.Join(Environment.NewLine, _offer.Missing.Select(m => AppText.Format("Detail_Line",
            m.Key.Key + " " + m.Key.Name.Get(AppText.Language), m.Value == null ? "?" : DeviceText.Get(m.Value.Value, AppText.Language))));

        protected override string AcceptText => AppText.Get("Incomplete_Save");
        protected override string CancelText => AppText.Get("Incomplete_DoNotSave");

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("Incomplete_Title");
        }
    }
}
