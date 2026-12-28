using System;
using System.Windows.Forms;
using Configurator.App.Localization;

namespace Configurator.App.Forms
{
    /// <summary>
    /// A window that changes its language while it is open. All sizes follow the font or the content; there are no
    /// fixed positions. A derived constructor ends with <see cref="ApplyLanguage"/>.
    /// </summary>
    internal abstract class LocalizedForm : Form
    {
        protected LocalizedForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            Font = UiFont.Get(AppText.Language);
            AppText.Changed += OnLanguageChanged;
        }

        /// <summary>Sets every text of the window that comes from the tables.</summary>
        protected abstract void ApplyTexts();

        protected void ApplyLanguage()
        {
            SuspendLayout();
            Font = UiFont.Get(AppText.Language);
            ApplyTexts();
            ResumeLayout(true);
        }

        /// <summary>A length in heights of the font.</summary>
        protected int Em(double count) => (int)Math.Round(Font.Height * count);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                AppText.Changed -= OnLanguageChanged;
            base.Dispose(disposing);
        }

        private void OnLanguageChanged(object sender, EventArgs e) => ApplyLanguage();
    }
}
