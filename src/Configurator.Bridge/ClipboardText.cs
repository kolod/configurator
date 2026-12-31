using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Configurator.Bridge
{
    internal static class ClipboardText
    {
        /// <returns>False if another program keeps the clipboard.</returns>
        public static bool TrySet(string text)
        {
            try
            {
                Clipboard.SetDataObject(text, true, 5, 100);
                return true;
            }
            catch (ExternalException)
            {
                return false;
            }
        }
    }
}
