using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Bridging;
using Configurator.Router;

namespace Configurator.Bridge.Tests
{
    /// <summary>
    /// The tests are also a program: the command line of the bridge only for this computer, in a process whose console can be closed, the one
    /// that presses the keys, and an MCP server for a real agent.
    /// </summary>
    internal static class TestProgram
    {
        public const string Send = "send";

        /// <summary>Calls the bridge at a port, or at an address and a port, with the key in the first line of a file.</summary>
        public const string Serve = "mcp-server";

        /// <summary>A variable with the port for the search of a simulated internet router; without it there is none.</summary>
        public const string RouterVariable = "CONFIGURATOR_TEST_ROUTER";

        private static readonly ConsoleHandler Ignore = reason => true;

        private delegate bool ConsoleHandler(uint reason);

        /// <param name="arguments">
        /// "send", a process and an event; "mcp-server", a port or "address:port", and a file with the key; or "run", a folder and the arguments of the bridge.
        /// </param>
        private static int Main(string[] arguments)
        {
            if (arguments[0] == Send)
                return SendEvent(uint.Parse(arguments[1], CultureInfo.InvariantCulture), uint.Parse(arguments[2], CultureInfo.InvariantCulture));
            if (arguments[0] == Serve)
            {
                RouterKey.TryParse(File.ReadLines(arguments[2]).First(), out var key);
                var parts = arguments[1].Split(':');
                McpServer.Run(parts.Length > 1 ? IPAddress.Parse(parts[0]) : null, int.Parse(parts.Last(), CultureInfo.InvariantCulture), key, l => Console.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff ", CultureInfo.InvariantCulture) + l));
            }

            // Whoever runs the tests may have switched it off for all that it starts.
            SetConsoleCtrlHandler(null, false);
            return Program.RunInConsole(arguments.Skip(2).ToArray(), Path.Combine(arguments[1], BridgeSettings.FileName), CreateHost);
        }

        private static BridgeHost CreateHost(BridgeSettings settings) =>
            int.TryParse(Environment.GetEnvironmentVariable(RouterVariable), NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                ? LocalBridge.CreateHost(settings, port) : LocalBridge.CreateHost(settings);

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
