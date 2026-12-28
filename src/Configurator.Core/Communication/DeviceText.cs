using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Configurator.Core.Resources;
using Configurator.Core.Values;

namespace Configurator.Core.Communication
{
    /// <summary>Localized texts for the results of the communication with devices.</summary>
    public static class DeviceText
    {
        internal const string RefusalCode = "Code";

        /// <summary>The codes that have a text.</summary>
        internal static IReadOnlyList<Type> CodeTypes { get; } = new[]
        {
            typeof(ExchangeKind), typeof(PortFailureKind), typeof(ReadEnd), typeof(ExclusionReason), typeof(BlockReason),
            typeof(Decision), typeof(WriteState), typeof(ChangeEnd), typeof(Reconnection), typeof(ValueReason)
        };

        internal static string KeyOf(Enum code) => code.GetType().Name + "_" + code;

        /// <summary>The text of a code; a text with a place for details shows "?" there.</summary>
        public static string Get(Enum code, string language) => Format(language, KeyOf(code), "?");

        public static string Get(PortFailure failure, string language) => Format(language, KeyOf(failure.Kind), failure.SystemCode);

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
        public static string Get(InputResult input, string language)
        {
            var isLimit = input.Reason == ValueReason.BelowMinimum || input.Reason == ValueReason.AboveMaximum;
            return Format(language, KeyOf(input.Reason), (isLimit ? input.Limit : (object)input.RelatedItem?.Key) ?? "?");
        }

        public static string Get(Exclusion exclusion, string language) => Format(language, KeyOf(exclusion.Reason),
            exclusion.Input != null ? Get(exclusion.Input, language) : exclusion.Condition?.Get(language) ?? "?");

        /// <param name="definition">The interface that was used; it can explain the code of a refusal.</param>
        public static string Get(WriteResult result, InterfaceDefinition definition, string language)
        {
            if (result.State == WriteState.Refused)
                return Get(result.Answer, definition, language);
            var text = Get(result.State, language);
            return result.State == WriteState.Unknown && result.Answer.Kind != ExchangeKind.Success
                ? text + " " + Get(result.Answer, definition, language)
                : text;
        }

        /// <summary>How the execution of a plan ended, with the condition or the port error that ended it.</summary>
        public static string Get(ChangeReport report, string language)
        {
            var text = Format(language, KeyOf(report.End), report.Condition?.Get(language) ?? "?");
            return report.PortFailure == null ? text : text + " " + Get(report.PortFailure, language);
        }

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
