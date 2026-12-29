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
        private const int DeviceChangeMessage = 0x219; // WM_DEVICECHANGE
        private const int DeviceChangeDelayMs = 300;

        /// <summary>Windows sends several messages for one adapter, and the first ones before its port can be used.</summary>
        private readonly Timer _deviceTimer = new Timer { Interval = DeviceChangeDelayMs };

        protected LocalizedForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            Font = UiFont.Get(AppText.Language);
            AppText.Changed += OnLanguageChanged;
            _deviceTimer.Tick += (sender, e) =>
            {
                _deviceTimer.Stop();
                DevicesChanged?.Invoke(this, EventArgs.Empty);
            };
        }

        /// <summary>Something was plugged in or out, a moment ago.</summary>
        protected event EventHandler DevicesChanged;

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
            {
                AppText.Changed -= OnLanguageChanged;
                _deviceTimer.Dispose();
            }

            base.Dispose(disposing);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != DeviceChangeMessage || DevicesChanged == null)
                return;
            _deviceTimer.Stop();
            _deviceTimer.Start();
        }

        private void OnLanguageChanged(object sender, EventArgs e) => ApplyLanguage();
    }
}
