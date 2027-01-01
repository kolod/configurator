using System;
using System.Runtime.InteropServices;

namespace Configurator.App
{
    internal static class NativeMethods
    {
        /// <summary>Turns the button of the window in the taskbar to the colour that asks for attention. The window does not come to the front.</summary>
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool FlashWindow(IntPtr window, [MarshalAs(UnmanagedType.Bool)] bool inverts);
    }
}
