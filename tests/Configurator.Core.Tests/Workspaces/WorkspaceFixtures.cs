using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>A device with everything that rows can show, and files with several versions of it.</summary>
    internal static class WorkspaceFixtures
    {
        public const int SecretValue = 48151;

        public const string Yaml = @"
format: 1
device: { id: example.panel5, revision: 1, name: { en: Example Panel, uk: Приклад панелі }, manufacturer: Example, author: J. Smith, source: ""Manual, rev. A"", verified: false }
interfaces:
  - { id: rs485, type: modbus-rtu, baudRates: [9600], frames: [8N1], factory: { baudRate: 9600, frame: 8N1, address: 1 } }
identification: { probe: ""B1"" }
groups:
  - { id: motor, name: { en: Motor, uk: Двигун } }
  - { id: empty, name: Empty }
  - { id: basic, name: { en: Basic, uk: Основні } }
conditions:
  expert: { parameter: ""B1"", equals: 1, text: { en: Only for experts, uk: Лише для фахівців } }
parameters:
  - { id: ""B1"", group: basic, name: Mode, address: { modbus: { area: holding, register: 0 } }, type: uint16, options: [ { value: 0, name: { en: Simple, uk: Простий } }, { value: 1, name: Expert } ], default: 0, access: read-write }
  - { id: ""B2"", group: basic, name: { en: Maximum speed, uk: Найбільша швидкість }, description: { en: Highest speed of the shaft, uk: Найвища швидкість вала }, address: { modbus: { area: holding, register: 1 } }, type: uint16, unit: { en: rpm, uk: об/хв }, display: { divisor: 100, decimals: 2 }, min: { parameter: ""B3"" }, max: 600, step: 0.5, default: 50, special: [ { value: 0xFFFF, name: Off } ], access: read-write, visibleIf: expert }
  - { id: ""B3"", group: basic, name: Minimum speed, address: { modbus: { area: holding, register: 2 } }, type: uint16, display: { decimals: { parameter: ""B4"" }, scaleByDecimals: true }, unit: rpm, access: read }
  - { id: ""B4"", group: basic, name: Decimals, address: { modbus: { area: holding, register: 3 } }, type: uint16, access: read-write }
  - { id: ""M1"", group: motor, name: Rated current, address: { modbus: { area: holding, register: 10 } }, type: uint16, unit: A, display: { divisor: 10, decimals: 1 }, access: read-write, flags: [dangerous], sub: { count: 3, addressStep: 1 } }
  - { id: ""M2"", group: motor, name: Motor data, address: { modbus: { area: holding, register: 20 } }, type: uint16, access: read-write, visibleIf: expert, sub: { count: 2, addressStep: 1 } }
  - { id: ""CODE"", name: Access code, address: { modbus: { area: holding, register: 30 } }, type: uint16, max: 60000, access: read-write, flags: [secret] }
  - { id: ""LIM"", name: Limited by the code, address: { modbus: { area: holding, register: 31 } }, type: uint16, max: { parameter: ""CODE"" }, access: read-write }
  - { id: ""IO"", name: Inputs, address: { modbus: { area: holding, register: 32 } }, type: bits16, bits: { 0: Start, 3: Stop }, access: read }
  - { id: ""RST"", name: Reset, address: { modbus: { area: coil, register: 1 } }, type: bool, access: write }
  - { id: ""T"", name: Temperature, address: { modbus: { area: input, register: 1 } }, type: float32, display: { decimals: 1 }, access: read, flags: [volatile] }
";

        private static readonly Lazy<DeviceDescription> Shared = new Lazy<DeviceDescription>(() =>
        {
            var result = DescriptionFixtures.ReadText(Yaml);
            Assert.True(result.Problems.Count == 0, DescriptionFixtures.Describe(result));
            return result.Value;
        });

        public static DeviceDescription Panel => Shared.Value;

        /// <summary>
        /// A setting, and diagnostic items of every kind: read-only, measured but writable, both, and a secret one. The
        /// relay itself is there too.
        /// </summary>
        public static readonly DeviceDescription WithDiagnostics = CreateWithDiagnostics();

        private static DeviceDescription CreateWithDiagnostics()
        {
            var lines = Tests.Values.ValueFixtures.Text("SET type: uint16", "READ type: uint16", "MEAS type: uint16, flags: [volatile]",
                "BOTH type: uint16, flags: [volatile]", "SECR type: uint16, flags: [secret]").Split('\n');
            var result = DescriptionFixtures.ReadText(string.Join("\n", lines.Select(l =>
                l.Contains("id: READ,") || l.Contains("id: BOTH,") || l.Contains("id: SECR,") ? l.Replace("access: read-write", "access: read") : l)));
            Assert.True(result.Problems.Count == 0, DescriptionFixtures.Describe(result));
            Assert.Equal(new[] { false, true, true, true, true }, new[] { "SET", "READ", "MEAS", "BOTH", "SECR" }.Select(k => result.Value.Find(k).IsDiagnostic));
            return result.Value;
        }

        /// <summary>Everything is known and has a meaning.</summary>
        public static Dictionary<ItemKey, RawValue> PanelValues(params (string Key, RawValue Value)[] changes)
        {
            var values = ArchiveFixtures.Values(
                ("B1", Number(1)), ("B2", Number(123450 / 5)), ("B3", Number(125)), ("B4", Number(1)),
                ("M1[1]", Number(12)), ("M1[2]", Number(34)), ("M1[3]", Number(56)), ("M2[1]", Number(1)), ("M2[2]", Number(2)),
                ("CODE", Number(SecretValue)), ("LIM", Number(5)), ("IO", Number(8)), ("T", RawValue.FromFloat(21.5f)));
            foreach (var (key, value) in changes)
            {
                if (value == null)
                    values.Remove(ArchiveFixtures.Key(key));
                else
                    values[ArchiveFixtures.Key(key)] = value;
            }

            return values;
        }

        public static RawValue Number(long value) => RawValue.FromInteger(value);

        public static ValueVersion Version(ValueOrigin origin = ValueOrigin.Device, string comment = null,
            IReadOnlyDictionary<ItemKey, RawValue> values = null, params (string Key, UnreadReason Reason)[] unread) =>
            new ValueVersion(Panel, ArchiveFixtures.Time, origin, "1.0", values ?? PanelValues(),
                unread.Concat(unread.Any(u => u.Key == "RST") ? new (string, UnreadReason)[0] : new[] { ("RST", UnreadReason.WriteOnly) })
                    .ToDictionary(u => ArchiveFixtures.Key(u.Item1), u => u.Item2),
                comment, null, new DeviceIdentity("Panel 5", "1.02", "A-17"));

        /// <summary>What an editor starts with, for tests of the table alone.</summary>
        public static EntryOffer CreateOffer(string text, params (string Text, RawValue Value)[] choices) =>
            new EntryOffer(text, false, choices.Select(c => new EntryChoice(c.Text, c.Value)).ToList(), -1, true);

        /// <summary>
        /// Three versions: read from the device; incomplete with unread and unknown items; edited by hand, without
        /// the parameters for experts.
        /// </summary>
        public static void WritePanelFile(string path)
        {
            var created = ParameterArchive.Create(path, Encoding.UTF8.GetBytes(Yaml), Version(comment: "after repair"), true);
            Assert.True(created.Succeeded, string.Join("\n", created.Problems));
            var incomplete = Version(ValueOrigin.BeforeRestore, null, PanelValues(("M1[2]", null), ("B4", null), ("B1", Number(7))), ("M1[2]", UnreadReason.Timeout));
            Assert.True(created.Value.AddVersion(incomplete, true).Succeeded);
            Assert.True(created.Value.AddVersion(Version(ValueOrigin.Manual, "simple", PanelValues(("B1", Number(0)))), true).Succeeded);

            // The program refuses to save items that the description does not have, but another one may have done so.
            var entries = ArchiveFixtures.Unzip(path);
            var text = Encoding.UTF8.GetString(entries["values/0002.json"]);
            var changed = text.Replace("\"M1[1]\":", "\"OLD.9\": 77, \"M1[1]\":");
            Assert.NotEqual(text, changed);
            entries["values/0002.json"] = Encoding.UTF8.GetBytes(changed);
            File.WriteAllBytes(path, ArchiveFixtures.Zip(entries.OrderBy(e => e.Key).Select(e => (e.Key, e.Value)).ToArray()));
        }

        /// <summary>2,000 parameters in 20 groups, every fifth with subparameters, and 50 versions (SC-001).</summary>
        public static void WriteLargeFile(string path)
        {
            var yaml = Encoding.UTF8.GetBytes(LargeYaml(2000));
            var read = DescriptionFixtures.ReadText(Encoding.UTF8.GetString(yaml));
            Assert.True(read.Problems.Count == 0, DescriptionFixtures.Describe(read));
            var random = new Random(1);
            var entries = Enumerable.Range(1, 50).Select(n => ($"values/{n:D4}.json", Encoding.UTF8.GetBytes(ArchiveFixtures.Write(
                new ValueVersion(read.Value, ArchiveFixtures.Time, ValueOrigin.Device, "1",
                    read.Value.Items.ToDictionary(i => i.Key, i => RawValue.FromInteger(random.Next(6001)))), read.Value))));
            File.WriteAllBytes(path, ArchiveFixtures.Zip(new[] { ("device.yaml", yaml) }.Concat(entries).ToArray()));
        }

        public static string LargeYaml(int count)
        {
            var text = new StringBuilder(@"
format: 1
device: { id: example.large, revision: 1, name: Large, manufacturer: Example, author: J. Smith, source: Manual, verified: false }
interfaces:
  - { id: rs485, type: modbus-rtu, baudRates: [9600], frames: [8N1], factory: { baudRate: 9600, frame: 8N1, address: 1 } }
identification: { probe: ""P00.01"" }
groups:
");
            for (var g = 0; g < 20; g++)
                text.Append($"  - {{ id: G{g}, name: Group {g} }}\n");
            text.Append("parameters:\n");
            for (var i = 0; i < count; i++)
                text.Append($"  - {{ id: \"P{i / 100:D2}.{i % 100:D2}\", group: G{i / 100 % 20}, name: Parameter {i}, description: Description of parameter {i}, " +
                            $"address: {{ modbus: {{ area: holding, register: {i * 8} }} }}, type: uint16, unit: V, display: {{ divisor: 10, decimals: 1 }}, max: 600, access: read-write" +
                            (i % 5 == 0 ? ", sub: { count: 4, addressStep: 1 }" : "") + " }\n");
            return text.ToString();
        }
    }
}
