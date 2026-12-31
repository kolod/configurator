using System;
using System.Linq;
using Configurator.App.Localization;
using Configurator.Core.Agents;

namespace Configurator.App.Forms
{
    /// <summary>The end of the log of the agents. The whole file is for other programs.</summary>
    internal sealed class AgentLogDialog : TextDialog
    {
        /// <summary>In bytes; enough for hundreds of requests, and it can still be shown at once.</summary>
        private const int MaxShown = 256 * 1024;

        private readonly string _path;
        private readonly string _content;

        public AgentLogDialog(string path)
        {
            _path = path;
            var lines = AgentLog.ReadLast(path, MaxShown);
            _content = lines == null ? null : string.Join(Environment.NewLine, lines.Reverse());
            ApplyLanguage();
        }

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("AgentLog_Title");
            Heading = AppText.Format(_content == null ? "AgentLog_Failed" : "AgentLog_Text", _path);
            Content = _content ?? "";
        }
    }
}
