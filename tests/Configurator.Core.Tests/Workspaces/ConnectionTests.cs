using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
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
    /// <summary>"States of the connection" in data-model.md (FR-014, FR-018, FR-019, FR-021).</summary>
    public class ConnectionTests : TemporaryFolder
    {
        private readonly SimulatedDevice _device = DriveFixtures.Create();

        /// <summary>Connected without a file; one row has been read.</summary>
        private async Task<Workspace> ConnectAndRead()
        {
            var workspace = Create(_device);
            await Connect(workspace);
            workspace.SetVisible(FindAll(workspace, "F1.00"));
            Run(workspace);
            return workspace;
        }

        private async Task<Workspace> OpenDrive(bool connect = true)
        {
            WriteDriveFile(ArchivePath, _device);
            var workspace = Create(_device);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            if (connect)
                await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            return workspace;
        }

        private void AssertReleased()
        {
            Assert.Equal(0, _device.OpenPorts);
            // SC-003.
            Assert.Empty(_device.Writes);
        }

        private string CopyWith(string name, Func<string, string> change)
        {
            var path = Path.Combine(Folder, name);
            WriteDriveFile(path, _device, change(DriveYaml));
            return path;
        }

        [Fact]
        public async Task ConnectsWithoutAFileAndDisconnects()
        {
            var workspace = await ConnectAndRead();
            Assert.Null(workspace.File);
            Assert.Equal("example.drive22", workspace.Description.Device.Id);
            Assert.Equal(("22", "SN-0042", "COM7"), (workspace.Device.Model, workspace.Device.Serial, workspace.Attempt.Adapter.Port));
            Assert.Equal(1, _device.OpenPorts);
            Assert.NotEmpty(workspace.Frames.GetFrames());

            var changes = WorkspaceChange.None;
            workspace.Changed += (sender, e) => changes |= e.Change;
            var disconnecting = workspace.Disconnect();
            Assert.Equal(WorkspaceOperation.Disconnecting, workspace.Operation);
            Assert.Same(disconnecting, workspace.Disconnect());
            Assert.Equal(MissingStep.WaitForOperation, workspace.CanDo(WorkspaceCommand.Disconnect));
            Run(workspace);
            await disconnecting;
            Assert.Equal(ConnectionState.Offline, workspace.Connection);
            Assert.Null(workspace.Rows);
            Assert.Null(workspace.Device);
            Assert.True(changes.HasFlag(WorkspaceChange.Rows | WorkspaceChange.Connection));
            // The record can still be read.
            Assert.Equal(MissingStep.None, workspace.CanDo(WorkspaceCommand.ShowFrames));
            Assert.Equal(MissingStep.Connect, workspace.CanDo(WorkspaceCommand.Disconnect));
            await workspace.Disconnect();
            AssertReleased();
        }

        [Fact]
        public async Task GoingOfflineShowsTheFileAgain()
        {
            var workspace = await OpenDrive();
            var rows = workspace.Rows;
            var inFile = workspace.Version.Find(Find(workspace, "F1.00").Key);
            DriveFixtures.Set(_device, "F1.00", 99);
            Assert.Equal(RowState.NotRead, workspace.Values.Get(Find(workspace, "F1.00")).State);
            workspace.SetVisible(FindAll(workspace, "F1.00"));
            Run(workspace);
            Assert.Equal(9.9m.ToString(), TextOf(workspace, "F1.00"));
            var disconnecting = workspace.Disconnect();
            Run(workspace);
            await disconnecting;
            Assert.Same(rows, workspace.Rows);
            Assert.Equal(inFile, workspace.Values.Source.Find(Find(workspace, "F1.00").Key));
            Assert.Equal(RowState.Normal, workspace.Values.Get(Find(workspace, "F1.01")).State);
            AssertReleased();
        }

        [Fact]
        public async Task AFailureLeavesTheStateAsItWas()
        {
            var workspace = Create(_device);
            _device.OpenFailure = PortFailure.FromOpening(5);
            var connecting = workspace.Connect(Direct(Describe(DriveYaml)));
            Run(workspace);
            var result = await connecting;
            Assert.False(result.Succeeded || result.IsCancelled);
            Assert.Equal(PortFailureKind.AccessDenied, result.Failure.PortFailure.Kind);
            Assert.NotEmpty(result.GetText("uk"));
            Assert.Equal((ConnectionState.Offline, WorkspaceOperation.None), (workspace.Connection, workspace.Operation));

            _device.OpenFailure = null;
            _device.IsAbsent = true;
            connecting = workspace.Connect(Direct(Describe(DriveYaml)));
            Run(workspace);
            Assert.Equal(ExchangeKind.NoAnswer, (await connecting).Failure.Kind);
            Assert.NotEmpty(workspace.Frames.GetFrames());
            Assert.Null(workspace.Rows);
            AssertReleased();
        }

        [Fact]
        public async Task TimeoutAndRepetitionsArePassedOn()
        {
            var workspace = Create(_device);
            _device.IsAbsent = true;
            var connecting = workspace.Connect(Direct(Describe(DriveYaml), options: new SessionOptions(200, 4)));
            Assert.True(workspace.Worker.RunNext());
            await connecting;
            Assert.Equal(5, _device.Requests.TakeWhile(r => r.ToString() == _device.Requests[0].ToString()).Count());
            var gap = _device.Requests[1].Time - _device.Requests[0].Time;
            Assert.True(gap >= TimeSpan.FromMilliseconds(200) && gap < TimeSpan.FromMilliseconds(350), gap.ToString());
        }

        [Fact]
        public async Task ValuesFromBeforeALossAreOld()
        {
            var workspace = await ConnectAndRead();
            _device.RemovedAfter = _device.Requests.Count;
            workspace.SetVisible(FindAll(workspace, "F1.00", "F1.01"));
            Run(workspace);
            Assert.Equal(ConnectionState.Lost, workspace.Connection);
            Assert.Equal(PortFailureKind.Removed, workspace.LossReason.PortFailure.Kind);
            Assert.Equal(RowState.Old, workspace.Values.Get(Find(workspace, "F1.00")).State);
            Assert.Equal(RowState.NotRead, workspace.Values.Get(Find(workspace, "F1.01")).State);
            Assert.Equal("SN-0042", workspace.Device.Serial);
            Assert.Equal(MissingStep.Connect, workspace.CanDo(WorkspaceCommand.ReadAgain));
            Assert.Equal(MissingStep.None, workspace.CanDo(WorkspaceCommand.Connect));
            // Scrolling does not ask for anything.
            workspace.SetVisible(FindAll(workspace, "F1.02"));
            Assert.Equal(RowState.NotRead, workspace.Values.Get(Find(workspace, "F1.02")).State);

            await workspace.Disconnect();
            Assert.Equal(ConnectionState.Offline, workspace.Connection);
            AssertReleased();
        }

        [Fact]
        public async Task ConnectingAgainReadsEverythingAgain()
        {
            var workspace = await ConnectAndRead();
            workspace.SetVisible(FindAll(workspace, "F1.05"));
            Run(workspace);
            _device.IsAbsent = true;
            workspace.SetVisible(FindAll(workspace, "F1.10", "F1.12", "F1.14", "F1.16"));
            Run(workspace);
            Assert.Equal(ConnectionState.Lost, workspace.Connection);

            // A failure keeps the old values.
            var connecting = workspace.Connect(workspace.LostRequest);
            Assert.Equal(ConnectionState.Connecting, workspace.Connection);
            Run(workspace);
            Assert.False((await connecting).Succeeded);
            Assert.Equal(ConnectionState.Lost, workspace.Connection);
            Assert.Equal(RowState.Old, workspace.Values.Get(Find(workspace, "F1.00")).State);

            _device.IsAbsent = false;
            DriveFixtures.Set(_device, "F1.00", 42);
            workspace.SetVisible(FindAll(workspace, "F1.00"));
            await Connect(workspace, workspace.LostRequest);
            Assert.Null(workspace.LossReason);
            Assert.Equal(4.2m.ToString(), TextOf(workspace, "F1.00"));
            Assert.Equal(RowState.Normal, workspace.Values.Get(Find(workspace, "F1.00")).State);
            Assert.Equal(RowState.Old, workspace.Values.Get(Find(workspace, "F1.05")).State);
        }

        [Fact]
        public async Task AnotherDeviceAfterConnectingAgainHasNoOldValues()
        {
            var workspace = await ConnectAndRead();
            workspace.CheckAdapter(new[] { DriveFixtures.Adapter });
            Run(workspace);
            Assert.Equal(ConnectionState.Online, workspace.Connection);
            workspace.CheckAdapter(new AdapterInfo[0]);
            Run(workspace);
            Assert.Equal(ConnectionState.Lost, workspace.Connection);
            Assert.Equal(PortFailureKind.Removed, workspace.LossReason.PortFailure.Kind);

            _device.Registers[DriveFixtures.Address(DriveFixtures.Drive.Find("F0.02")).Register] ^= 1;
            workspace.SetVisible(FindAll(workspace, "F1.01"));
            await Connect(workspace, workspace.LostRequest);
            Assert.NotEqual("SN-0042", workspace.Device.Serial);
            Assert.Equal(RowState.NotRead, workspace.Values.Get(Find(workspace, "F1.00")).State);
            Assert.Equal(RowState.Normal, workspace.Values.Get(Find(workspace, "F1.01")).State);
        }

        [Fact]
        public async Task TellsWhatDiffersFromTheDescriptionAndTheFile()
        {
            var workspace = await OpenDrive();
            Assert.Equal(IdentityState.Match, workspace.CompareDevice().State);
            var disconnecting = workspace.Disconnect();
            Run(workspace);
            await disconnecting;
            Assert.Null(workspace.CompareDevice());

            DriveFixtures.Set(_device, "F0.00", 30);
            _device.Registers[DriveFixtures.Address(DriveFixtures.Drive.Find("F0.02")).Register] ^= 1;
            await Connect(workspace, Direct(workspace.GetProposal(null).Description));
            var result = workspace.CompareDevice();
            Assert.Equal(IdentityState.Mismatch, result.State);
            Assert.Equal(new[] { IdentityProperty.Rule, IdentityProperty.Model, IdentityProperty.Serial },
                result.Checks.Where(c => c.State == IdentityState.Mismatch).Select(c => c.Property));
        }

        [Fact]
        public async Task ShowsTheFileAndTheDevice()
        {
            var workspace = await OpenDrive();
            Assert.Throws<ArgumentOutOfRangeException>(() => workspace.SelectVersion(9));
            DriveFixtures.Set(_device, "F1.00", 99);
            workspace.Show(WorkspaceDisplay.FileAndDevice);
            workspace.SetVisible(FindAll(workspace, "F1.00", "F1.01", "U0.01"));
            Assert.Equal((RowState.Waiting, RowResult.NotComparable), (workspace.Values.Get(Find(workspace, "F1.00")).Second.State, workspace.Values.Get(Find(workspace, "F1.00")).Result));
            Run(workspace);
            var value = workspace.Values.Get(Find(workspace, "F1.00"));
            Assert.Equal((9.9m.ToString(), RowResult.Different), (value.Second.Text, value.Result));
            Assert.NotEqual(value.Text, value.Second.Text);
            Assert.Equal(RowResult.Equal, workspace.Values.Get(Find(workspace, "F1.01")).Result);
            Assert.Equal(RowResult.None, workspace.Values.Get(Find(workspace, "U0.01")).Result);
            Assert.Equal(RowResult.NotComparable, workspace.Values.Get(Find(workspace, "F1.05")).Result);

            workspace.Show(WorkspaceDisplay.Values);
            Assert.Null(workspace.Values.Get(Find(workspace, "F1.00")).Second);
            workspace.Show(WorkspaceDisplay.FileAndDevice);
            var disconnecting = workspace.Disconnect();
            Run(workspace);
            await disconnecting;
            Assert.Equal(WorkspaceDisplay.Values, workspace.Display);
            Assert.Throws<InvalidOperationException>(() => workspace.Show(WorkspaceDisplay.FileAndDevice));
        }

        [Fact]
        public async Task AFileWithTheSameDescriptionKeepsTheConnection()
        {
            var workspace = await ConnectAndRead();
            WriteDriveFile(ArchivePath, _device);
            Assert.True((await workspace.Open(ArchivePath)).Succeeded);
            Assert.Equal(ConnectionState.Online, workspace.Connection);
            Assert.Equal(RowState.Normal, workspace.Values.Get(Find(workspace, "F1.00")).State);
            workspace.SetVisible(FindAll(workspace, "F1.01"));
            Run(workspace);
            Assert.Equal(RowState.Normal, workspace.Values.Get(Find(workspace, "F1.01")).State);

            // Connecting again works with the description of the first connection.
            workspace.CheckAdapter(new AdapterInfo[0]);
            Run(workspace);
            await Connect(workspace, workspace.LostRequest);
            Assert.Equal(1, _device.OpenPorts);
        }

        [Theory]
        [InlineData("revision")]
        [InlineData("comment")]
        [InlineData("device")]
        public async Task AFileWithAnotherDescriptionNeedsTheConsentOfTheUser(string difference)
        {
            var other = CopyWith("other.dpar", y => difference == "revision" ? y.Replace("revision: 1", "revision: 2") :
                difference == "comment" ? "# note\n" + y : y.Replace("example.drive22", "example.drive23"));
            var workspace = await OpenDrive();
            var file = workspace.File;
            var refused = workspace.Open(other);
            // It must not wait for the device to be disconnected.
            Assert.Same(refused, await Task.WhenAny(refused, Task.Delay(20000)));
            var result = await refused;
            Assert.True(result.MustDisconnect);
            Assert.False(result.Succeeded);
            Assert.Same(file, workspace.File);
            Assert.Equal((ConnectionState.Online, WorkspaceOperation.None), (workspace.Connection, workspace.Operation));

            var opening = workspace.Open(other, true);
            while (!opening.IsCompleted)
            {
                Run(workspace);
                await Task.Delay(1);
            }

            Assert.True((await opening).Succeeded);
            Assert.Equal(ConnectionState.Offline, workspace.Connection);
            Assert.NotSame(file, workspace.File);
            Assert.Equal(RowState.Normal, workspace.Values.Get(Find(workspace, "F1.00")).State);
            AssertReleased();
        }

        [Fact]
        public async Task AfterALossAnotherFileNeedsNoConsent()
        {
            var other = CopyWith("other.dpar", y => "# note\n" + y);
            var workspace = await OpenDrive();
            workspace.CheckAdapter(new AdapterInfo[0]);
            Run(workspace);
            Assert.True((await workspace.Open(other)).Succeeded);
            Assert.Equal(ConnectionState.Offline, workspace.Connection);
        }

        [Fact]
        public async Task TheRequestMustHaveTheDescriptionOfTheFile()
        {
            var workspace = await OpenDrive(false);
            await AssertRefused<ArgumentException>(() => workspace.Connect(Direct(Describe("# note\n" + DriveYaml))));
            Assert.Equal(WorkspaceOperation.None, workspace.Operation);
            await Connect(workspace);
        }

        [Fact]
        public async Task SearchesTheDevice()
        {
            _device.Connection = new ModbusRtuConnection(9600, new SerialFrame('E', 1), 3);
            var workspace = Create(_device);
            var attempts = new List<ConnectionAttempt>();
            workspace.Changed += (sender, e) =>
            {
                if (e.Change == WorkspaceChange.Progress)
                    attempts.Add(workspace.Progress.Attempt);
            };
            var connecting = workspace.Connect(ConnectionRequest.Search(Describe(DriveYaml), null, new[] { DriveFixtures.Adapter }));
            Run(workspace);
            var result = await connecting;
            Assert.True(result.Succeeded);
            Assert.True(attempts.Count > 100);
            Assert.Equal(_device.Connection, workspace.Attempt.Settings);
            Assert.Null(workspace.Progress);
            // Connecting again goes straight to what was found.
            workspace.CheckAdapter(new AdapterInfo[0]);
            Run(workspace);
            Assert.Equal(_device.Connection, workspace.LostRequest.Attempt.Settings);
        }

        [Fact]
        public async Task ASearchTellsWhyNothingWasFound()
        {
            var workspace = Create(_device);
            var entry = Describe(DriveYaml);
            var connecting = workspace.Connect(ConnectionRequest.Search(entry, null, new AdapterInfo[0]));
            Run(workspace);
            var result = await connecting;
            Assert.Equal(FindEnd.NoPort, result.SearchEnd);
            Assert.NotEmpty(result.GetText("en"));

            _device.OpenFailure = PortFailure.FromOpening(5);
            connecting = workspace.Connect(ConnectionRequest.Search(entry, null, new[] { DriveFixtures.Adapter }));
            Run(workspace);
            Assert.Contains("COM7: ", (await connecting).GetText("en"));
            AssertReleased();
        }

        /// <summary>Whatever is running ends with the present request, and the port is free.</summary>
        [Theory]
        [InlineData("connecting")]
        [InlineData("search")]
        [InlineData("reading")]
        [InlineData("silence")]
        [InlineData("connected at the last moment")]
        public async Task CanBeDisconnectedAtAnyTime(string moment)
        {
            var workspace = Create(_device);
            Task<ConnectResult> connecting = null;
            Task disconnecting = null;
            if (moment == "reading" || moment == "silence")
            {
                await Connect(workspace);
                workspace.SetVisible(workspace.Rows.Rows.Take(40));
            }
            else
            {
                var entry = Describe(DriveYaml);
                connecting = workspace.Connect(moment == "search" ? ConnectionRequest.Search(entry, null, new[] { DriveFixtures.Adapter }) : Direct(entry));
            }

            _device.Requests.Clear();
            _device.IsAbsent = moment == "search" || moment == "silence";
            _device.OnRequest = number =>
            {
                // The device tells everything about itself in the first answer.
                if (number == (moment == "connecting" ? 1 : 2))
                    disconnecting = workspace.Disconnect();
            };
            if (moment == "connected at the last moment")
                disconnecting = workspace.Disconnect();
            Run(workspace);
            Assert.NotNull(disconnecting);
            await disconnecting;
            Assert.True(_device.Requests.Count <= 2, _device.Requests.Count.ToString());
            Assert.Equal((ConnectionState.Offline, WorkspaceOperation.None), (workspace.Connection, workspace.Operation));
            if (connecting != null)
                Assert.True((await connecting).IsCancelled);
            AssertReleased();
        }

        [Fact]
        public async Task CancellingConnectingKeepsTheValuesFromBefore()
        {
            var workspace = await ConnectAndRead();
            workspace.CheckAdapter(new AdapterInfo[0]);
            Run(workspace);
            var connecting = workspace.Connect(workspace.LostRequest);
            workspace.Cancel();
            Assert.Equal(MissingStep.WaitForOperation, workspace.CanDo(WorkspaceCommand.Cancel));
            Run(workspace);
            Assert.True((await connecting).IsCancelled);
            Assert.Equal(ConnectionState.Lost, workspace.Connection);
            Assert.Equal(RowState.Old, workspace.Values.Get(Find(workspace, "F1.00")).State);
            await Connect(workspace, workspace.LostRequest);
        }

        [Fact]
        public async Task ProposesTheConnectionOfTheFile()
        {
            var workspace = await OpenDrive(false);
            var settings = ProgramSettings.Load(Path.Combine(Folder, "x.ini"));
            settings.Port = "COM1";
            settings.Connection = new ModbusRtuConnection(19200, new SerialFrame('N', 1), 9);
            var proposal = workspace.GetProposal(settings);
            // The adapter of the fixture has no serial number: it is not certain which one it was.
            Assert.NotNull(proposal.Saved);
            Assert.Null(proposal.FindSaved(new[] { DriveFixtures.Adapter }));
            Assert.Equal((DriveFixtures.Settings, (string)null), (proposal.Settings, proposal.Port));
            Assert.False(proposal.IsRepeated);

            // After an attempt its settings come first.
            _device.IsAbsent = true;
            var other = new ModbusRtuConnection(9600, new SerialFrame('E', 1), 5);
            var connecting = workspace.Connect(Direct(proposal.Description, other, new SessionOptions(300, 1), new AdapterInfo("COM9", null, null, null)));
            Run(workspace);
            await connecting;
            proposal = workspace.GetProposal(settings);
            Assert.True(proposal.IsRepeated);
            Assert.Equal((other, "COM9", 300, 1), (proposal.Settings, proposal.Port, proposal.Options.TimeoutMs, proposal.Options.Repetitions));
        }

        [Fact]
        public async Task RecognisesTheAdapterOfTheFileByItsSerialNumber()
        {
            var known = new AdapterInfo("COM12", "A10XYZ12", "0403", "6001");
            using (var session = DriveFixtures.TryOpen(_device, attempt: ConnectionAttempt.Manual(DriveFixtures.Drive.Interfaces[0], DriveFixtures.Settings, known)).Session)
                Assert.True(ParameterArchive.Create(ArchivePath, Encoding.UTF8.GetBytes(DriveYaml), DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1").Version).Succeeded);
            var workspace = Create(_device);
            await workspace.Open(ArchivePath);
            var proposal = workspace.GetProposal(null);
            var moved = new AdapterInfo("COM3", "A10XYZ12", "0403", "6001");
            var saved = proposal.FindSaved(new[] { DriveFixtures.Adapter, moved });
            Assert.Equal(("COM3", true), (saved.Adapter.Port, saved.IsSaved));
            Assert.Null(proposal.FindSaved(new AdapterInfo[0]));
            await Connect(workspace, ConnectionRequest.Direct(proposal.Description, saved));
        }

        [Fact]
        public void WithoutAFileTheRememberedSettingsAreProposed()
        {
            var workspace = Create(_device);
            var entry = Describe(DriveYaml);
            var settings = ProgramSettings.Load(Path.Combine(Folder, "x.ini"));
            Assert.Throws<ArgumentNullException>(() => workspace.GetProposal(settings));
            Assert.Equal((DriveFixtures.Settings, (string)null), (workspace.GetProposal(settings, entry).Settings, workspace.GetProposal(settings, entry).Port));
            settings.Port = "COM5";
            settings.Connection = new ModbusRtuConnection(9600, new SerialFrame('N', 1), 7);
            Assert.Equal((settings.Connection, "COM5"), (workspace.GetProposal(settings, entry).Settings, workspace.GetProposal(settings, entry).Port));
        }

        [Fact]
        public async Task AnUnexpectedErrorEndsTheConnectionAndIsReported()
        {
            var workspace = await ConnectAndRead();
            _device.OnRequest = number => throw new InvalidDataException("unexpected");
            workspace.SetVisible(FindAll(workspace, "F1.01"));
            Assert.Throws<InvalidDataException>(() => Run(workspace));
            Assert.Equal(ConnectionState.Lost, workspace.Connection);
            Assert.Equal(RowState.Old, workspace.Values.Get(Find(workspace, "F1.00")).State);

            var connecting = workspace.Connect(workspace.LostRequest);
            Run(workspace);
            await Assert.ThrowsAsync<InvalidDataException>(() => connecting);
            Assert.Equal((ConnectionState.Lost, WorkspaceOperation.None), (workspace.Connection, workspace.Operation));
            AssertReleased();
        }

        /// <summary>The same with the thread of the program; the results come to the thread that asked.</summary>
        [Fact]
        public void TheThreadOfTheDeviceDoesTheSteps()
        {
            var messages = new BlockingCollection<Action>();
            var failure = Record.Exception(() => Task.Run(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new QueueContext(messages));
                var thread = Thread.CurrentThread.ManagedThreadId;
                var device = 0;
                _device.OnRequest = number => device = Thread.CurrentThread.ManagedThreadId;
                using (var workspace = Create(_device, true))
                {
                    workspace.Changed += (sender, e) => Assert.Equal(thread, Thread.CurrentThread.ManagedThreadId);
                    var connecting = workspace.Connect(Direct(Describe(DriveYaml)));
                    Pump(() => connecting.IsCompleted);
                    Assert.True(connecting.Result.Succeeded);
                    Assert.NotEqual(thread, device);
                    var rows = workspace.Rows.Rows.Where(r => r.Key != null).Take(25).ToList();
                    workspace.SetVisible(rows);
                    Pump(() => rows.All(r => workspace.Values.Get(r).State != RowState.Waiting));
                    workspace.SetVisible(FindAll(workspace, "F1.30"));
                    Pump(() => workspace.Values.Get(Find(workspace, "F1.30")).State == RowState.Normal);
                    var disconnecting = workspace.Disconnect();
                    Pump(() => disconnecting.IsCompleted);
                    AssertReleased();

                    // Leaving without waiting also releases the port.
                    connecting = workspace.Connect(Direct(Describe(DriveYaml)));
                    Pump(() => connecting.IsCompleted);
                }

                Assert.True(SpinWait.SpinUntil(() => _device.OpenPorts == 0, 5000));
            }).GetAwaiter().GetResult());
            Assert.Null(failure);

            void Pump(Func<bool> isDone)
            {
                while (!isDone())
                {
                    Assert.True(messages.TryTake(out var message, 5000), "nothing happens");
                    message();
                }
            }
        }

        private sealed class QueueContext : SynchronizationContext
        {
            private readonly BlockingCollection<Action> _messages;

            public QueueContext(BlockingCollection<Action> messages) => _messages = messages;

            public override void Post(SendOrPostCallback d, object state) => _messages.Add(() => d(state));
        }
    }
}
