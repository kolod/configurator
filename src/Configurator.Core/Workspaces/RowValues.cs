using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;

namespace Configurator.Core.Workspaces
{
    /// <summary>See "State of a value" in data-model.md.</summary>
    public enum RowState
    {
        Normal,

        /// <summary>The value has no meaning by the description, so the raw value is shown.</summary>
        RawOnly,
        Waiting,

        /// <summary>Nothing is known about the value, not even why.</summary>
        NotRead,

        /// <summary>The text is the reason why there is no value.</summary>
        Unread,
        Old,
        Masked,

        /// <summary>The row is a heading.</summary>
        NoValue
    }

    [Flags]
    public enum RowMarks
    {
        None = 0,
        Edited = 1,
        Dangerous = 2,
        ReadOnly = 4,

        /// <summary>An edited value that later changes of other parameters have made invalid.</summary>
        Invalid = 8,

        /// <summary>The value was written into the device; see <see cref="RowValue.Outcome"/>.</summary>
        Written = 16,

        /// <summary>The value was not written, or it is not certain.</summary>
        NotWritten = 32
    }

    /// <summary>What the table shows in one row.</summary>
    public sealed class RowValue
    {
        public RowValue(RowState state, string text = "", RowMarks marks = RowMarks.None, string unit = "", string reason = null,
            RowValue second = null, RowResult result = RowResult.None, string outcome = null)
        {
            State = state;
            Text = text;
            Marks = marks;
            Unit = unit;
            Reason = reason;
            Second = second;
            Result = result;
            Outcome = outcome;
        }

        public string Text { get; }
        public RowState State { get; }
        public RowMarks Marks { get; }

        /// <summary>Empty when the text is not a value in this unit.</summary>
        public string Unit { get; }

        /// <summary>Why only the raw value is shown, or why it is <see cref="RowMarks.Invalid"/>; otherwise null.</summary>
        public string Reason { get; }

        /// <summary>The value of the second source, or null when there is only one.</summary>
        public RowValue Second { get; }

        /// <summary>How the two values compare.</summary>
        public RowResult Result { get; }

        /// <summary>What became of the last single change in the device, or null.</summary>
        public string Outcome { get; }

        /// <summary>The device value is another one than that of the default value; false if this cannot or must not be told (FR-009c).</summary>
        public bool IsNotDefault { get; internal set; }

        /// <summary>The two values differ, or the only one differs from <see cref="FileValue"/> (FR-009b).</summary>
        public bool IsDifferent { get; internal set; }

        /// <summary>The value of the file, if only that of the device is shown and both differ; otherwise null.</summary>
        public RowValue FileValue { get; internal set; }
    }

    public enum DetailKind
    {
        Description,

        /// <summary>The value as the device holds it.</summary>
        RawValue,

        /// <summary>The names of the bits that are set.</summary>
        BitsSet,
        Minimum,
        Maximum,
        Step,
        Default,
        Options,
        SpecialValues,
        Bits,
        VisibleIf,
        WriteIf
    }

    public sealed class RowDetail
    {
        internal RowDetail(DetailKind kind, string text)
        {
            Kind = kind;
            Text = text;
        }

        public DetailKind Kind { get; }

        /// <summary>May have several lines.</summary>
        public string Text { get; }
    }

    /// <summary>
    /// The texts of the rows. The value of a secret parameter leaves this class only as <see cref="Mask"/>.
    /// </summary>
    public sealed class RowValues
    {
        public const string Mask = "•••";
        private const string WaitingText = "…";
        private const string UnknownNumber = "?";

        private readonly DeviceDescription _description;
        private readonly ValueConverter _converter;

        public RowValues(DeviceDescription description)
        {
            _description = description ?? throw new ArgumentNullException(nameof(description));
            _converter = new ValueConverter(description);
        }

        /// <summary>Null when there are no values yet.</summary>
        public IRowSource Source { get; set; }

        /// <summary>Shown beside the first one and compared with it; null for one column of values.</summary>
        public IRowSource SecondSource { get; set; }

        /// <summary>The file that belongs to the device whose values are shown alone, or null.</summary>
        public IRowSource FileSource { get; set; }

