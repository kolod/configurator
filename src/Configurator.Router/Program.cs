using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Forms;
using Configurator.App;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;

namespace Configurator.Router
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] arguments)
        {
            EmbeddedLibraries.Register();
            return Run(arguments);
        }

        // Not inlined: its types come from the embedded libraries.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Run(string[] arguments)
        {
            if (arguments.Length == 0)
            {
                ShowWindow();
                return CommandLine.Success;
            }

            return RunInConsole(arguments, SettingsPath, SerialAdapters.GetPresent, s => new RouterHost(s));
        }

        private static string SettingsPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, RouterSettings.FileName);

        /// <summary>The tests call it in a process of their own, with simulated lines.</summary>
        internal static int RunInConsole(string[] arguments, string settingsPath, Func<IReadOnlyList<AdapterInfo>> getAdapters, Func<RouterSettings, RouterHost> create)
        {
            AppText.SetLanguage(null);
            var encoding = Console.OutputEncoding;
            var utf8 = new UTF8Encoding(false);
            SetEncoding(utf8);
            var end = ConsoleEnd.Register(encoding.CodePage);
            try
            {
                return new CommandLine(GetWriter(Console.Out, Console.IsOutputRedirected, Console.OpenStandardOutput, utf8),
                    GetWriter(Console.Error, Console.IsErrorRedirected, Console.OpenStandardError, utf8), settingsPath, getAdapters, create).Run(arguments, end);
            }
            finally
            {
                SetEncoding(encoding);
            }
        }

        /// <summary>A script can take the output although there is no console whose encoding could be set.</summary>
        private static TextWriter GetWriter(TextWriter console, bool isRedirected, Func<Stream> open, Encoding encoding) =>
            isRedirected ? TextWriter.Synchronized(new StreamWriter(open(), encoding) { AutoFlush = true }) : console;

        private static void ShowWindow()
        {
            NativeMethods.LeaveOwnConsole();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (sender, e) => ErrorDialog.Report(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (sender, e) => ErrorDialog.Report((Exception)e.ExceptionObject);

            var settings = RouterSettings.Load(SettingsPath);
            settings.Version = CommandLine.GetVersion();
            AppText.SetLanguage(settings.Language);
            using (var form = new RouterForm(settings, SerialAdapters.GetPresent, RouterHost.GetReachableAddresses, s => new RouterHost(s)))
                Application.Run(form);
        }

        private static void SetEncoding(Encoding encoding)
        {
            try
            {
                Console.OutputEncoding = encoding;
            }
            catch (IOException)
            {
                // Started without a console.
            }
        }
    }
}
