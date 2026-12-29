using System;
using System.Runtime.CompilerServices;
using System.Text;
using Configurator.App;
using Configurator.App.Localization;

namespace Configurator.Router
{
    internal static class Program
    {
        [STAThread]
        private static int Main()
        {
            EmbeddedLibraries.Register();
            return Run();
        }

        // Not inlined: its types come from the embedded libraries.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Run()
        {
            AppText.SetLanguage(null);
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.WriteLine(AppText.Get("AppName") + " " + typeof(Program).Assembly.GetName().Version.ToString(3));
            return 0;
        }
    }
}
