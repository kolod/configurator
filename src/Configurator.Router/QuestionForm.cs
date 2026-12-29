using Configurator.App.Forms;
using Configurator.App.Localization;

namespace Configurator.Router
{
    /// <summary>The questions of the router; "Cancel" is preselected.</summary>
    internal sealed class QuestionForm : QuestionDialog
    {
        private readonly string _question;
        private readonly string _accept;
        private readonly object[] _arguments;

        /// <param name="question">The name of a text.</param>
        /// <param name="accept">The name of the text that says what will be done.</param>
        public QuestionForm(string question, string accept, params object[] arguments)
        {
            (_question, _accept, _arguments) = (question, accept, arguments);
            ApplyLanguage();
        }

        protected override string Question => AppText.Format(_question, _arguments);
        protected override string AcceptText => AppText.Get(_accept);
        protected override string CancelText => AppText.Get("Button_Cancel");

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("AppName");
        }
    }
}
