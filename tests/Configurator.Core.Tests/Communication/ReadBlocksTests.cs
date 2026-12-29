using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class ReadBlocksTests
    {
        private static IReadOnlyList<ReadBlock> Create(int maxRegisters, out IReadOnlyList<Item> unsupported) =>
            ReadBlocks.Create(DriveFixtures.Kept.Where(i => i.Access != Access.Write), DriveFixtures.Drive.Interfaces[0], maxRegisters, ReadBlocks.FindSecret(DriveFixtures.Drive, DriveFixtures.Drive.Interfaces[0]), out unsupported);

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(5)]
        [InlineData(12)]
        [InlineData(125)]
        public void ReadsEveryItemOnceWithoutGapsOrSplitValues(int maxRegisters)
        {
            var blocks = Create(maxRegisters, out var unsupported);
            var readable = DriveFixtures.Kept.Where(i => i.Access != Access.Write).ToList();
            var described = new HashSet<int>(readable.Where(i => DriveFixtures.Address(i).Area == ModbusArea.Holding)
                .SelectMany(i => Enumerable.Range(DriveFixtures.Address(i).Register, DriveFixtures.Count(i))));

            Assert.Equal(readable.Select(i => i.Key.ToString()).OrderBy(k => k),
                blocks.SelectMany(b => b.Items).Concat(unsupported).Select(i => i.Key.ToString()).OrderBy(k => k));
            Assert.All(unsupported, i => Assert.True(DriveFixtures.Address(i).Area != ModbusArea.Holding || DriveFixtures.Count(i) > maxRegisters));
            foreach (var block in blocks)
            {
                Assert.InRange(block.Count, 1, maxRegisters);
                Assert.All(Enumerable.Range(block.Register, block.Count), r => Assert.Contains(r, described));
                Assert.All(block.Units, u => Assert.True(u.Register >= block.Register && u.End <= block.Register + block.Count));
            }
        }

        [Fact]
        public void JoinsNeighboursAndKeepsSecretsAlone()
        {
            var blocks = Create(12, out var unsupported);
            Assert.Equal(new[] { "U0.02", "F0.24" }, unsupported.Select(i => i.Key.ToString()));
            var secret = blocks.Single(b => b.Items.Any(i => i.Key.ToString() == "F0.21"));
            Assert.Single(secret.Items);
            Assert.True(secret.Units[0].IsSecret);
            Assert.Equal(new[] { "F0.15", "F0.16", "F0.17", "F0.18", "F0.19" },
                blocks.Single(b => b.Register <= 0xF016 && b.Register + b.Count > 0xF016).Items.Select(i => i.Key.ToString()).Skip(2));
            Assert.True(blocks.Count < 60, blocks.Count.ToString());
        }

        [Fact]
        public void RegisterOfASecretIsSecretForEveryItem()
        {
            var text = DescriptionFixtures.DeviceText("drive.yaml") +
                       "  - { id: X, name: X, address: { modbus: { area: holding, register: 0xF01A } }, type: uint32, access: read }\n";
            var device = DescriptionFixtures.ReadText(text).Value;
            var blocks = ReadBlocks.Create(new[] { "F0.19", "F0.20", "F0.21", "F0.22", "X" }.Select(device.Find), device.Interfaces[0], 12, ReadBlocks.FindSecret(device, device.Interfaces[0]), out _);
            Assert.All(blocks.Where(b => b.Items.Any(i => i.Key.ToString() == "X" || i.Key.ToString() == "F0.21")),
                b => Assert.True(b.Units.Single().IsSecret));
        }

        [Fact]
        public void ItemWithoutAnAddressOnTheInterfaceIsUnsupported()
        {
            var device = DescriptionFixtures.Device("relay.yaml");
            ReadBlocks.Create(device.Items, device.Interfaces[0], 125, ReadBlocks.FindSecret(device, device.Interfaces[0]), out var unsupported);
            Assert.Contains("1-20", unsupported.Select(i => i.Key.ToString())); // a coil
        }
    }
}
