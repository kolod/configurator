using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    /// <summary>What was written and what not, after every kind of end (FR-035).</summary>
    internal sealed class WriteReportDialog : TextDialog
    {
        private readonly ChangeReport _report;

        public WriteReportDialog(ChangeReport report)
        {
            _report = report;
            ApplyLanguage();
        }

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("Report_Title");
            // With the cause, also when the copy could not be saved, and with the need for a restart.
            Heading = DeviceText.Get(_report, AppText.Language);
            Content = string.Join(Environment.NewLine, GetLines());
        }

        private IEnumerable<string> GetLines()
        {
            var plan = _report.Plan;
            var values = new RowValues(plan.Description) { Language = AppText.Language };
            yield return AppText.Format("Write_Device", SourceNames.Describe(plan));
            if (_report.StoppedAt != null && _report.End != ChangeEnd.DifferencesFound)
                yield return GetName(_report.StoppedAt);
            if (_report.Reconnection != Reconnection.NotNeeded)
                yield return DeviceText.Get(_report.Reconnection, AppText.Language);
            if (_report.Reconnection != Reconnection.NotNeeded && plan.Attempt.Adapter.IsConverter)
                yield return AppText.Get("Converter_Communication");
            if (_report.IsThroughMemory)
                yield return AppText.Get("Report_Converter");
            // A single change has no copy, and nothing else is compared.
            if (plan.Kind == ChangeKind.Restore)
                yield return _report.CopyNumber == null ? AppText.Get("Report_NoCopy") : AppText.Format("Report_Copy", _report.CopyNumber);
            else if (plan.Kind == ChangeKind.Proposal)
                yield return _report.CopyNumber == null ? AppText.Get("Report_NoCopy") : AppText.Format("Report_CopyFile", _report.CopyNumber, _report.Archive.Path);
            if (_report.Unlock != StepsState.NotNeeded)
                yield return AppText.Format("Report_Unlock", DeviceText.Get(_report.Unlock, AppText.Language));
            if (_report.Commit != StepsState.NotNeeded)
                yield return AppText.Format("Report_Commit", DeviceText.Get(_report.Commit, AppText.Language));

            yield return "";
            yield return AppText.Format("Report_Results", _report.Results.Count);
            foreach (var result in _report.Results)
            {
                var write = result.Write;
                var line = AppText.Format("Report_Result", GetName(write.Item), OrUnknown(values.Format(write.Item, write.Present, plan.PresentValues)),
                    values.Format(write.Item, write.New, plan.PlannedValues), DeviceText.Get(result, plan.Attempt.Interface, AppText.Language));
                yield return result.State == WriteState.Different
                    ? line + " " + AppText.Format("Report_Held", values.Format(write.Item, result.ReadBack, plan.PlannedValues))
                    : line;
            }

            if (plan.Kind != ChangeKind.Restore)
                yield break;
            yield return "";
            if (_report.Differences.Count > 0)
            {
                yield return AppText.Format("Report_Differences", _report.Differences.Count);
                foreach (var difference in _report.Differences)
                    yield return AppText.Format("Report_Difference", GetName(difference.Item),
                        difference.UnreadReason == null ? values.Format(difference.Item, difference.Second, plan.PlannedValues) : DeviceText.Get(difference.UnreadReason.Value, AppText.Language),
                        values.Format(difference.Item, difference.First, plan.PlannedValues));
            }
            else
                yield return AppText.Get(_report.IsCompared ? "Report_Compared" : "Report_NotCompared");
        }

        private static string GetName(Item item) => item.Key + " " + item.Name.Get(AppText.Language);

        private static string OrUnknown(string value) => value.Length == 0 ? "?" : value;
    }
}
