using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using Configurator.App;
using Configurator.App.Localization;
using Configurator.Core.Communication.Ports;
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
            AppText.SetLanguage(null);
            var encoding = Console.OutputEncoding;
            SetEncoding(new UTF8Encoding(false));
            using (var end = new ManualResetEvent(false))
            {
                // A second time ends at once.
                ConsoleCancelEventHandler handler = (sender, e) => e.Cancel = !end.WaitOne(0) && end.Set();
                Console.CancelKeyPress += handler;
                try
                {
                    return new CommandLine(Console.Out, Console.Error, SerialAdapters.GetPresent, s => new RouterHost(s)).Run(arguments, end);
                }
                finally
                {
                    Console.CancelKeyPress -= handler;
                    SetEncoding(encoding);
                }
            }
        }

        private static void SetEncoding(Encoding encoding)
        {
            try
            {
                Console.OutputEncoding = encoding;
            }
            catch (IOException)
            {
                // Started without a console; nobody reads the output.
            }
        }
    }
}
