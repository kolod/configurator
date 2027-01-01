using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Routing;
using Configurator.Core.Text;
using Configurator.Core.Values;

namespace Configurator.Core.Archives
{
    /// <summary>Writes one version (contracts/values-json.md).</summary>
    internal static class VersionWriter
    {
        /// <summary>The file of a version, or null with problems when the version must not be saved.</summary>
        public static byte[] Write(ValueVersion version, DeviceDescription description, bool includeSecrets, ProblemList problems)
        {
            if (version.DescriptionId != description.Device.Id)
            {
                problems.Add(Severity.Error, ProblemCode.ForeignVersion, null, null, null, version.DescriptionId, description.Device.Id);
                return null;
            }

            // An item that the archive does not describe could be a password, so it cannot be saved safely.
            foreach (var key in version.Values.Keys.Concat(version.Unread.Keys).Where(k => description.Find(k) == null))
                problems.Add(Severity.Error, ProblemCode.UnknownItem, null, null, key.ToString(), key);

            var values = new Dictionary<ItemKey, RawValue>();
            var unread = new Dictionary<ItemKey, UnreadReason>();
            foreach (var item in description.Items)
            {
                if (version.Values.TryGetValue(item.Key, out var value))
                {
                    if (!value.Fits(item.Representation.Type, item.Representation.Length))
                        problems.Add(Severity.Error, ProblemCode.ValueMismatch, null, null, item.Key.ToString(),
                            item.Flags.HasFlag(ItemFlags.Secret) ? "***" : value.ToString());
                    else if (item.Flags.HasFlag(ItemFlags.Secret) && !includeSecrets)
                        unread.Add(item.Key, UnreadReason.Secret);
                    else
                        values.Add(item.Key, value);
                }
                else if (version.Unread.TryGetValue(item.Key, out var reason))
                {
                    unread.Add(item.Key, reason);
                }
                else if (item.Access == Access.Write)
                {
                    unread.Add(item.Key, UnreadReason.WriteOnly);
                }
            }

            return problems.HasErrors ? null : Write(version, description, values, unread);
        }

        private static byte[] Write(ValueVersion version, DeviceDescription description,
            Dictionary<ItemKey, RawValue> values, Dictionary<ItemKey, UnreadReason> unread)
        {
            var json = new JsonWriter();
            json.Write("format", VersionReader.FormatVersion);
            json.Write("created", version.Created.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture));
            json.Write("origin", VersionNames.Origins.Single(o => o.Value == version.Origin).Key);
            json.Write("complete", ValueVersion.HasEverything(description, values, unread));
            if (version.Comment != null)
                json.Write("comment", version.Comment);
            if (version.Author != null)
                json.Write("author", version.Author);
            if (version.Agent != null)
                json.Write("agent", version.Agent);
            json.Write("program", version.Program);
            json.BeginObject("description");
            json.Write("id", version.DescriptionId);
            json.Write("revision", version.DescriptionRevision);
            json.EndObject();
            if (version.Device != null)
            {
                json.BeginObject("device");
                json.Write("model", version.Device.Model);
                json.Write("firmware", version.Device.Firmware);
                json.Write("serial", version.Device.Serial);
                json.EndObject();
            }

            // Settings of an unknown interface type cannot be written.
            if (version.Connection?.Settings != null)
                WriteConnection(json, version.Connection);

            json.BeginObject("values");
            foreach (var value in values)
                json.WriteLiteral(value.Key.ToString(), ToJson(value.Value));
            json.EndObject();
            if (unread.Count > 0)
            {
                json.BeginObject("unread");
                foreach (var item in unread)
                    json.Write(item.Key.ToString(), VersionNames.Reasons.Single(r => r.Value == item.Value).Key);
                json.EndObject();
            }

            return json.Finish();
        }

        private static void WriteConnection(JsonWriter json, ConnectionData connection)
        {
            json.BeginObject("connection");
            json.Write("interface", connection.InterfaceId);
            json.Write("type", connection.TypeName);
            if (connection.Adapter != null)
            {
                json.BeginObject("adapter");
                json.Write("serial", connection.Adapter.Serial);
                json.Write("vid", connection.Adapter.Vid);
                json.Write("pid", connection.Adapter.Pid);
                json.Write("lastPort", connection.Adapter.LastPort);
                json.EndObject();
            }

            if (connection.Route != null)
                WriteRoute(json, connection.Route);
            InterfaceTypes.All[connection.TypeName].WriteConnection(connection.Settings, json);
            json.EndObject();
        }

        private static void WriteRoute(JsonWriter json, Route route)
        {
            json.BeginObject("route");
            json.Write("direction", VersionNames.Directions.Single(d => d.Value == route.Direction).Key);
            json.Write("kind", VersionNames.RouteKinds.Single(k => k.Value == route.Kind).Key);
            if (route.Direction == RouteDirection.Calls)
                json.Write("host", route.Host);
            json.Write("port", route.Port);
            if (route.Name != null)
                json.Write("name", route.Name);
            json.EndObject();
        }

        internal static string ToJson(RawValue value)
        {
            switch (value.Kind)
            {
                case RawValueKind.Text:
                    return JsonWriter.Quote(value.Text);
                case RawValueKind.Bytes:
                    return ToHex(value.GetBytes());
                case RawValueKind.Float:
                    // Not-a-number, infinity and negative zero do not return the same bits.
                    var text = value.ToString();
                    var isExact = !float.IsInfinity(value.Float) && value.FloatBits != 0x80000000 &&
                                  float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
                                  RawValue.FromFloat(number).Equals(value) && !float.IsNaN(number);
                    return isExact ? text : ToHex(BitConverter.GetBytes(value.FloatBits).Reverse().ToArray());
                default:
                    return value.ToString();
            }
        }

        private static string ToHex(byte[] bytes) =>
            "{ \"hex\": \"" + BitConverter.ToString(bytes).Replace("-", "") + "\" }";
    }
}
