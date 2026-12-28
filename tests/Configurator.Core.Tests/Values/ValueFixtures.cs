using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Values
{
    internal static class ValueFixtures
    {
        /// <summary>The relay with more parameters, each given as flow fields without id, name, address and access.</summary>
        public static DeviceDescription Device(params string[] parameters)
        {
            var result = DescriptionFixtures.ReadText(Text(parameters));
            Assert.True(result.Problems.Count == 0, DescriptionFixtures.Describe(result));
            return result.Value;
        }

        /// <summary>The YAML of <see cref="Device"/>.</summary>
        public static string Text(params string[] parameters)
        {
            var lines = parameters.Select((p, i) =>
                $"  - {{ id: {p.Substring(0, p.IndexOf(' '))}, name: N, address: {{ modbus: {{ area: {(p.Contains("type: bool") ? "coil" : "holding")}, register: {1000 + 20 * i} }} }}, " +
                $"access: read-write, {p.Substring(p.IndexOf(' ') + 1)} }}\n");
            return DescriptionFixtures.DeviceText("relay.yaml") + string.Concat(lines);
        }

        /// <summary>Raw values by item; whole numbers are integers and "float" values are floats.</summary>
        public static IValueLookup Values(params (string Key, object Value)[] values)
        {
            var result = new Dictionary<ItemKey, RawValue>();
            foreach (var (key, value) in values)
            {
                Assert.True(ItemKey.TryParse(key, out var parsed));
                result.Add(parsed, Raw(value));
            }

            return new ValueLookup(result);
        }

        public static RawValue Raw(object value)
        {
            switch (value)
            {
                case bool flag:
                    return RawValue.FromBoolean(flag);
                case float number:
                    return RawValue.FromFloat(number);
                case string text:
                    return RawValue.FromText(text);
                default:
                    return RawValue.FromInteger(System.Convert.ToInt64(value));
            }
        }
    }
}
