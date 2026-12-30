using System;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Core.Routing;

namespace Configurator.App.Forms
{
    /// <summary>Before the first use of a converter of another manufacturer: what is missing, and that nothing is protected (FR-021a of feature 004).</summary>
    internal sealed class ConverterDialog : QuestionDialog
    {
        private readonly RouteIdentity _identity;
        private readonly Route _route;
        private readonly bool _isRouterExpected;

        /// <param name="route">Where it is.</param>
        /// <param name="isRouterExpected">Somebody may pretend to be the router, which needs a warning of its own.</param>
        public ConverterDialog(RouteIdentity identity, Route route, bool isRouterExpected)
        {
            _identity = identity;
            _route = route;
            _isRouterExpected = isRouterExpected;
            ApplyLanguage();
        }

        protected override string Question => (_isRouterExpected ? AppText.Get("Converter_Expected") + Environment.NewLine + Environment.NewLine : "") +
            string.Join(Environment.NewLine + Environment.NewLine, AppText.Get("Converter_Question") + Environment.NewLine + SourceNames.Describe(_identity, _route),
                AppText.Get("Converter_NotProtected"), AppText.Get("Converter_Missing"));

        protected override string AcceptText => AppText.Get("Converter_Accept");
        protected override string CancelText => AppText.Get("Button_Cancel");

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("Converter_Title");
        }
    }
}
