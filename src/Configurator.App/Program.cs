using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Archives;
using Configurator.Core.Workspaces;

namespace Configurator.App
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] arguments)
        {
            EmbeddedLibraries.Register();
            Run(arguments);
        }

        // Not inlined: its types come from the embedded libraries.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Run(string[] arguments)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (sender, e) => ErrorDialog.Report(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (sender, e) => ErrorDialog.Report((Exception)e.ExceptionObject);

            var settings = ProgramSettings.Load(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ProgramSettings.FileName));
            AppText.SetLanguage(settings.Language);
            if (!TryGetFile(arguments, out var file))
            {
                new Dialogs().ShowMessage(null, AppText.Format("Usage", Path.GetFileName(Application.ExecutablePath), ParameterArchive.FileExtension));
                return;
            }

            using (var form = new MainForm(settings, new Dialogs(), file))
                Application.Run(form);
        }

        /// <summary>One file or nothing; there are no options.</summary>
        internal static bool TryGetFile(string[] arguments, out string file)
        {
            file = arguments.FirstOrDefault();
            return arguments.Length == 0 || arguments.Length == 1 && file.Length > 0 && file[0] != '-' && file[0] != '/';
        }
    }
}
