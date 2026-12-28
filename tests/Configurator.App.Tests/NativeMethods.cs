using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Configurator.App.Tests
{
    internal static class NativeMethods
    {
        public const int LeftButtonDown = 0x201;
        public const int LeftButtonUp = 0x202;

        /// <summary>As Windows does after something was plugged in or out.</summary>
        public static void SendDeviceChange(Control window) => SendMessage(window.Handle, 0x219, new IntPtr(7), IntPtr.Zero);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    }
}
