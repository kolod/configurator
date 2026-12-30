using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Workspaces;
using Xunit;
using static Configurator.Core.Tests.Workspaces.OnlineFixtures;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>The search as an operation of the workspace, and the previous session (research R-19, R-20).</summary>
    public class SearchTests : TemporaryFolder
    {
        private const string Rules = "  match: [ { parameter: \"F0.00\", equals: 22 } ]\n";

        private readonly SimulatedLines _lines = new SimulatedLines();
        private readonly SimulatedLine _line;
        private readonly Workspace _workspace;

        public SearchTests()
        {
            _line = _lines.Add("COM7");
            _lines.AddDrive(_line, DriveFixtures.Settings, "A");
            _lines.AddDrive(_line, At(3), "B");
            _workspace = Create(_lines);
        }

        private static string Unruled => DriveYaml.Replace("\r\n", "\n").Replace(Rules, "  probe: \"F0.00\"\n");

        private static ModbusRtuConnection At(int address) => new ModbusRtuConnection(38400, new SerialFrame('N', 1), address);

        private ProgramSettings Settings => ProgramSettings.Load(Path.Combine(Folder, "x.ini"));

        private SearchRequest Request(DescriptionEntry chosen = null, ProgramSettings settings = null)
        {
            var proposal = _workspace.GetProposal(settings, chosen);
            return new SearchRequest(proposal, proposal.Interface, _lines.Adapters);
        }

        private async Task<SearchResult> Search(SearchRequest request)
        {
            var searching = _workspace.Search(request);
            Assert.Equal(WorkspaceOperation.Searching, _workspace.Operation);
            Run(_workspace);
            var result = await searching;
            Assert.Equal((WorkspaceOperation.None, 0), (_workspace.Operation, _lines.OpenPorts));
            Assert.Null(_workspace.Progress);
            Assert.Empty(_lines.Writes);
            return result;
        }

        private async Task<ConnectResult> Connect(ConnectionRequest request)
        {
            var connecting = _workspace.Connect(request);
            Run(_workspace);
            return await connecting;
        }

        private ConnectionRequest To(DescriptionEntry description, string serial) =>
            ConnectionRequest.Direct(description, _workspace.FoundDevices.Single(d => d.Identity.Serial == serial).Attempt);

        private string Kinds => string.Join(" ", _workspace.FoundDevices.Select(d => d.Identity.Serial + ":" + d.Kind));

        /// <summary>A file of the device with this serial number, with or without its connection.</summary>
        private void WriteFile(string path, string yaml, ModbusRtuConnection settings, bool hasConnection = true)
        {
            var description = Describe(yaml).Description;
            using (var session = DeviceSession.Open(description, ConnectionAttempt.Manual(description.Interfaces[0], settings, _line.Adapter), null,
                default(System.Threading.CancellationToken), _lines.OpenLine, _lines.Clock).Session)
            {
                var read = DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1.0").Version;
                if (!hasConnection)
                    read = new ValueVersion(description, read.Created, read.Origin, read.Program, read.Values, read.Unread);
                Assert.True(ParameterArchive.Create(path, Encoding.UTF8.GetBytes(yaml), read).Succeeded);
            }

            _lines.Requests.Clear();
        }

        [Fact]
        public async Task TellsEveryDeviceWhileItGoesOn()
        {
            var entry = Describe(DriveYaml);
            var seen = new List<string>();
            _workspace.Changed += (sender, e) =>
            {
                if (e.Change == WorkspaceChange.Devices)
                    seen.Add(Kinds + " " + _workspace.Operation);
                if (e.Change == WorkspaceChange.Progress)
                    Assert.NotNull(_workspace.Progress.LongestRest);
            };
            var result = await Search(Request(entry));
            Assert.Equal((SearchEnd.Finished, 2), (result.End, result.DeviceCount));
            Assert.Equal(new[] { "A:Identified Searching", "A:Identified B:Identified Searching" }, seen);
            // Nothing else has changed.
            Assert.Equal(ConnectionState.Offline, _workspace.Connection);
            Assert.Null(_workspace.Rows);
            Assert.Null(_workspace.Description);
            Assert.NotEmpty(_workspace.Frames.GetFrames());

            Assert.True((await Connect(To(entry, "B"))).Succeeded);
            Assert.Equal(("B", ConnectionState.Online), (_workspace.Device.Serial, _workspace.Connection));
            Assert.True(_workspace.IsIdentified);
            Assert.Equal(MissingStep.Disconnect, _workspace.CanDo(WorkspaceCommand.Connect));
            await AssertRefused<InvalidOperationException>(() => _workspace.Search(Request()));
        }

        [Fact]
        public async Task ASearchAfterALossKeepsTheValuesAndTheState()
        {
            var entry = Describe(DriveYaml);
            await Connect(Direct(entry));
            _workspace.SetVisible(FindAll(_workspace, "F1.00"));
            Run(_workspace);
            _workspace.CheckAdapter(new AdapterInfo[0]);
            Run(_workspace);
            Assert.Equal(ConnectionState.Lost, _workspace.Connection);
            var rows = _workspace.Rows;
            var searching = _workspace.Search(Request());
            Assert.Equal((ConnectionState.Lost, WorkspaceOperation.Searching), (_workspace.Connection, _workspace.Operation));
            Assert.Equal(MissingStep.WaitForOperation, _workspace.CanDo(WorkspaceCommand.Disconnect));
            Run(_workspace);
            await searching;
            Assert.Equal(ConnectionState.Lost, _workspace.Connection);
            Assert.Same(rows, _workspace.Rows);
            Assert.Equal(RowState.Old, _workspace.Values.Get(OnlineFixtures.Find(_workspace, "F1.00")).State);
            Assert.Equal("A:Previous B:Identified", Kinds);
            Assert.True((await Connect(To(entry, "A"))).Succeeded);
        }

        [Fact]
        public async Task OnlyOneOperationAtATime()
        {
            var entry = Describe(DriveYaml);
            var request = Request(entry);
            var searching = _workspace.Search(request);
            foreach (var command in new[] { WorkspaceCommand.Open, WorkspaceCommand.Connect, WorkspaceCommand.Disconnect })
                Assert.Equal(MissingStep.WaitForOperation, _workspace.CanDo(command));
            await AssertRefused<InvalidOperationException>(() => _workspace.Search(request));
            await AssertRefused<InvalidOperationException>(() => _workspace.Connect(Direct(entry)));
            Run(_workspace);
            await searching;
            await AssertRefused<ArgumentNullException>(() => _workspace.Search(null));
        }

        [Fact]
        public async Task CanBeStoppedAndKeepsTheDevices()
        {
            _lines.OnRequest = number =>
            {
                if (_workspace.FoundDevices.Count == 1 && _workspace.CanDo(WorkspaceCommand.Cancel) == MissingStep.None)
                    _workspace.Cancel();
            };
            var result = await Search(Request(Describe(DriveYaml)));
            Assert.Equal((SearchEnd.Cancelled, 1), (result.End, result.DeviceCount));
            Assert.Equal("A:Identified", Kinds);
            // The next operation can be stopped too.
            _lines.OnRequest = number => { };
            var searching = _workspace.Search(Request(Describe(DriveYaml)));
            Assert.Empty(_workspace.FoundDevices);
            _workspace.Cancel();
            Assert.Equal(MissingStep.WaitForOperation, _workspace.CanDo(WorkspaceCommand.Cancel));
            Run(_workspace);
            Assert.Equal(SearchEnd.Cancelled, (await searching).End);
        }

        [Fact]
        public async Task ClosingTheProgramEndsTheSearch()
        {
            _lines.OnRequest = number =>
            {
                if (number == 5)
                    _workspace.Dispose();
            };
            var worker = (DeviceWorker)null;
            var searching = _workspace.Search(Request(Describe(DriveYaml)));
            worker = _workspace.Worker;
            while (worker.RunNext())
            {
            }

            Assert.Equal((5, 0), (_lines.Requests.Count, _lines.OpenPorts));
            await Task.Yield();
            Assert.False(searching.IsCompleted);
        }

        [Fact]
        public async Task TheListStaysAfterAFailureAndEndsWithAnotherDescription()
        {
            var entry = Describe(DriveYaml);
            await Search(Request(entry));
            _line.Failure = PortFailure.FromOpening(5);
            Assert.False((await Connect(To(entry, "A"))).Succeeded);
            Assert.Equal(2, _workspace.FoundDevices.Count);
            _workspace.GetProposal(null, Describe(DriveYaml));
            Assert.Equal(2, _workspace.FoundDevices.Count);
            _workspace.GetProposal(null, Describe("# another one\n" + DriveYaml));
            Assert.Empty(_workspace.FoundDevices);

            _line.Failure = null;
            await Search(Request(entry));
            WriteFile(ArchivePath, DriveYaml, At(3));
            await _workspace.Open(ArchivePath);
            Assert.Equal(2, _workspace.FoundDevices.Count);
            var other = Path.Combine(Folder, "other.dpar");
            WorkspaceFixtures.WritePanelFile(other);
            await _workspace.Open(other);
            Assert.Empty(_workspace.FoundDevices);
        }

        [Fact]
        public async Task ErrorsAreReportedAndNothingStaysOpen()
        {
            _lines.OnRequest = number => throw new InvalidDataException("unexpected");
            var searching = _workspace.Search(Request(Describe(DriveYaml)));
            Run(_workspace);
            await Assert.ThrowsAsync<InvalidDataException>(() => searching);
            Assert.Equal((WorkspaceOperation.None, 0), (_workspace.Operation, _lines.OpenPorts));
            _lines.OnRequest = number => { };
            Assert.Equal(2, (await Search(Request(Describe(DriveYaml)))).DeviceCount);
        }

        [Fact]
        public async Task ADeviceThatIsNotIdentifiedKeepsTheWarning()
        {
            var entry = Describe(Unruled);
            Assert.True(_workspace.IsIdentified);
            await Search(Request(entry));
            Assert.Equal("A:NotIdentified B:NotIdentified", Kinds);
            await Connect(To(entry, "A"));
            Assert.False(_workspace.IsIdentified);
            // Also after a loss and when connecting again.
            _workspace.CheckAdapter(new AdapterInfo[0]);
            Run(_workspace);
            Assert.False(_workspace.IsIdentified);
            await Connect(_workspace.LostRequest);
            Assert.False(_workspace.IsIdentified);
            var disconnecting = _workspace.Disconnect();
            Run(_workspace);
            await disconnecting;
            Assert.True(_workspace.IsIdentified);

            // Now it is the device of the previous session.
            await Search(Request(entry));
            Assert.Equal("A:Previous B:NotIdentified", Kinds);
            await Connect(To(entry, "A"));
            Assert.True(_workspace.IsIdentified);
            _workspace.CheckAdapter(new AdapterInfo[0]);
            Run(_workspace);
            await Connect(_workspace.LostRequest);
            Assert.True(_workspace.IsIdentified);
        }

        /// <summary>The list outlives the object of the description, which is read again from the file or the catalog.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ADeviceOfTheListCanBeConnectedAgainWithoutAnotherSearch(bool hasFile)
        {
            var entry = Describe(Unruled);
            await Search(Request(entry));
            await Connect(To(entry, "A"));
            var disconnecting = _workspace.Disconnect();
            Run(_workspace);
            await disconnecting;
            if (hasFile)
            {
                WriteFile(ArchivePath, Unruled, DriveFixtures.Settings);
                await _workspace.Open(ArchivePath);
            }

            var proposal = _workspace.GetProposal(null, Describe(Unruled));
            Assert.NotSame(entry.Description, proposal.Description.Description);
            // Meanwhile it is the device of the previous session.
            Assert.Equal("A:Previous B:NotIdentified", Kinds);
            Assert.True((await Connect(To(proposal.Description, "A"))).Succeeded);
            Assert.True(_workspace.IsIdentified);
        }

        [Fact]
        public async Task AnotherDeviceInThePlaceOfThePreviousOneIsNotIdentified()
        {
            var entry = Describe(Unruled);
            await Connect(Direct(entry));
            var disconnecting = _workspace.Disconnect();
            Run(_workspace);
            await disconnecting;
            await Search(Request(entry));
            var request = To(entry, "A");
            DriveFixtures.SetText(_line.Devices[0], "F0.02", "C");
            await Connect(request);
            Assert.False(_workspace.IsIdentified);
        }

        /// <summary>The search does not replace the confirmation of the model (feature 002).</summary>
        [Fact]
        public async Task ARestoreStillNeedsTheConfirmationOfTheModel()
        {
            WriteFile(ArchivePath, Unruled.Replace("  model: \"F0.00\"\n", "").Replace("  serial: \"F0.02\"\n", ""), DriveFixtures.Settings);
            await _workspace.Open(ArchivePath);
            await Search(Request());
            await Connect(ConnectionRequest.Direct(_workspace.GetProposal(null).Description, _workspace.FoundDevices[0].Attempt));
            Assert.False(_workspace.IsIdentified);
            var planning = _workspace.PlanRestore("1.0");
            Run(_workspace);
            Assert.Contains(Decision.ModelConfirmed, (await planning).NeededDecisions);
        }

        [Fact]
        public async Task ThePreviousSessionIsThatOfTheFileThenTheLastOneThenTheRememberedOne()
        {
            var entry = Describe(DriveYaml);
            var settings = Settings;
            Assert.Null(_workspace.GetProposal(settings, entry).Saved);
            Assert.NotNull(_workspace.GetProposal(null, entry).Interface);

            // The settings file: only with the identifier of the description.
            (settings.Port, settings.Connection) = ("COM4", At(8));
            Assert.Null(_workspace.GetProposal(settings, entry).Saved);
            settings.Device = new LastDevice("example.other", "22", "X");
            Assert.Null(_workspace.GetProposal(settings, entry).Saved);
            settings.Device = new LastDevice("example.drive22", "22", "X");
            AssertPrevious("COM4", 8, "X");

            // An attempt that fails says nothing about a device.
            _line.Failure = PortFailure.FromOpening(5);
            await Connect(Direct(entry, At(3)));
            _line.Failure = null;
            AssertPrevious("COM4", 8, "X");
            await Connect(Direct(entry, At(3)));
            var disconnecting = _workspace.Disconnect();
            Run(_workspace);
            await disconnecting;
            AssertPrevious("COM7", 3, "B");
            // It counts only for the same bytes, unlike the settings file.
            entry = Describe("# another one\n" + DriveYaml);
            AssertPrevious("COM4", 8, "X");

            entry = null;
            var without = Path.Combine(Folder, "without.dpar");
            WriteFile(without, DriveYaml, DriveFixtures.Settings, false);
            await _workspace.Open(without);
            AssertPrevious("COM7", 3, "B");
            WriteFile(ArchivePath, DriveYaml, DriveFixtures.Settings);
            await _workspace.Open(ArchivePath);
            AssertPrevious("COM7", 1, "A");
            // Whoever opens the file of A after working at B expects A.
            await Search(Request(settings: settings));
            Assert.Equal("A:Previous B:Identified", Kinds);

            void AssertPrevious(string port, int address, string serial)
            {
                var proposal = _workspace.GetProposal(settings, entry);
                Assert.Equal((port, At(address), serial, "22"),
                    (proposal.Saved.Adapter.LastPort, (ModbusRtuConnection)proposal.Saved.Settings, proposal.SavedDevice.Serial, proposal.SavedDevice.Model));
                Assert.Same(proposal.Interfaces[0], proposal.Interface);
            }
        }

        [Fact]
        public async Task TimeoutAndRepetitionsAreKeptForTheDescription()
        {
            var entry = Describe(DriveYaml);
            var proposal = _workspace.GetProposal(null, entry);
            Assert.Equal(((int?)null, 2), (proposal.Options.TimeoutMs, proposal.Options.Repetitions));
            await Search(new SearchRequest(proposal, proposal.Interface, _lines.Adapters, address: 1, options: new SessionOptions(300, 1)));
            proposal = _workspace.GetProposal(null, entry);
            Assert.Equal((300, 1), (proposal.Options.TimeoutMs, proposal.Options.Repetitions));
            Assert.Null(_workspace.GetProposal(null, Describe("# another one\n" + DriveYaml)).Options.TimeoutMs);
            Assert.Throws<ArgumentNullException>(() => _workspace.GetProposal(null));
        }

        [Fact]
        public async Task TheRequestMustHaveTheDescriptionOfTheFile()
        {
            WriteFile(ArchivePath, DriveYaml, DriveFixtures.Settings);
            var other = Describe("# another one\n" + DriveYaml);
            var request = Request(other);
            await _workspace.Open(ArchivePath);
            await AssertRefused<ArgumentException>(() => _workspace.Search(request));
            Assert.Equal(WorkspaceOperation.None, _workspace.Operation);
        }
    }
}
