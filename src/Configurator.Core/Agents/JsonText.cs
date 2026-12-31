using System.Text;
using Configurator.Core.Text;

namespace Configurator.Core.Agents
{
    /// <summary>Writes JSON without line breaks, for agents and for the log.</summary>
    internal static class JsonText
    {
        public static string Write(JsonTree value)
        {
            var result = new StringBuilder();
            Write(value, result);
            return result.ToString();
        }

        private static void Write(JsonTree value, StringBuilder result)
        {
            var isFirst = true;
            switch (value.Kind)
            {
                case JsonKind.Object:
                    result.Append('{');
                    foreach (var member in value.Members)
                    {
                        result.Append(isFirst ? "" : ",").Append(JsonWriter.Quote(member.Key)).Append(':');
                        Write(member.Value, result);
                        isFirst = false;
                    }

                    result.Append('}');
                    break;
                case JsonKind.List:
                    result.Append('[');
                    foreach (var item in value.Items)
                    {
                        result.Append(isFirst ? "" : ",");
                        Write(item, result);
                        isFirst = false;
                    }

                    result.Append(']');
                    break;
                case JsonKind.Text:
                    result.Append(JsonWriter.Quote(value.Text));
                    break;
                default:
                    result.Append(value.Text);
                    break;
            }
        }
    }
}
