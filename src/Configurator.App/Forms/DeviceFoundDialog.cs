using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.App.Localization;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;

namespace Configurator.App.Forms
{
    /// <summary>What does not fit, or is not known, between the device, its description and the file (FR-018).</summary>
    internal sealed class DeviceFoundDialog : TextDialog
    {
        private static readonly Dictionary<ComparisonOperator, string> Signs = new Dictionary<ComparisonOperator, string>
        {
            [ComparisonOperator.Equals] = "", [ComparisonOperator.In] = "", [ComparisonOperator.NotEquals] = "≠ ", [ComparisonOperator.Less] = "< ",
            [ComparisonOperator.LessOrEqual] = "≤ ", [ComparisonOperator.Greater] = "> ", [ComparisonOperator.GreaterOrEqual] = "≥ "
        };

        private readonly DeviceDescription _description;
        private readonly IdentityResult _result;

        public DeviceFoundDialog(DeviceDescription description, IdentityResult result)
        {
            _description = description;
            _result = result;
            ApplyLanguage();
        }

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("DeviceFound_Title");
            Heading = AppText.Get(_result.State == IdentityState.Mismatch ? "DeviceFound_Mismatch" : "DeviceFound_Unknown");
            // What differs is the most important.
            var checks = new[] { IdentityState.Mismatch, IdentityState.Unknown, IdentityState.Match }
                .SelectMany(s => _result.Checks.Where(c => c.State == s)).Select(Describe).ToList();
            Content = checks.Count == 0 ? AppText.Get("DeviceFound_NoChecks") : string.Join(Environment.NewLine + Environment.NewLine, checks);
        }

        private string Describe(IdentityCheck check)
        {
            var name = AppText.Get(check.Property);
            var expected = check.Expected;
            if (check.Rule != null)
            {
                var item = _description.Find(check.Rule.Item.Key);
                name = item.Key + " " + item.Name.Get(AppText.Language);
                expected = Signs[check.Rule.Operator] + string.Join(", ", check.Rule.Constants.Select(c => c.Text));
            }

            return AppText.Format("DeviceFound_Check", name, AppText.Get(check.State), expected, check.Actual ?? "?").Replace("\n", Environment.NewLine);
        }
    }
}
