using System.Threading;

namespace Configurator.Router
{
    /// <summary>
    /// The end of the command line by Ctrl+C, Ctrl+Break and closing the console: the first one lets the present request finish, a second
    /// one ends at once. Lasts until the process ends.
    /// </summary>
    internal static class ConsoleEnd
    {
        private static readonly ManualResetEvent Wanted = new ManualResetEvent(false);

        /// <summary>Windows has only its address.</summary>
        private static readonly NativeMethods.ConsoleHandler Handler = Handle;

        private static uint _codePage;

        /// <param name="codePage">What the console had before; an end at once has to restore it here.</param>
        /// <returns>Set when the user wants the end.</returns>
        public static WaitHandle Register(int codePage)
        {
            _codePage = (uint)codePage;
            NativeMethods.SetConsoleCtrlHandler(Handler, true);
            return Wanted;
        }

        private static bool Handle(uint reason)
        {
            if (reason == NativeMethods.ConsoleClosed)
            {
                Wanted.Set();
                // Windows ends the process as soon as this returns, or after some seconds; until then it can end by itself.
                Thread.Sleep(Timeout.Infinite);
            }

            if (reason != NativeMethods.ControlC && reason != NativeMethods.ControlBreak)
                return false;
            if (Wanted.WaitOne(0))
            {
                NativeMethods.SetConsoleOutputCP(_codePage);
                return false;
            }

            Wanted.Set();
            return true;
        }
    }
}
