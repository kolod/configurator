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

        [DllImport("kernel32.dll")]
        private static extern uint GetConsoleProcessList([Out] uint[] processes, uint count);

        [DllImport("kernel32.dll")]
        private static extern bool FreeConsole();
    }
}
