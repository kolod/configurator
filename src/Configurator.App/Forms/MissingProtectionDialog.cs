using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Core.Descriptions;

namespace Configurator.App.Forms
{
    /// <summary>After opening a file whose description comes from an agent: what the known descriptions of the same device protect, and this one not (FR-036d).</summary>
    internal sealed class MissingProtectionDialog : TextDialog
    {
        private readonly string _file;
        private readonly IReadOnlyList<ProtectionLoss> _losses;

        public MissingProtectionDialog(string file, IReadOnlyList<ProtectionLoss> losses)
        {
            (_file, _losses) = (file, losses);
            ApplyLanguage();
        }

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("Protection_Title");
            Heading = AppText.Format("Protection_Heading", _file);
            Content = string.Join(Environment.NewLine, _losses.Select(l => AppText.Format("Protection_Line",
                AgentText.ToLine(l.Key == null ? AppText.Get("Protection_Device") : l.Key + " " + l.Name?.Get(AppText.Language)), AppText.Get(l.Part), AgentText.ToLine(l.Before), AgentText.ToLine(l.After))));
        }
    }
}
