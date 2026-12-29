using System;
using System.Collections.Generic;
using Configurator.App.Localization;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    /// <summary>Values would be lost (FR-006): save them first, lose them, or stay.</summary>
    internal sealed class UnsavedDialog : QuestionDialog
    {
        private readonly PendingLoss _loss;

        public UnsavedDialog(PendingLoss loss)
        {
            _loss = loss;
            ApplyLanguage();
        }

        protected override string Question
        {
            get
            {
                var texts = new List<string>();
                if (_loss.HasFlag(PendingLoss.LoadedValues))
                    texts.Add(AppText.Get("Unsaved_Question"));
                if (_loss.HasFlag(PendingLoss.OfflineEdits))
                    texts.Add(AppText.Get("Unsaved_Edits"));
                return string.Join(Environment.NewLine + Environment.NewLine, texts);
            }
        }

        protected override string AcceptText => AppText.Get("Unsaved_Save");
        protected override string OtherText => AppText.Get("Unsaved_Discard");
        protected override string CancelText => AppText.Get("Button_Cancel");

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("Unsaved_Title");
        }
    }
}
