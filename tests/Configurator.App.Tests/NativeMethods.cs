using System;
using System.Runtime.InteropServices;

namespace Configurator.App.Tests
{
    internal static class NativeMethods
    {
        public const int LeftButtonDown = 0x201;
        public const int LeftButtonUp = 0x202;

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    }
}
