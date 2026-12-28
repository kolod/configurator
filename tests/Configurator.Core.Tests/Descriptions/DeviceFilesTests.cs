using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Configurator.Core.Problems;
using Xunit;

namespace Configurator.Core.Tests.Descriptions
{
    /// <summary>Checks every description in the devices folder; the failure text lists all problems.</summary>
    public class DeviceFilesTests
    {
        [Fact]
        public void EveryDeviceFileIsValid()
        {
            var folder = Path.Combine(DescriptionFixtures.OutputFolder, "devices");
            var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.yaml", SearchOption.AllDirectories) : new string[0];
            var messages = new List<string>();
            foreach (var file in files)
            {
                var result = DescriptionFixtures.ReadFile(file);
                messages.AddRange(result.Problems
                    .Where(p => p.Severity == Severity.Error || p.Code == ProblemCode.MissingEnglish)
                    .Select(p => p.ToString()));
                if (result.Value != null && result.Value.Device.Id != Path.GetFileNameWithoutExtension(file))
                    messages.Add($"{Path.GetFileName(file)}: the file name must be the device id {result.Value.Device.Id}");
            }

            Assert.True(messages.Count == 0, Environment.NewLine + string.Join(Environment.NewLine, messages));
        }
    }
}
