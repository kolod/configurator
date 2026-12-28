using System;
using System.Threading;
using System.Windows.Forms;
using Configurator.App.Localization;

namespace Configurator.App.Forms
{
    /// <summary>An error that nobody expected, with a text for the author of the program.</summary>
    internal sealed class ErrorDialog : TextDialog
    {
        private static int _isShown;
        private readonly string _details;

        public ErrorDialog(string details)
        {
            _details = details;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;
            ApplyLanguage();
        }

        /// <summary>Shows the error on any thread. Further errors are not shown until the window is closed.</summary>
        public static void Report(Exception error)
        {
            if (Interlocked.Exchange(ref _isShown, 1) != 0)
                return;
            var details = Describe(error);
            try
            {
                if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
                {
                    Show(details);
                    return;
                }

                // Copying needs such a thread.
                var thread = new Thread(() => Show(details));
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                thread.Join();
            }
            finally
            {
                Interlocked.Exchange(ref _isShown, 0);
            }
        }

        internal static string Describe(Exception error) => string.Join(Environment.NewLine,
            Application.ProductName + " " + Application.ProductVersion, Environment.OSVersion.VersionString, error);

        private static void Show(string details)
        {
            using (var dialog = new ErrorDialog(details))
                dialog.ShowDialog();
        }

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("Error_Title");
            Heading = AppText.Get("Error_Text");
            Content = _details;
        }
    }
}
