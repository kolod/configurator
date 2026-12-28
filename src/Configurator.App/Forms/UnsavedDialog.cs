using Configurator.App.Localization;

namespace Configurator.App.Forms
{
    /// <summary>Values would be lost (FR-006): save them first, lose them, or stay.</summary>
    internal sealed class UnsavedDialog : QuestionDialog
    {
        public UnsavedDialog() => ApplyLanguage();

        protected override string Question => AppText.Get("Unsaved_Question");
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
