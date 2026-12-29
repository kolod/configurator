using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Routing;

namespace Configurator.Router.Tests
{
    /// <summary>
    /// The tests are also a program: the command line of the router with simulated lines and only for this computer, in a process whose
    /// console can be closed, and the one that presses the keys.
    /// </summary>
    internal static class TestProgram
    {
        public const string Send = "send";
        public const string WithoutConsole = "without-console";

        /// <summary>The router never comes to an end by itself.</summary>
        public const string Hanging = "hanging";

        /// <summary>Starts a program in the same console and gives back the code page that is there afterwards.</summary>
        public const string CodePage = "code-page";

        private static readonly ConsoleHandler Ignore = reason => true;

        private delegate bool ConsoleHandler(uint reason);

        /// <param name="arguments">Either "send", a process and an event, or a kind of run, a folder and the arguments of the router.</param>
        private static int Main(string[] arguments)
        {
            if (arguments[0] == Send)
                return SendEvent(uint.Parse(arguments[1], CultureInfo.InvariantCulture), uint.Parse(arguments[2], CultureInfo.InvariantCulture));
            if (arguments[0] == CodePage)
                return GetCodePageAfter(arguments[2]);
            if (arguments[0] == WithoutConsole)
                FreeConsole();
            // Whoever runs the tests may have switched it off for all that it starts.
            SetConsoleCtrlHandler(null, false);
            return RunRouter(arguments[0], arguments[1], arguments.Skip(2).ToArray());
        }

        private static int RunRouter(string kind, string folder, string[] arguments)
        {
            var lines = new SimulatedLines();
            lines.Add("COM5");
            using (var router = new LocalRouter(lines))
            {
                return Program.RunInConsole(arguments, Path.Combine(folder, RouterSettings.FileName), () => lines.Adapters, settings =>
                {
                    var host = router.Create(settings);
                    host.Changed += (sender, e) =>
                    {
                        File.AppendAllText(Path.Combine(folder, "states.txt"), host.Status.State + "\r\n");
                        if (kind == Hanging && host.Status.State == RouterState.Stopped)
                            Thread.Sleep(Timeout.Infinite);
                    };
                    return host;
                });
            }
        }

        private static int GetCodePageAfter(string program)
        {
            NativeMethods.SetConsoleOutputCP(437);
            using (var process = Process.Start(new ProcessStartInfo(program, "--help") { UseShellExecute = false }))
                process.WaitForExit();
            return (int)GetConsoleOutputCP();
        }

        private static int SendEvent(uint process, uint reason)
        {
            FreeConsole();
            if (!AttachConsole(process))
                return 1;
            if (reason == NativeMethods.ConsoleClosed)
                return PostMessage(GetConsoleWindow(), 0x10, IntPtr.Zero, IntPtr.Zero) ? 0 : 2;
            SetConsoleCtrlHandler(Ignore, true);
            var isSent = GenerateConsoleCtrlEvent(reason, 0);
            // It comes here too.
            Thread.Sleep(200);
            return isSent ? 0 : 3;
        }

        [DllImport("kernel32.dll")]
        private static extern uint GetConsoleOutputCP();

        [DllImport("kernel32.dll")]
        private static extern bool FreeConsole();

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(uint process);

        [DllImport("kernel32.dll")]
        private static extern bool SetConsoleCtrlHandler(ConsoleHandler handler, bool isAdded);

        [DllImport("kernel32.dll")]
        private static extern bool GenerateConsoleCtrlEvent(uint reason, uint group);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetConsoleWindow();

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    }
}
