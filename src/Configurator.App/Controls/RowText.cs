using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.App.Localization;
using Configurator.Core.Descriptions;
using Configurator.Core.Workspaces;

namespace Configurator.App.Controls
{
    /// <summary>
    /// Signs and explanations of a row. A value that is not a normal one always has a sign or a text of its own;
    /// colour is never the only difference (FR-009). The signs are in the fonts of every Windows since 7.
    /// </summary>
    internal static class RowText
    {
        /// <summary>What stands in the column of the values.</summary>
        public static string GetValue(Row row, RowValue value)
        {
            var signs = new List<string>();
            if (value.Marks.HasFlag(RowMarks.Edited))
                signs.Add("*");
            if (row.IsHidden && row.Key != null)
                signs.Add("◊");
            if (value.State == RowState.Old)
                signs.Add("◄");
            if (value.Marks.HasFlag(RowMarks.Invalid))
                signs.Add("!");
            if (value.Marks.HasFlag(RowMarks.Written))
                signs.Add("√");
            if (value.Marks.HasFlag(RowMarks.NotWritten))
                signs.Add("×");
            if (IsRaw(value))
                signs.Add("?");
            if (value.State == RowState.NotRead || value.State == RowState.Unread)
                signs.Add("–");
            if (value.Text.Length > 0)
                signs.Add(ToOneLine(value.Text));
            return string.Join(" ", signs);
        }

        /// <summary>The value of the second source, with a sign if it differs.</summary>
        public static string GetSecond(Row row, RowValue value)
        {
            if (value.Second == null)
                return row.Key == null && row.Differences > 0 && !row.IsOpen ? AppText.Format("Row_Differences", row.Differences) : "";
            var differs = value.Result == RowResult.Different || value.Result == RowResult.OnlyFirst || value.Result == RowResult.OnlySecond;
            return (differs ? "≠ " : "") + GetValue(row, value.Second);
        }

        public static string ExplainSecond(Row row, RowValue value) => value.Second == null
            ? ""
            : string.Join(Environment.NewLine, new[] { value.Result == RowResult.None ? "" : AppText.Get(value.Result), Explain(row, value.Second) }.Where(l => l.Length > 0));

        /// <summary>What the signs mean, one line for each; empty for a normal value.</summary>
        public static string Explain(Row row, RowValue value)
        {
            var lines = new List<string>();
            if (value.Outcome != null)
                lines.Add(value.Outcome);
            if (value.Marks.HasFlag(RowMarks.Invalid))
                lines.Add(AppText.Get("Mark_Invalid"));
            if (IsRaw(value))
                lines.Add(AppText.Get(RowState.RawOnly));
            if (value.State != RowState.Normal && value.State != RowState.NoValue && value.State != RowState.RawOnly)
                lines.Add(AppText.Get(value.State));
            if (value.Reason != null)
                lines.Add(value.Reason);
            if (value.IsNotDefault)
                lines.Add(AppText.Get("Mark_NotDefault"));
            if (value.FileValue != null)
                lines.Add(AppText.Format("Mark_DiffersFromFile", (GetValue(row, value.FileValue) + " " + value.FileValue.Unit).Trim()));
            if (row.Kind == RowKind.Unknown && row.Key != null)
                lines.Add(AppText.Get("Row_UnknownItem"));
            if (row.IsHidden)
                lines.Add(AppText.Get("Row_Hidden"));
            if (value.Marks.HasFlag(RowMarks.Edited))
                lines.Add(AppText.Get("Mark_Edited"));
            return string.Join(Environment.NewLine, lines);
        }

        private static bool IsRaw(RowValue value) => value.State == RowState.RawOnly || value.Reason != null && !value.Marks.HasFlag(RowMarks.Invalid);

        public static string GetName(Row row) => row.Name?.Get(AppText.Language) ??
            (row.Key != null ? "" : AppText.Get(row.Kind == RowKind.Group ? "Row_Other" : "Row_Unknown"));

        /// <summary>Everything about a row, for reading and copying.</summary>
        /// <param name="first">The name of the first source; null for the usual text.</param>
        /// <param name="second">The name of the second source, if there is one.</param>
        public static string GetDetails(Row row, RowValues values, string first = null, string second = null)
        {
            var value = values.Get(row);
            var lines = new List<string> { (row.Number + "  " + GetName(row)).Trim() };
            if (value.State != RowState.NoValue)
                lines.Add(AppText.Format("Detail_Line", first ?? AppText.Get("Column_Value"), (GetValue(row, value) + " " + value.Unit).Trim()));
            lines.Add(Explain(row, value));
            if (value.Second != null)
            {
                lines.Add(AppText.Format("Detail_Line", second ?? AppText.Get("Source_Device"), (GetValue(row, value.Second) + " " + value.Second.Unit).Trim()));
                lines.Add(ExplainSecond(row, value));
                if (values.IsLeftOut(row))
                    lines.Add(AppText.Get("Mark_NotCompared"));
            }

            if (row.Key == null && row.Differences > 0)
                lines.Add(AppText.Format("Row_Differences", row.Differences));
            if (value.Marks.HasFlag(RowMarks.Dangerous))
                lines.Add(AppText.Get("Mark_Dangerous"));
            if (row.Item != null && value.Marks.HasFlag(RowMarks.ReadOnly))
                lines.Add(AppText.Get("Mark_ReadOnly"));
            if (row.Access == RowAccess.Restricted)
                lines.Add(AppText.Get("Mark_Restricted"));
            if (row.Item?.IsDiagnostic == true)
                lines.Add(AppText.Get("Mark_Diagnostic"));
            foreach (var flag in new[] { ItemFlags.Communication, ItemFlags.DeviceSpecific })
            {
                if (row.Item?.Flags.HasFlag(flag) == true)
                    lines.Add(AppText.Get(flag));
            }

            lines.AddRange(values.GetDetails(row).Select(d => d.Text.Contains("\n")
                ? AppText.Format("Detail_Line", AppText.Get(d.Kind), "") + Environment.NewLine + Indent(d.Text)
                : AppText.Format("Detail_Line", AppText.Get(d.Kind), d.Text)));
            return string.Join(Environment.NewLine, lines.Where(l => l.Length > 0));
        }

        public static string ToOneLine(string text) => string.Join(" ", text.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries));

        private static string Indent(string text) =>
            string.Join(Environment.NewLine, text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => "    " + l));
    }
}