        /// <summary>What is compared with <see cref="SecondSource"/>.</summary>
        public ComparisonMode Mode { get; set; }

        /// <summary>For names, units and reasons.</summary>
        public string Language { get; set; } = "en";

        /// <summary>The regional settings, for the decimal separator; independent of the language.</summary>
        public CultureInfo Culture { get; set; } = CultureInfo.CurrentCulture;

        public RowValue Get(Row row)
        {
            var first = Get(row, Source);
            if (row.Key == null)
                return first;
            if (SecondSource != null)
            {
                var result = Compare(row);
                return new RowValue(first.State, first.Text, first.Marks, first.Unit, first.Reason, Get(row, SecondSource), result, first.Outcome)
                {
                    IsNotDefault = first.IsNotDefault,
                    IsDifferent = Comparison.IsDifference(result)
                };
            }

            if (Source != null && FileSource != null && Comparison.IsDifference(Comparison.Compare(row.Key, row.Item, FileSource, Source, ComparisonMode.Settings)))
            {
                first.IsDifferent = true;
                first.FileValue = Get(row, FileSource);
            }

            return first;
        }

        /// <summary>One value for a list or a report, with its unit; empty without a value.</summary>
        /// <param name="values">Those that belong together with the value, because they may be its scale.</param>
        public string Format(Item item, RawValue raw, IValueLookup values)
        {
            if (raw == null)
                return "";
            if (IsSecret(item))
                return Mask;
            var display = item == null ? null : _converter.ToDisplay(item, raw, values);
            return display == null || display.Kind == DisplayKind.Unknown ? Format(raw) :
                display.Name == null ? WithUnit(Format(display), item.Representation) : Format(display);
        }

        /// <summary>The result of a row with a value; none without a second source.</summary>
        public RowResult Compare(Row row) =>
            Source == null || SecondSource == null ? RowResult.None : Comparison.Compare(row.Key, row.Item, Source, SecondSource, Mode);

        /// <summary>Both values are shown, but the mode leaves them out.</summary>
        public bool IsLeftOut(Row row) => SecondSource != null && row.Key != null && !VersionComparer.IsCompared(row.Item, Mode);

        /// <summary>What an editor for the row starts with.</summary>
        internal EntryOffer CreateOffer(Item item, IRowSource source)
        {
            var r = item.Representation;
            if (IsSecret(item))
                return new EntryOffer("", true, new EntryChoice[0], -1, true);
            var named = (r.Options?.Values ?? new NamedValue[0]).Concat(r.Special).ToList();
            var names = named.Select(v => v.Name.Get(Language)).ToList();
            var choices = named.Select((v, i) => new EntryChoice(names.Count(n => n == names[i]) == 1 ? names[i] : $"{names[i]} ({Format(v.Value)})", v.Value)).ToList();
            var raw = source.IsWaiting(item.Key) ? null : source.Find(item.Key);
            var chosen = raw == null ? -1 : choices.FindIndex(c => c.Value.Equals(raw));
            var display = raw == null ? null : _converter.ToDisplay(item, raw, source);
            var text = chosen >= 0 ? choices[chosen].Text : display == null || display.Kind == DisplayKind.Unknown ? "" : Format(display);
            return new EntryOffer(text, false, choices, chosen, r.Options == null);
        }

        /// <summary>Why an entry was refused, with the nearest valid values. Neither tells anything about a secret.</summary>
        internal EntryResult Refuse(Item item, InputResult input)
        {
            var isSecret = IsSecret(item) || IsSecret(input.RelatedItem);
            return new EntryResult(null, DeviceText.Get(input, Language, Culture),
                isSecret ? null : new[] { input.Lower, input.Upper }.Where(v => v != null).Select(v => WithUnit(Format(v), item.Representation)).ToList());
        }

        private RowValue Get(Row row, IRowSource source)
        {
            var value = GetWithMarks(row, source);
            value.IsNotDefault = IsNotDefault(row, source);
            return value;
        }

