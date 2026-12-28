using System.IO;
using System.Windows.Forms;
using Configurator.App.Localization;
using Configurator.Core.Archives;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    /// <summary>The questions and messages of the main window; tests give the answers themselves.</summary>
    internal interface IDialogs
    {
        /// <summary>The path of the file to open, or null.</summary>
        string ChooseFile(IWin32Window owner, string folder);

        void ShowMessage(IWin32Window owner, string text);

        /// <param name="keptFile">The name of the file that is still open after a failure, or null.</param>
        void ShowProblems(IWin32Window owner, OpenResult result, string keptFile);

        void ShowAbout(IWin32Window owner);
    }

    internal sealed class Dialogs : IDialogs
    {
        public string ChooseFile(IWin32Window owner, string folder)
        {
            using (var dialog = new OpenFileDialog())
            {
                const string pattern = "*" + ParameterArchive.FileExtension;
                dialog.Filter = AppText.Get("FileType_Parameters") + $" ({pattern})|{pattern}|" + AppText.Get("FileType_All") + " (*.*)|*.*";
                dialog.InitialDirectory = Directory.Exists(folder) ? folder : "";
                return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
            }
        }

        public void ShowMessage(IWin32Window owner, string text) =>
            MessageBox.Show(owner, text, AppText.Get("AppName"), MessageBoxButtons.OK, MessageBoxIcon.Information);

        public void ShowProblems(IWin32Window owner, OpenResult result, string keptFile)
        {
            using (var dialog = new ProblemsDialog(result, keptFile))
                dialog.ShowDialog(owner);
        }

        public void ShowAbout(IWin32Window owner)
        {
            using (var dialog = new AboutDialog())
                dialog.ShowDialog(owner);
        }
    }
}
