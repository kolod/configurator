using System;
using System.Linq;
using Configurator.App.Localization;
using Configurator.Core.Problems;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    /// <summary>Everything that is wrong with a file, with positions, or why it cannot be accessed.</summary>
    internal sealed class ProblemsDialog : TextDialog
    {
        private readonly OpenResult _result;
        private readonly string _keptFile;

        /// <param name="keptFile">The name of the file that is still open after a failure, or null.</param>
        public ProblemsDialog(OpenResult result, string keptFile)
        {
            _result = result;
            _keptFile = keptFile;
            ApplyLanguage();
        }

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("Problems_Title");
            // Not by the class Path, because the text may be no path at all.
            var name = _result.Path.TrimEnd('\\', '/').Split('\\', '/').Last();
            Heading = AppText.Format(_result.Succeeded ? "Problems_Opened" : "Problems_NotOpened", name) +
                      (_result.Succeeded || _keptFile == null ? "" : Environment.NewLine + AppText.Format("Problems_Kept", _keptFile));
            Content = _result.Error?.Message ??
                      string.Join(Environment.NewLine, _result.Problems.Select(p => ProblemText.Format(p, AppText.Language)));
        }
    }
}
