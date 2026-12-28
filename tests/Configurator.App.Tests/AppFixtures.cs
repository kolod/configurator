using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.Core.Workspaces;

namespace Configurator.App.Tests
{
    /// <summary>Answers instead of the user and keeps what was shown.</summary>
    internal sealed class TestDialogs : IDialogs
    {
        public string FileToOpen { get; set; }
        public string AskedFolder { get; private set; }
        public List<string> Messages { get; } = new List<string>();
        public List<(OpenResult Result, string KeptFile)> Problems { get; } = new List<(OpenResult, string)>();

        public string ChooseFile(IWin32Window owner, string folder)
        {
            AskedFolder = folder;
            return FileToOpen;
        }

        public void ShowMessage(IWin32Window owner, string text) => Messages.Add(text);
        public void ShowProblems(IWin32Window owner, OpenResult result, string keptFile) => Problems.Add((result, keptFile));
        public void ShowAbout(IWin32Window owner) => Messages.Add("About");
    }

    internal static class AppFixtures
    {
        /// <summary>The main window outside the screen, in English.</summary>
        public static MainForm CreateMain(string folder, IDialogs dialogs = null, string startFile = null)
        {
            AppText.SetLanguage("en");
            return Place(new MainForm(ProgramSettings.Load(Path.Combine(folder, ProgramSettings.FileName)), dialogs ?? new TestDialogs(), startFile));
        }

        public static T Place<T>(T form) where T : Form
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-10000, -10000);
            form.ShowInTaskbar = false;
            return form;
        }
    }
}