        private bool IsNotDefault(Row row, IRowSource source)
        {
            // Of a secret value not even this may be told.
            if (source == null || row.Item?.Representation.Default == null || row.Item.IsDiagnostic || IsSecret(row.Item) || source.IsWaiting(row.Key))
                return false;
            var raw = source.Find(row.Key);
            var usual = raw == null ? null : _converter.FindDefault(row.Item, source);
            return usual != null && !usual.Equals(raw);
        }

        private RowValue GetWithMarks(Row row, IRowSource source)
        {
            if (row.Key == null)
                return new RowValue(RowState.NoValue);
            var value = GetPlain(row, source);
            // Only what the user has changed is checked; a saved value is shown as it is.
            if (source is OfflineEdits && source.IsEdited(row.Key))
            {
                var input = _converter.Check(row.Item, source.Find(row.Key), source);
                return input.Status == InputStatus.Valid ? value :
                    new RowValue(value.State, value.Text, value.Marks | RowMarks.Invalid, value.Unit, DeviceText.Get(input, Language, Culture));
            }

            var report = (source as OnlineValues)?.FindReport(row.Key);
            if (report == null)
                return value;
            var result = report.Results.Single();
            var isWritten = result.State == WriteState.Written || result.State == WriteState.NotVerified;
            return new RowValue(value.State, value.Text, value.Marks | (isWritten ? RowMarks.Written : RowMarks.NotWritten), value.Unit, value.Reason,
                outcome: result.State == WriteState.NotAttempted ? DeviceText.Get(report, Language) : DeviceText.Get(result, report.Plan.Attempt.Interface, Language));
        }

        private RowValue GetPlain(Row row, IRowSource source)
        {
            var item = row.Item;
            var marks = GetMarks(row, source);
            var unit = item?.Representation.Unit?.Get(Language) ?? "";
            // A value that is being read again still decides what is hidden, but is not shown any more.
            if (source?.IsWaiting(row.Key) == true)
                return new RowValue(RowState.Waiting, WaitingText, marks, unit);
            var raw = source?.Find(row.Key);
            if (raw == null)
            {
                var reason = source?.FindUnread(row.Key);
                return reason != null ? new RowValue(RowState.Unread, DeviceText.Get(reason.Value, Language), marks) :
                    new RowValue(RowState.NotRead, "", marks, unit);
            }

            if (IsSecret(item))
                return new RowValue(RowState.Masked, Mask, marks, unit);
            var isOld = source.IsOld(row.Key);
            if (item == null)
                return new RowValue(isOld ? RowState.Old : RowState.RawOnly, Format(raw), marks);
            var display = _converter.ToDisplay(item, raw, source);
            if (display.Kind == DisplayKind.Unknown)
                return new RowValue(isOld ? RowState.Old : RowState.RawOnly, Format(raw), marks, reason: GetReason(item, display, source));
            return new RowValue(isOld ? RowState.Old : RowState.Normal, Format(display), marks, display.Name == null ? unit : "");
        }

        /// <summary>Everything about the row that the table has no place for, in the order of display.</summary>
        public IReadOnlyList<RowDetail> GetDetails(Row row)
        {
            var details = new List<RowDetail>();
            Add(DetailKind.Description, row.Description?.Get(Language));
            var raw = row.Key == null || Source?.IsWaiting(row.Key) == true ? null : Source?.Find(row.Key);
            if (raw != null && !IsSecret(row.Item))
                Add(DetailKind.RawValue, Format(raw));
            if (row.Item == null)
                return details;

            var r = row.Item.Representation;
            if (r.Bits != null)
            {
                if (raw?.Kind == RawValueKind.Integer && !IsSecret(row.Item))
                    Add(DetailKind.BitsSet, string.Join(Environment.NewLine, r.Bits.Where(b => (raw.Integer >> b.Key & 1) != 0).Select(Format)));
                Add(DetailKind.Bits, string.Join(Environment.NewLine, r.Bits.Select(Format)));
            }

            var values = new ReferencedValues(_converter, Source ?? ValueLookup.Empty);
            var limits = LimitResolver.Resolve(row.Item, values);
            Add(DetailKind.Minimum, Format(limits.Min, r));
            Add(DetailKind.Maximum, Format(limits.Max, r));
            Add(DetailKind.Step, r.Step == null ? null : WithUnit(Format(r.Step.Value), r));
            Add(DetailKind.Default, Format(r.Default, r));
            Add(DetailKind.Options, r.Options == null ? null : Format(r.Options.Values));
            Add(DetailKind.SpecialValues, Format(r.Special));
            Add(DetailKind.VisibleIf, _description.GetText(row.Item.VisibleIf)?.Get(Language));
            Add(DetailKind.WriteIf, _description.GetText(row.Item.WriteIf)?.Get(Language));
            return details;

            void Add(DetailKind kind, string text)
            {
                if (!string.IsNullOrWhiteSpace(text))
                    details.Add(new RowDetail(kind, text.Trim()));
            }
        }

