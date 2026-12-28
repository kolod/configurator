using System;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Configurator.App.Localization;

namespace Configurator.App.Forms
{
    /// <summary>Version, licence and the notices of the parts by other authors.</summary>
    internal sealed class AboutDialog : TextDialog
    {
        private readonly string _notices = Regex.Replace(EmbeddedLibraries.ReadNotices(), @"\r?\n", Environment.NewLine);

        public AboutDialog() => ApplyLanguage();

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("About_Title");
            Heading = AppText.Format("About_Text", Application.ProductVersion);
            Content = _notices;
        }
    }
}
