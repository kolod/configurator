using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Resources;
using Configurator.Core.Routing;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;

namespace Configurator.Core.Communication
{
    /// <summary>Localized texts for the results of the communication with devices.</summary>
    public static class DeviceText
    {
        internal const string RefusalCode = "Code";
        internal const string RestartNeeded = "RestartNeeded";
        internal const string WrittenByConverter = "WrittenByConverter";

        /// <summary>The codes that have a text.</summary>
        internal static IReadOnlyList<Type> CodeTypes { get; } = new[]
        {
            typeof(ExchangeKind), typeof(PortFailureKind), typeof(ReadEnd), typeof(ExclusionReason), typeof(BlockReason),
            typeof(Decision), typeof(WriteState), typeof(ChangeEnd), typeof(Reconnection), typeof(ValueReason),
            typeof(StepsState), typeof(SaveFailure), typeof(SearchEnd), typeof(UnreadReason),
            typeof(RouteFailureKind)
        };

        internal static string KeyOf(Enum code) => code.GetType().Name + "_" + code;

        /// <summary>The text of a code; a text with a place for details shows "?" there.</summary>
        public static string Get(Enum code, string language) => Format(language, KeyOf(code), "?");

        public static string Get(PortFailure failure, string language) => Format(language, KeyOf(failure.Kind), failure.SystemCode);

        /// <summary>Why a connection to a router or converter was not made.</summary>
        public static string Get(RouteFailure failure, string language) => Format(language, KeyOf(failure.Kind), failure.SystemCode);

        /// <param name="definition">The interface that was used; it can explain the code of a refusal.</param>
        public static string Get(ExchangeResult result, InterfaceDefinition definition, string language)
        {
            if (result.PortFailure != null)
                return Get(result.PortFailure, language);
            if (result.Code == null)
                return Get(result.Kind, language);
            var code = Format(language, RefusalCode, result.Code);
            var name = result.IsDescribedCode
                ? (definition?.Settings as ModbusRtuSettings)?.ErrorAnswer?.FindName(result.Code.Value)
                : null;
            return Format(language, KeyOf(result.Kind), name == null ? code : $"{name.Get(language)} ({code})");
        }

        /// <summary>What is wrong with a value.</summary>
        public static string Get(InputResult input, string language) => Get(input, language, CultureInfo.InvariantCulture);

        /// <param name="culture">For the decimal separator of a limit.</param>
        internal static string Get(InputResult input, string language, CultureInfo culture)
        {
            var isLimit = input.Reason == ValueReason.BelowMinimum || input.Reason == ValueReason.AboveMaximum;
            // The limit can be the value of a secret parameter.
            var limit = input.RelatedItem?.Flags.HasFlag(ItemFlags.Secret) == true ? RowValues.Mask : input.Limit?.ToString(culture);
            return Format(language, KeyOf(input.Reason), (isLimit ? limit : (object)input.RelatedItem?.Key) ?? "?");
        }

        public static string Get(Exclusion exclusion, string language) => Format(language, KeyOf(exclusion.Reason),
            exclusion.Input != null ? Get(exclusion.Input, language) : exclusion.Condition?.Get(language) ?? "?");

        /// <param name="definition">The interface that was used; it can explain the code of a refusal.</param>
        public static string Get(WriteResult result, InterfaceDefinition definition, string language)
        {
            if (result.State == WriteState.Refused)
                return Get(result.Answer, definition, language);
            var text = result.IsConfirmedByConverter ? Format(language, WrittenByConverter) : Get(result.State, language);
            return result.State == WriteState.Unknown && result.Answer.Kind != ExchangeKind.Success
                ? text + " " + Get(result.Answer, definition, language)
                : text;
        }

        /// <summary>How the execution of a plan ended, with its cause, and whether the device has to be restarted.</summary>
        public static string Get(ChangeReport report, string language)
        {
            var parts = new List<string> { Format(language, KeyOf(report.End), report.Condition?.Get(language) ?? "?") };
            if (report.StepAnswer != null)
                parts.Add(Get(report.StepAnswer, report.Plan.Attempt.Interface, language));
            else if (report.PortFailure != null)
                parts.Add(Get(report.PortFailure, language));
            if (report.End == ChangeEnd.CopyFailed)
                parts.AddRange(report.CopyError == null
                    ? report.CopyProblems.Where(p => p.Severity == Severity.Error).Select(p => ProblemText.Format(p, language))
                    : new[] { Get(report.CopyError, language) });
            if (report.IsRestartNeeded)
                parts.Add(Format(language, RestartNeeded));
            return string.Join(" ", parts);
        }

        /// <summary>Why a file could not be saved. Errors that are not of this program are explained by Windows.</summary>
        public static string Get(Exception error, string language) => error is ArchiveSaveException save
            ? Format(language, KeyOf(save.Failure), save.FilePath)
            : error.Message;

        internal static IReadOnlyDictionary<string, string> GetTable(string language) => TextTables.Get(TextTables.Device, language);

        private static string Format(string language, string key, params object[] arguments)
        {
            var table = GetTable(language);
            if (!table.TryGetValue(key, out var text))
                throw new ArgumentException("There is no text for " + key + ".");
            return string.Format(CultureInfo.InvariantCulture, text, arguments);
        }
    }
}
