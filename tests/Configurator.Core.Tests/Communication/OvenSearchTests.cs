using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>The search by base addresses, and the whole way through the workspace (story 3 of feature 005).</summary>
    public class OvenSearchTests
    {
        private readonly SimulatedLines _lines = new SimulatedLines();
        private readonly SimulatedLine _line;

        public OvenSearchTests() => _line = _lines.Add(DriveFixtures.Adapter);

        private static DescriptionEntry Description => OnlineFixtures.Describe(Descriptions.DescriptionFixtures.FileText("aqteck.tpm138-oven.yaml"));

        private SearchRequest Request(int? address = null, int? baudRate = null)
        {
            var proposal = new ConnectionProposal(Description, new PreviousSession[0], null);
            return new SearchRequest(proposal, proposal.Interface, _lines.Adapters, baudRate, null, address);
        }

        private List<FoundDevice> Find(SearchRequest request)
        {
            var found = new List<FoundDevice>();
            var result = DeviceFinder.Find(request, found.Add, null, default(System.Threading.CancellationToken), _lines.OpenLine, _lines.Clock);
            Assert.Equal(SearchEnd.Finished, result.End);
            Assert.Empty(_lines.Writes);
            return found;
        }

        [Fact]
        public void FactorySettingsAreFoundAtOnce()
        {
            _line.Devices.Add(OvenFixtures.Create(clock: _lines.Clock));
            var time = TimeSpan.MaxValue;
            DeviceFinder.Find(Request(), d => time = _lines.Clock.Elapsed, null, default(System.Threading.CancellationToken), _lines.OpenLine, _lines.Clock);
            Assert.InRange(time.TotalSeconds, 0, 5); // SC-005
            Assert.Equal(OvenFixtures.Settings, _lines.Requests[0].Settings);
        }

        [Fact]
        public void DeviceWithEightChannelsIsFoundOnce()
        {
            _line.Devices.Add(OvenFixtures.Create(OvenFixtures.Connection(16, 19200), _lines.Clock));
            _line.Devices.Add(OvenFixtures.Create(OvenFixtures.Connection(248, 19200), _lines.Clock));
            var found = Find(Request(baudRate: 19200));
            Assert.Equal(new[] { 16, 248 }, found.Select(f => ((SerialConnection)f.Attempt.Settings).Address));
            Assert.All(found, f => Assert.Equal(("TRM138M", "V0.05", DeviceKind.Identified), (f.Identity.Model, f.Identity.Firmware, f.Kind)));
            Assert.All(_lines.Requests, r => Assert.Equal(0, r.Settings.Address % 8));
            Assert.Equal(32, _lines.Requests.Select(r => r.Settings.Address).Distinct().Count());
        }

        [Fact]
        public void OtherAddressesAreNotSearched()
        {
            Assert.Throws<ArgumentException>(() => Request(17));
            Assert.Throws<ArgumentException>(() => Request(255));
            Assert.Equal(16, Request(16).Address);
            Assert.Empty(_lines.Requests);
        }

        [Fact]
        public async Task WorkspaceShowsAndWritesTheDecimalPoint()
        {
            var device = OvenFixtures.Create(OvenFixtures.Connection(16), _lines.Clock);
            device.Set("C.SP", 0, true, 0x1A);
            _line.Devices.Add(device);
            using (var workspace = OnlineFixtures.Create(_lines))
            {
                await OnlineFixtures.Connect(workspace, OnlineFixtures.Direct(Description, device.Connection));
                var row = workspace.Rows.Reveal(Archives.ArchiveFixtures.Key("C.SP[1]"));
                workspace.SetVisible(new[] { row });
                OnlineFixtures.Run(workspace);
                Assert.Equal("1.0", workspace.Values.Get(row).Text.Replace(',', '.'));
                Assert.False(workspace.SetValue(row, "1234.5").IsAccepted);

                var planning = workspace.PlanChange(row, workspace.SetValue(row, "155.0").ToWrite);
                OnlineFixtures.Run(workspace);
                var plan = await planning;
                Assert.Empty(_lines.Writes);
                var writing = workspace.Execute(ChangeFixtures.Confirm(plan));
                OnlineFixtures.Run(workspace);
                Assert.Equal(WriteState.Written, (await writing).Results.Single().State);
                Assert.Equal("155.0", workspace.Values.Get(row).Text.Replace(',', '.'));
                Assert.Equal(new byte[] { 0x16, 0x0E }, device.Get("C.SP"));
            }
        }
    }
}