        private static bool IsSecret(Item item) => item != null && item.Flags.HasFlag(ItemFlags.Secret);

        private static RowMarks GetMarks(Row row, IRowSource source) =>
            (source?.IsEdited(row.Key) == true ? RowMarks.Edited : RowMarks.None) |
            (row.Item?.Flags.HasFlag(ItemFlags.Dangerous) == true ? RowMarks.Dangerous : RowMarks.None) |
            (row.Item == null || row.Item.Access == Access.Read ? RowMarks.ReadOnly : RowMarks.None);

        /// <summary>Names the parameter that is missing for the scale, as the check of an entry does.</summary>
        private string GetReason(Item item, DisplayValue display, IRowSource source)
        {
            if (display.Reason != ValueReason.ScaleUnknown && display.Reason != ValueReason.ScaleUnusable)
                return DeviceText.Get(display.Reason, Language);
            _converter.ResolveLine(item, new ReferencedValues(_converter, source), out var reason, out var related);
            return DeviceText.Get(InputResult.Undetermined(reason, related), Language);
        }

        private string Format(DisplayValue value)
        {
            if (value.Name != null)
                return value.Name.Get(Language);
            return value.Number?.ToString("F" + value.Decimals, Culture) ?? Format(value.Raw);
        }

        private string Format(RawValue raw)
        {
            switch (raw.Kind)
            {
                case RawValueKind.Boolean:
                    return raw.Boolean ? "1" : "0";
                case RawValueKind.Decimal:
                    return raw.Decimal.ToString(Culture);
                case RawValueKind.Float:
                    return raw.Float.ToString("G9", Culture);
                default:
                    return raw.ToString();
            }
        }

        private string Format(decimal number) => number.ToString("0.#############################", Culture);

        private string Format(ResolvedLimit limit, Representation r)
        {
            if (limit.Source == null)
                return limit.Value == null ? null : WithUnit(Format(limit.Value.Value), r);
            var value = IsSecret(limit.Source) ? Mask : limit.Value == null ? UnknownNumber : WithUnit(Format(limit.Value.Value), r);
            return $"{value} ({limit.Source.Key})";
        }

        private string Format(DefaultValue value, Representation r)
        {
            if (value == null)
                return null;
            if (value.Special != null)
                return r.FindSpecial(value.Special)?.Name.Get(Language) ?? Format(value.Special);
            var constant = value.Constant;
            var raw = constant.Boolean != null ? RawValue.FromBoolean(constant.Boolean.Value) :
                constant.Number is decimal n && n == decimal.Truncate(n) && Math.Abs(n) < long.MaxValue ? RawValue.FromInteger((long)n) : null;
            var option = raw == null ? null : r.Options?.Find(raw);
            return option != null ? option.Name.Get(Language) :
                constant.Boolean != null ? Format(raw) :
                constant.Number != null && r.Type != DataType.Text ? WithUnit(Format(constant.Number.Value), r) : constant.Text;
        }

        private string Format(IEnumerable<NamedValue> values) =>
            string.Join(Environment.NewLine, values.Select(v => $"{Format(v.Value)} – {v.Name.Get(Language)}"));

        private string Format(KeyValuePair<int, LocalizedText> bit) => $"{bit.Key} – {bit.Value.Get(Language)}";

        private string WithUnit(string number, Representation r) => r.Unit == null ? number : number + " " + r.Unit.Get(Language);
    }
}
