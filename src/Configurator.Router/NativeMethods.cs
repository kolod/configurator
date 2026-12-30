using System.Runtime.InteropServices;

namespace Configurator.Router
{
    internal static class NativeMethods
    {
        /// <summary>
        /// Gives up a console that Windows made only for this program, so that no empty window stands beside that of the router (research
        /// R-13). The console of a shell stays.
        /// </summary>
        public static void LeaveOwnConsole()
        {
            if (GetConsoleProcessList(new uint[2], 2) == 1)
                FreeConsole();
        }

        public const uint ControlC = 0;
        public const uint ControlBreak = 1;
        public const uint ConsoleClosed = 2;

        /// <returns>False to let Windows end the process.</returns>
        public delegate bool ConsoleHandler(uint reason);

        [DllImport("kernel32.dll")]
        public static extern bool SetConsoleCtrlHandler(ConsoleHandler handler, bool isAdded);

        /// <summary>Unlike the console of .NET it never waits for an output that stands still.</summary>
        [DllImport("kernel32.dll")]
        public static extern bool SetConsoleOutputCP(uint codePage);

        [DllImport("kernel32.dll")]
        private static extern uint GetConsoleProcessList([Out] uint[] processes, uint count);

        [DllImport("kernel32.dll")]
        private static extern bool FreeConsole();
    }
}
