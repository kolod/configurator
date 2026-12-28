using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Archives
{
    /// <summary>Tests that measure time run alone.</summary>
    [CollectionDefinition(nameof(TimedTests), DisableParallelization = true)]
    public sealed class TimedTests
    {
    }

    [Collection(nameof(TimedTests))]
    public class ArchivePerformanceTests : TemporaryFolder
    {
        [Fact]
        public void LargeArchiveOpensInTwoSeconds()
        {
            var parameters = Enumerable.Range(0, 2000).Select(i => $"P{i / 100:D2}.{i % 100:D2} type: uint16, unit: V, display: {{ divisor: 10, decimals: 1 }}, max: 6000").ToArray();
            var yaml = Encoding.UTF8.GetBytes(Tests.Values.ValueFixtures.Text(parameters));
            var device = Tests.Values.ValueFixtures.Device(parameters);
            var random = new Random(1);
            var entries = Enumerable.Range(1, 50).Select(n => ($"values/{n:D4}.json", Encoding.UTF8.GetBytes(ArchiveFixtures.Write(
                new ValueVersion(device, ArchiveFixtures.Time, ValueOrigin.Device, "1",
                    device.Items.Where(i => i.Key.Number.StartsWith("P", StringComparison.Ordinal)).ToDictionary(i => i.Key, i => RawValue.FromInteger(random.Next(60001)))), device))));
            File.WriteAllBytes(ArchivePath, ArchiveFixtures.Zip(new[] { ("device.yaml", yaml) }.Concat(entries).ToArray()));

            // Other programs can only make it slower, so the best of three tells what the code needs.
            var best = Enumerable.Range(0, 3).Min(_ =>
            {
                var watch = Stopwatch.StartNew();
                var result = ParameterArchive.Open(ArchivePath);
                watch.Stop();
                Assert.Equal(50, result.Value.Versions.Count);
                Assert.Equal(2000, result.Value.Versions[49].Values.Count);
                return watch.Elapsed;
            });
            Assert.True(best < TimeSpan.FromSeconds(2), best.ToString());
        }
    }
}
