using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using Configurator.App.Localization;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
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

        /// <summary>The device to connect without a file, or null.</summary>
        DescriptionEntry ChooseDescription(IWin32Window owner, IReadOnlyList<DescriptionEntry> entries);

        /// <summary>How to connect, or null.</summary>
        ConnectionRequest AskConnection(IWin32Window owner, ConnectionProposal proposal, Func<IReadOnlyList<AdapterInfo>> getAdapters);

        /// <summary>What differs or is not known about the connected device.</summary>
        void ShowDevice(IWin32Window owner, DeviceDescription description, IdentityResult result);

        /// <summary>Whether to disconnect, because the file has another description.</summary>
        bool AskOtherDescription(IWin32Window owner, string file);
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

        public DescriptionEntry ChooseDescription(IWin32Window owner, IReadOnlyList<DescriptionEntry> entries)
        {
            using (var dialog = new ChooseDescriptionDialog(entries, ChooseDescriptionFile))
                return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Chosen : null;
        }

        public ConnectionRequest AskConnection(IWin32Window owner, ConnectionProposal proposal, Func<IReadOnlyList<AdapterInfo>> getAdapters)
        {
            using (var dialog = new ConnectionDialog(proposal, getAdapters))
                return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Request : null;
        }

        public void ShowDevice(IWin32Window owner, DeviceDescription description, IdentityResult result)
        {
            using (var dialog = new DeviceFoundDialog(description, result))
                dialog.ShowDialog(owner);
        }

        public bool AskOtherDescription(IWin32Window owner, string file)
        {
            using (var dialog = new OtherDescriptionDialog(file))
                return dialog.ShowDialog(owner) == DialogResult.OK;
        }

        private static string ChooseDescriptionFile(IWin32Window owner)
        {
            using (var dialog = new OpenFileDialog())
            {
                const string pattern = "*" + DescriptionCatalog.FileExtension;
                dialog.Filter = AppText.Get("FileType_Descriptions") + $" ({pattern})|{pattern}|" + AppText.Get("FileType_All") + " (*.*)|*.*";
                return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
            }
        }
    }
}
