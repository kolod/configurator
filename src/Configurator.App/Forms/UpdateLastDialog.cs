using System;
using System.Linq;
using Configurator.App.Localization;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    /// <summary>Updating deletes the last version; tells what is lost (FR-004, FR-025).</summary>
    internal sealed class UpdateLastDialog : QuestionDialog
    {
        private readonly SaveOffer _offer;
        private readonly bool _includesSecrets;

        public UpdateLastDialog(SaveOffer offer, bool includesSecrets)
        {
            _offer = offer;
            _includesSecrets = includesSecrets;
            ApplyLanguage();
        }

        protected override string Question
        {
            get
            {
                var last = _offer.LastVersion;
                var text = AppText.Format("UpdateLast_Question", last.Number, last.Created.LocalDateTime.ToString("g")) + Environment.NewLine + Environment.NewLine +
                           AppText.Get("UpdateLast_Loss_" + last.Origin);
                var secrets = _offer.GetLostSecrets(_includesSecrets);
                return secrets.Count == 0 ? text : text + Environment.NewLine + Environment.NewLine +
                    AppText.Format("UpdateLast_Secrets", string.Join(", ", secrets.Select(i => i.Key + " " + i.Name.Get(AppText.Language))));
            }
        }

        protected override string AcceptText => AppText.Get("UpdateLast_Accept");
        protected override string CancelText => AppText.Get("Button_Cancel");

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("UpdateLast_Title");
        }
    }
}
