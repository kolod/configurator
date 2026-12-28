using Configurator.App.Localization;

namespace Configurator.App.Forms
{
    /// <summary>The file does not fit the connected device (FR-021).</summary>
    internal sealed class OtherDescriptionDialog : QuestionDialog
    {
        private readonly string _file;

        public OtherDescriptionDialog(string file)
        {
            _file = file;
            ApplyLanguage();
        }

        protected override string Question => AppText.Format("OtherDescription_Question", _file);
        protected override string AcceptText => AppText.Get("OtherDescription_Accept");
        protected override string CancelText => AppText.Get("Button_Cancel");

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("OtherDescription_Title");
        }
    }
}
