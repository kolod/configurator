using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Archives
{
    // One class for each part, because only classes run at the same time.
    public class DamagedZipTests : RobustnessTests
    {
        [Fact]
        public void IsRefusedOrUsable() => DamagedArchiveIsRefusedOrUsable("zip", 1);
    }

    public class DamagedYamlTests : RobustnessTests
    {
        [Fact]
        public void IsRefusedOrUsable() => DamagedArchiveIsRefusedOrUsable("yaml", 2);
    }

    public class DamagedJsonTests : RobustnessTests
    {
        [Fact]
        public void IsRefusedOrUsable() => DamagedArchiveIsRefusedOrUsable("json", 3);
    }

    public class DamagedYamlAndJsonTests : RobustnessTests
    {
        [Fact]
        public void IsRefusedOrUsable() => DamagedArchiveIsRefusedOrUsable("both", 4);
    }

    /// <summary>
    /// Random damage of a whole archive (SC-006): the content is refused or usable, but never causes an exception.
    /// </summary>
    public abstract class RobustnessTests : TemporaryFolder
    {
        private const int Attempts = 1000;

        private static readonly AdapterInfo[] Adapters = { new AdapterInfo("COM3", "A10XYZ12", "0403", "6001") };
        private static readonly byte[] Yaml = Encoding.UTF8.GetBytes(DescriptionFixtures.DeviceText("converter.yaml"));
        private static readonly byte[] Json = CreateVersion();

        private static byte[] CreateVersion()
        {
            var device = DescriptionFixtures.Device("converter.yaml");
            var values = device.Items.Where(i => i.Access != Access.Write && !i.Flags.HasFlag(ItemFlags.Volatile))
                .ToDictionary(i => i.Key, i => RawValue.FromInteger(1));
            var connection = new ConnectionData(device.Interfaces[0], new ModbusRtuConnection(9600, new SerialFrame('N', 1), 3),
                Adapters[0].ToIdentity());
            return Encoding.UTF8.GetBytes(ArchiveFixtures.Write(new ValueVersion(device, ArchiveFixtures.Time, ValueOrigin.Device, "1", values,
                comment: "Ремонт", device: new DeviceIdentity("100", "2.05", null), connection: connection), device));
        }

        protected void DamagedArchiveIsRefusedOrUsable(string part, int seed)
        {
            var random = new Random(seed);
            var opened = 0;
            for (var i = 0; i < Attempts; i++)
            {
                var yaml = part == "yaml" || part == "both" ? Damage(Yaml, random) : Yaml;
                var json = part == "json" || part == "both" ? Damage(Json, random) : Json;
                var file = ArchiveFixtures.Zip(("device.yaml", yaml), ("values/0001.json", Json), ("values/0002.json", json));
                if (part == "zip")
                    file = Damage(file, random);
                File.WriteAllBytes(ArchivePath, file);
                try
                {
                    opened += OpenAndUse() ? 1 : 0;
                }
                catch (Exception e)
                {
                    throw new InvalidDataException($"seed {seed}, attempt {i}: {e}\n{Encoding.UTF8.GetString(yaml)}\n{Encoding.UTF8.GetString(json)}");
                }
            }

            Assert.True(opened < Attempts);
            if (part == "json")
                Assert.True(opened > 0); // otherwise the use of damaged values was not tested
        }

        /// <summary>One to four changed, removed, inserted or repeated pieces.</summary>
        private static byte[] Damage(byte[] content, Random random)
        {
            var result = content.ToList();
            for (var n = random.Next(1, 5); n > 0 && result.Count > 0; n--)
            {
                var position = random.Next(result.Count);
                var length = Math.Min(random.Next(1, 20), result.Count - position);
                switch (random.Next(6))
                {
                    case 0:
                        result[position] = (byte)random.Next(256);
                        break;
                    case 1:
                        result[position] ^= (byte)(1 << random.Next(8));
                        break;
                    case 2:
                        result.RemoveRange(position, length);
                        break;
                    case 3:
                        result.InsertRange(random.Next(result.Count), result.GetRange(position, length));
                        break;
                    case 4:
                        // A digit gives other numbers instead of broken syntax.
                        var digits = Enumerable.Range(0, result.Count).Where(i => result[i] >= '0' && result[i] <= '9').ToList();
                        if (digits.Count > 0)
                            result[digits[random.Next(digits.Count)]] = (byte)('0' + random.Next(10));
                        break;
                    default:
                        if (random.Next(10) == 0)
                            result.RemoveRange(position, result.Count - position);
                        break;
                }
            }

            return result.ToArray();
        }

        /// <summary>True when the archive was opened; then everything that a screen would do with it must work.</summary>
        private bool OpenAndUse()
        {
            var watch = Stopwatch.StartNew();
            var result = ParameterArchive.Open(ArchivePath);
            Assert.Equal(result.Value == null, result.Problems.Any(p => p.Severity == Severity.Error));
            foreach (var problem in result.Problems)
            foreach (var language in ProblemText.Languages)
                Assert.NotEmpty(ProblemText.Format(problem, language));
            if (result.Value != null)
                Use(result.Value);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
            return result.Value != null;
        }

        private static void Use(ParameterArchive archive)
        {
            var device = archive.Description;
            var converter = new ValueConverter(device);
            var evaluator = new ConditionEvaluator(device);
            var first = archive.Versions[0];
            foreach (var version in archive.Versions)
            {
                foreach (var item in device.Items)
                {
                    evaluator.Evaluate(item.WriteIf, version, item);
                    evaluator.Evaluate(item.VisibleIf, version, item);
                    var raw = version.Find(item.Key);
                    if (raw == null)
                        continue;
                    var display = converter.ToDisplay(item, raw, version);
                    Assert.NotNull(display.GetText("uk"));
                    converter.Check(item, raw, version);
                    if (display.Number != null)
                        converter.ToRaw(item, display.Number.Value, version);
                }

                VersionComparer.Compare(device, first, version);
                IdentityComparer.Compare(device, version.Device, version);
                ConnectionPlanner.FindSaved(device, version.Connection, Adapters);
                foreach (var definition in device.Interfaces.Where(d => d.Settings is ModbusRtuSettings))
                    Assert.True(new SearchPlan(device, definition, Adapters, version.Connection).GetAttempts().Take(100).All(a => a.Settings != null));
            }
        }
    }
}
