using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;

namespace Configurator.Core.Interfaces
{
    public enum IdentityState
    {
        Match,

        /// <summary>The device is another one; nothing may be written to it as to the saved or described device.</summary>
        Mismatch,

        /// <summary>Nothing contradicts, but not everything could be checked: the user must decide.</summary>
        Unknown
    }

    public enum IdentityProperty
    {
        /// <summary>A rule of "match" in the description.</summary>
        Rule,

        /// <summary>The firmware range of the description.</summary>
        FirmwareRange,

        /// <summary>The model of the saved version.</summary>
        Model,

        /// <summary>The firmware of the saved version.</summary>
        Firmware,

        /// <summary>The serial number of the saved version.</summary>
        Serial
    }

    /// <summary>One comparison of an expected with a read property.</summary>
    public sealed class IdentityCheck
    {
        internal IdentityCheck(IdentityProperty property, IdentityState state, string expected, string actual,
            ComparisonCondition rule = null)
        {
            Property = property;
            State = state;
            Expected = expected;
            Actual = actual;
            Rule = rule;
        }

        public IdentityProperty Property { get; }
        public IdentityState State { get; }

        /// <summary>The expected text; null for a rule, see <see cref="Rule"/>.</summary>
        public string Expected { get; }

        /// <summary>The text that was read, or null when it is not known.</summary>
        public string Actual { get; }

        /// <summary>Only for <see cref="IdentityProperty.Rule"/>.</summary>
        public ComparisonCondition Rule { get; }
    }

    public sealed class IdentityResult
    {
        internal IdentityResult(IdentityState state, IReadOnlyList<IdentityCheck> checks)
        {
            State = state;
            Checks = checks;
        }

        public IdentityState State { get; }

        /// <summary>Everything that was compared, including what matches.</summary>
        public IReadOnlyList<IdentityCheck> Checks { get; }

        /// <summary>
        /// The serial number is the saved one. Without this a match only means the same kind of device.
        /// </summary>
        public bool IsSerialConfirmed =>
            Checks.Any(c => c.Property == IdentityProperty.Serial && c.State == IdentityState.Match);
    }

    /// <summary>Compares a connected device with its description and with the device of a saved version.</summary>
    public static class IdentityComparer
    {
        /// <summary>What the device tells about itself, for saving and for the user.</summary>
        /// <param name="values">The raw values of the items named in "identification".</param>
        public static DeviceIdentity GetIdentity(DeviceDescription description, IValueLookup values)
        {
            var rules = description.Identification;
            return new DeviceIdentity(GetText(description, rules.Model, values), GetText(description, rules.Firmware, values),
                GetText(description, rules.Serial, values));
        }

        /// <param name="saved">The device of a version, or null to compare with the description only.</param>
        /// <param name="values">The raw values of the items named in "identification"; missing ones are unknown.</param>
        public static IdentityResult Compare(DeviceDescription description, DeviceIdentity saved, IValueLookup values)
        {
            var checks = new List<IdentityCheck>();
            var evaluator = new ConditionEvaluator(description);
            foreach (var rule in description.Identification.Match)
                checks.Add(new IdentityCheck(IdentityProperty.Rule, ToState(evaluator.Evaluate(rule, values).State), null,
                    GetText(description, rule.Item, values), rule));

            var read = GetIdentity(description, values);
            CheckFirmwareRange(description, values, checks);
            CheckSaved(IdentityProperty.Model, saved?.Model, read.Model, checks);
            CheckSaved(IdentityProperty.Firmware, saved?.Firmware, read.Firmware, checks);
            CheckSaved(IdentityProperty.Serial, saved?.Serial, read.Serial, checks);

            // The firmware alone does not tell one device from another.
            var isRecognized = checks.Any(c => c.State == IdentityState.Match && c.Property != IdentityProperty.Firmware &&
                                               c.Property != IdentityProperty.FirmwareRange);
            var state = checks.Any(c => c.State == IdentityState.Mismatch) ? IdentityState.Mismatch :
                isRecognized && checks.All(c => c.State == IdentityState.Match) ? IdentityState.Match : IdentityState.Unknown;
            return new IdentityResult(state, checks);
        }

        /// <summary>
        /// Whether a device is the one of the previous session (research R-19): by its serial number or, if there is none on
        /// both sides, by its model at the same settings. The firmware does not count, because it can be updated.
        /// </summary>
        internal static bool IsSame(DeviceIdentity saved, ConnectionSettings savedSettings, DeviceIdentity read, ConnectionSettings settings)
        {
            if (saved == null)
                return false;
            var (model, serial) = (Normalize(saved.Model), Normalize(saved.Serial));
            var (readModel, readSerial) = (Normalize(read.Model), Normalize(read.Serial));
            if (model != null && readModel != null && model != readModel || serial != readSerial)
                return false;
            return serial != null || model != null && model == readModel && settings.Equals(savedSettings);
        }

        private static IdentityState ToState(ConditionState state) =>
            state == ConditionState.True ? IdentityState.Match :
            state == ConditionState.False ? IdentityState.Mismatch : IdentityState.Unknown;

        private static void CheckFirmwareRange(DeviceDescription description, IValueLookup values, List<IdentityCheck> checks)
        {
            var (min, max) = (Normalize(description.Device.FirmwareMin), Normalize(description.Device.FirmwareMax));
            if (min == null && max == null)
                return;
            var display = GetDisplay(description, description.Identification.Firmware, values);
            // The raw number of an option or special value is not a version.
            var actual = display?.Kind == DisplayKind.Number || display?.Kind == DisplayKind.Text ? Normalize(display.Text) : null;
            var toMin = min == null ? 1 : FirmwareOrder.Compare(actual, min);
            var toMax = max == null ? -1 : FirmwareOrder.Compare(actual, max);
            var state = toMin < 0 || toMax > 0 ? IdentityState.Mismatch :
                toMin == null || toMax == null ? IdentityState.Unknown : IdentityState.Match;
            checks.Add(new IdentityCheck(IdentityProperty.FirmwareRange, state, $"{min ?? "…"} – {max ?? "…"}", actual));
        }

        private static void CheckSaved(IdentityProperty property, string saved, string actual, List<IdentityCheck> checks)
        {
            saved = Normalize(saved);
            if (saved == null)
                return;
            var state = actual == null ? IdentityState.Unknown :
                string.Equals(saved, actual, StringComparison.Ordinal) ? IdentityState.Match : IdentityState.Mismatch;
            checks.Add(new IdentityCheck(property, state, saved, actual));
        }

        private static DisplayValue GetDisplay(DeviceDescription description, ItemReference reference, IValueLookup values)
        {
            var item = reference == null ? null : description.Find(reference.Key);
            var raw = item == null ? null : values.Find(item.Key);
            return raw == null ? null : new ValueConverter(description).ToDisplay(item, raw, values);
        }

        /// <summary>The same in every language: options and special values are given by their number.</summary>
        private static string GetText(DeviceDescription description, ItemReference reference, IValueLookup values)
        {
            var display = GetDisplay(description, reference, values);
            return display == null || (display.Kind == DisplayKind.Unknown && display.Reason != ValueReason.NotAnOption)
                ? null
                : Normalize(display.Text);
        }

        /// <summary>Devices often fill a text with spaces.</summary>
        private static string Normalize(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
