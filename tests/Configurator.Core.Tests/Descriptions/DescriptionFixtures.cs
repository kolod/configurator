using System;
using System.IO;
using System.Linq;
using System.Text;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Xunit;

namespace Configurator.Core.Tests.Descriptions
{
    internal static class DescriptionFixtures
    {
        public static string OutputFolder => Path.GetDirectoryName(new Uri(typeof(DescriptionFixtures).Assembly.CodeBase).LocalPath);

        public static string PathOf(params string[] parts) =>
            Path.Combine(new[] { OutputFolder, "Fixtures" }.Concat(parts).ToArray());

        public static string DeviceText(string name) => File.ReadAllText(PathOf("Devices", name));

        /// <summary>The text of a description of the repository.</summary>
        public static string FileText(string name) => File.ReadAllText(Path.Combine(OutputFolder, "devices", name));

        public static ReadResult<DeviceDescription> ReadText(string yaml) =>
            DescriptionReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(yaml)), "device.yaml");

        public static ReadResult<DeviceDescription> ReadFile(string path)
        {
            using (var stream = File.OpenRead(path))
                return DescriptionReader.Read(stream, Path.GetFileName(path));
        }

        /// <summary>A fixture device; it must have no problems at all.</summary>
        public static DeviceDescription Device(string name)
        {
            var result = ReadText(DeviceText(name));
            Assert.True(result.Problems.Count == 0, Describe(result));
            return result.Value;
        }

        public static string Describe(ReadResult<DeviceDescription> result) =>
            Environment.NewLine + string.Join(Environment.NewLine, result.Problems);
    }
}
