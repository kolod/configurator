using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>The search on simulated lines (FR-014 to FR-015c, research R-17 to R-19).</summary>
    public class SearchTests
    {
        private const string Rules = "  match: [ { parameter: \"F0.00\", equals: 22 } ]\n";
        private const string Probe = "  probe: \"F0.00\"\n";
        private const string Range = "  firmware: { min: \"1.00\", max: \"4.99\" }\n";
        private const string Everything = "identification:\n" + Rules + "  model: \"F0.00\"\n  firmware: \"F0.01\"\n  serial: \"F0.02\"\n";
        private const int All = 3 * 2 * 247;

        private readonly SimulatedLines _lines = new SimulatedLines();
        private readonly List<OperationProgress> _progress = new List<OperationProgress>();
        private readonly List<FoundDevice> _found = new List<FoundDevice>();
        private Action<FoundDevice> _onFound = d => { };

        private static ModbusRtuConnection Settings(int baudRate, char parity, int address) => new ModbusRtuConnection(baudRate, new SerialFrame(parity, 1), address);

        private static DescriptionEntry Drive(params (string Old, string New)[] replacements)
        {
            var text = OnlineFixtures.DriveYaml.Replace("\r\n", "\n");
            foreach (var (old, value) in replacements)
            {
                Assert.Contains(old, text);
                text = text.Replace(old, value);
            }

            return OnlineFixtures.Describe(text);
        }

        private static ConnectionData Saved(ModbusRtuConnection settings, string port = "COM9") =>
            new ConnectionData(DriveFixtures.Drive.Interfaces[0], settings, new AdapterIdentity(null, null, null, port));

        private SearchRequest Request(DescriptionEntry description = null, ConnectionData saved = null, DeviceIdentity device = null,
            int? baudRate = null, SerialFrame? frame = null, int? address = null, SessionOptions options = null)
        {
            var proposal = new ConnectionProposal(description ?? Drive(), new[] { new PreviousSession(saved, device) }, null);
            return new SearchRequest(proposal, proposal.Interface, _lines.Adapters, baudRate, frame, address, options);
        }

        private SearchResult Find(SearchRequest request = null, CancellationToken token = default(CancellationToken))
        {
            _found.Clear();
            _progress.Clear();
            var result = DeviceFinder.Find(request ?? Request(), device =>
            {
                _found.Add(device);
                _onFound(device);
            }, new Recorder(_progress), token, _lines.OpenLine, _lines.Clock);
            Assert.Empty(_lines.Writes);
            Assert.Equal(0, _lines.OpenPorts);
            Assert.Equal(_found.Count, result.DeviceCount);
            return result;
        }

        private IEnumerable<string> Shown => _found.Select(d => $"{d.Attempt.Adapter.Port} {d.Attempt.Settings} {d.Identity.Serial} {d.Kind}");

        [Fact]
        public void EveryDeviceIsFoundOnceAndToldAtOnce()
        {
            var first = _lines.Add("COM5");
            _lines.AddDrive(first, Settings(9600, 'E', 3), "A");
            _lines.AddDrive(first, Settings(9600, 'E', 7), "B");
            _lines.AddDrive(first, Settings(9600, 'E', 247), "C");
            _lines.AddDrive(_lines.Add("COM6"), Settings(38400, 'N', 1), "D");
            var requests = new List<int>();
            _onFound = d => requests.Add(_lines.Requests.Count);
            var result = Find();
            Assert.Equal((SearchEnd.Finished, 4), (result.End, result.DeviceCount));
            // The port that has answered to the factory settings comes first.
            Assert.Equal(new[] { "COM6 38400 8N1 1 D Identified", "COM5 9600 8E1 3 A Identified", "COM5 9600 8E1 7 B Identified", "COM5 9600 8E1 247 C Identified" }, Shown);
            Assert.Equal(requests.OrderBy(r => r), requests);
            Assert.True(requests[0] < 10 && requests.Last() <= _lines.Requests.Count);
            Assert.Empty(result.UnusablePorts);
            // 1 + 246 on COM6; on COM5 the factory settings, then everything up to the end of the first line that answers.
            Assert.Equal(247 + All, result.AttemptCount);
        }

        [Fact]
        public void TheSpeedOfTheFirstAnswerIsTheOnlyOneOnThatPort()
        {
            var line = _lines.Add("COM5");
            _lines.AddDrive(line, Settings(19200, 'N', 5));
            // This one is hidden by the first one, which is what the user wanted.
            _lines.AddDrive(line, Settings(9600, 'N', 6));
            Find();
            Assert.Equal("COM5 19200 8N1 5 SN-0042 Identified", Assert.Single(Shown));
            Assert.DoesNotContain(_lines.Requests, r => r.Settings.BaudRate == 9600);
        }

        [Fact]
        public void ProgressTellsAttemptsAndTheLongestRest()
        {
            _lines.Add("COM5");
            var result = Find(Request(saved: Saved(Settings(9600, 'E', 3)), options: new SessionOptions(100, 2)));
            Assert.Equal((SearchEnd.Finished, 0, All), (result.End, result.DeviceCount, result.AttemptCount));
            Assert.Equal(Enumerable.Range(0, All), _progress.Select(p => p.Done));
            Assert.All(_progress, p => Assert.Equal(All, p.Total));
            Assert.Equal(_progress[0].Attempt.Settings, Settings(9600, 'E', 3));
            var rest = _progress[0].LongestRest.Value.TotalSeconds;
            Assert.InRange(_lines.Clock.Elapsed.TotalSeconds, rest * 0.8, rest);
            Assert.True(_progress.Last().LongestRest < TimeSpan.FromSeconds(1));
        }

        [Fact]
        public void RepetitionsAreOnlyForTheFirstSettingsAndForTheIdentity()
        {
            var line = _lines.Add("COM5");
            Find(Request(saved: Saved(Settings(9600, 'E', 3))));
            string Line(int index) => _lines.Requests[index].Settings.ToString();
            Assert.Equal(new[] { "9600 8E1 3", "9600 8E1 3", "9600 8E1 3", "38400 8N1 1", "38400 8N1 1", "38400 8N1 1", "38400 8N1 2", "38400 8N1 3" }, Enumerable.Range(0, 8).Select(Line));
            Assert.Equal(All - 2 + 6, _lines.Requests.Count);

            // The first request about the identity gets no answer.
            _lines.Requests.Clear();
            var device = _lines.AddDrive(line, Settings(38400, 'N', 9));
            device.GetFault = (number, request) => number == 2 ? Fault.Silent : null;
            Find();
            Assert.Equal("COM5 38400 8N1 9 SN-0042 Identified", Assert.Single(Shown));
        }

        [Fact]
        public void FactorySettingsAreFoundWithinFiveSeconds()
        {
            _lines.AddDrive(_lines.Add("COM5"), DriveFixtures.Settings);
            var time = TimeSpan.MaxValue;
            _onFound = d => time = _lines.Clock.Elapsed;
            Find(Request(saved: Saved(Settings(9600, 'N', 5))));
            Assert.True(time < TimeSpan.FromSeconds(5), time.ToString());
        }

        [Fact]
        public void OnlyIdentificationItemsAreRead()
        {
            _lines.AddDrive(_lines.Add("COM5"), Settings(38400, 'N', 2));
            Find();
            Assert.All(_lines.Requests, r => Assert.True(r.Request.Function == 3 && r.Request.Register >= 0xF000 && r.Request.Register + r.Request.Value <= 0xF007));
        }

        /// <summary>The probe, a rule, or the first parameter that can be read; never a secret one.</summary>
        [Fact]
        public void ReadsWhatIsHarmless()
        {
            _lines.Add("COM5");
            int First(params (string, string)[] replacements)
            {
                _lines.Requests.Clear();
                Assert.Equal(SearchEnd.Finished, Find(Request(Drive(replacements), address: 1, baudRate: 9600)).End);
                return _lines.Requests[0].Request.Register;
            }

            Assert.Equal(0xF000, First());
            Assert.Equal(0xF00B, First(("identification:\n", "identification:\n  probe: \"F0.09\"\n")));
            var none = First((Everything, "identification: none\n"), (Range, ""));
            var readable = DriveFixtures.Drive.Items.First(i => i.Access != Access.Write && DriveFixtures.Address(i).Area == ModbusArea.Holding);
            Assert.False(readable.Flags.HasFlag(ItemFlags.Secret));
            Assert.Equal(DriveFixtures.Address(readable).Register, none);

            var secret = DriveFixtures.Drive.Items.First(i => i.Flags.HasFlag(ItemFlags.Secret) && i.Access != Access.Write);
            Assert.NotEqual(DriveFixtures.Address(secret).Register, First(("identification:\n", "identification:\n  probe: \"" + secret.Key + "\"\n")));
        }

        [Fact]
        public void WithoutAReadableItemNothingIsSent()
        {
            _lines.Add("COM5");
            var yaml = "format: 1\ndevice: { id: example.input, revision: 1, name: Input, manufacturer: Example, author: A, source: \"-\", verified: false }\n" +
                       "interfaces:\n  - { id: rs485, type: modbus-rtu, baudRates: [9600], frames: [8N1], factory: { baudRate: 9600, frame: 8N1, address: 1 } }\n" +
                       "identification: none\nparameters:\n  - { id: \"1\", name: Value, address: { modbus: { area: input, register: 1 } }, type: uint16, access: read }\n";
            Assert.Equal(SearchEnd.NotSearchable, Find(Request(OnlineFixtures.Describe(yaml))).End);
            Assert.Empty(_lines.Requests);
        }

        [Fact]
        public void KindsFollowTheDescription()
        {
            var line = _lines.Add("COM5");
            var device = _lines.AddDrive(line, DriveFixtures.Settings);
            DeviceKind KindOf(params (string, string)[] replacements)
            {
                Find(Request(Drive(replacements), address: 1));
                return Assert.Single(_found).Kind;
            }

            Assert.Equal(DeviceKind.Identified, KindOf());
            // Without rules, also if the firmware fits.
            Assert.Equal(DeviceKind.NotIdentified, KindOf((Rules, Probe)));
            Assert.Equal(DeviceKind.NotIdentified, KindOf((Everything, "identification: none\n"), (Range, "")));
            // Another firmware, with and without rules.
            DriveFixtures.Set(device, "F0.01", 500);
            Assert.Equal(DeviceKind.OtherType, KindOf());
            Assert.Equal(DeviceKind.OtherType, KindOf((Rules, Probe)));
            Assert.Equal(DeviceKind.Identified, KindOf((Range, "")));
            DriveFixtures.Set(device, "F0.01", 331);
            // Another model.
            DriveFixtures.Set(device, "F0.00", 23);
            Assert.Equal(DeviceKind.OtherType, KindOf());
            Assert.Contains(_found[0].Checks, c => c.Property == IdentityProperty.Rule && c.State == IdentityState.Mismatch);
            DriveFixtures.Set(device, "F0.00", 22);
            // The firmware cannot be read, then the rule.
            device.Registers.Remove(0xF001);
            Assert.Equal(DeviceKind.NotIdentified, KindOf());
            Assert.Equal(DeviceKind.Identified, KindOf((Range, "")));
            device.Registers.Remove(0xF000);
            Assert.Equal(DeviceKind.NotIdentified, KindOf((Range, "")));
        }

        /// <summary>Research R-19, line by line.</summary>
        [Theory]
        // By the serial number: the settings and the firmware do not count.
        [InlineData("22", "SN-0042", true, true)]
        [InlineData("22", "SN-0042", false, true)]
        [InlineData(null, "SN-0042", false, true)]
        [InlineData("22", " SN-0042 ", true, true)]
        [InlineData("22", "SN-0043", true, false)]
        [InlineData("23", "SN-0042", true, false)]
        // Only one side has a serial number.
        [InlineData("22", null, true, false)]
        [InlineData(null, null, true, false)]
        public void ThePreviousDeviceIsKnownByItsSerialNumber(string model, string serial, bool isSameSettings, bool isPrevious)
        {
            _lines.AddDrive(_lines.Add("COM5"), DriveFixtures.Settings);
            var saved = Saved(isSameSettings ? DriveFixtures.Settings : Settings(9600, 'E', 5));
            Find(Request(saved: saved, device: new DeviceIdentity(model, "1.00", serial)));
            Assert.Equal(isPrevious ? DeviceKind.Previous : DeviceKind.Identified, Assert.Single(_found).Kind);
        }

        [Theory]
        [InlineData("22", null, 38400, 'N', 1, true)]
        [InlineData("22", null, 9600, 'N', 1, false)]
        [InlineData("22", null, 38400, 'E', 1, false)]
        [InlineData("22", null, 38400, 'N', 2, false)]
        [InlineData("23", null, 38400, 'N', 1, false)]
        [InlineData(null, null, 38400, 'N', 1, false)]
        [InlineData("22", "SN-0042", 38400, 'N', 1, false)]
        public void WithoutASerialNumberModelAndSettingsDecide(string model, string serial, int baudRate, char parity, int address, bool isPrevious)
        {
            _lines.AddDrive(_lines.Add("COM5"), DriveFixtures.Settings);
            // The port may be another one.
            Find(Request(Drive(("  serial: \"F0.02\"\n", "")), Saved(Settings(baudRate, parity, address), "COM1"), new DeviceIdentity(model, "9.99", serial)));
            Assert.Equal(isPrevious ? DeviceKind.Previous : DeviceKind.Identified, Assert.Single(_found).Kind);
        }

        [Fact]
        public void ThePreviousDeviceNeedsNoRulesButMustNotContradict()
        {
            var device = _lines.AddDrive(_lines.Add("COM5"), DriveFixtures.Settings);
            var identity = new DeviceIdentity("22", "3.31", "SN-0042");
            Find(Request(Drive((Rules, Probe)), Saved(DriveFixtures.Settings), identity));
            Assert.Equal(DeviceKind.Previous, _found.Single().Kind);
            DriveFixtures.Set(device, "F0.01", 500);
            Find(Request(Drive((Rules, Probe)), Saved(DriveFixtures.Settings), identity));
            Assert.Equal(DeviceKind.OtherType, _found.Single().Kind);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(0x8001)]
        public void ARefusalMeansAPresentDevice(int? errorRegister)
        {
            var device = _lines.AddDrive(_lines.Add("COM5"), Settings(38400, 'N', 4));
            device.ErrorRegister = errorRegister;
            device.Registers.Clear();
            Find(Request(saved: Saved(device.Connection), device: new DeviceIdentity("22", null, null)));
            var found = Assert.Single(_found);
            Assert.Equal((DeviceKind.NotIdentified, (string)null, (string)null), (found.Kind, found.Identity.Model, found.Identity.Serial));
        }

        /// <summary>It answers the search, but nothing about itself.</summary>
        [Fact]
        public void ADeviceThatSaysNothingAboutItselfIsListed()
        {
            var device = _lines.AddDrive(_lines.Add("COM5"), Settings(38400, 'N', 4));
            device.IgnoredRegisters.UnionWith(Enumerable.Range(0xF000, 7).Select(r => r));
            Find(Request(Drive(("identification:\n", "identification:\n  probe: \"F0.09\"\n"))));
            Assert.Equal("COM5 38400 8N1 4  NotIdentified", Assert.Single(Shown));
        }

        [Fact]
        public void AnEchoOfTheAdapterIsNotADevice()
        {
            var device = _lines.AddDrive(_lines.Add("COM5"), Settings(38400, 'N', 6));
            device.HasEcho = true;
            Find();
            Assert.Equal("COM5 38400 8N1 6 SN-0042 Identified", Assert.Single(Shown));
            _lines.Clock.Wait(TimeSpan.FromSeconds(1));
            var alone = new SimulatedDevice(Settings(9600, 'N', 1), _lines.Clock) { HasEcho = true, IsAbsent = true };
            var proposal = new ConnectionProposal(Drive(), new PreviousSession[0], null);
            Assert.Equal(0, DeviceFinder.Find(new SearchRequest(proposal, proposal.Interface, _lines.Adapters), d => { }, null, default(CancellationToken), alone.OpenLine, alone.Clock).DeviceCount);
        }

        [Fact]
        public void PortsInUseAreNamedAndLeftOut()
        {
            _lines.Add("COM3").Failure = PortFailure.FromOpening(5);
            _lines.AddDrive(_lines.Add("COM5"), Settings(38400, 'N', 2));
            var result = Find();
            Assert.Equal((SearchEnd.Finished, 1), (result.End, result.DeviceCount));
            var unusable = Assert.Single(result.UnusablePorts);
            Assert.Equal(("COM3", PortFailureKind.AccessDenied), (unusable.Adapter.Port, unusable.Failure.Kind));
        }

        [Fact]
        public void ARemovedAdapterKeepsItsDevicesAndTheSearchGoesOn()
        {
            var line = _lines.Add("COM3");
            _lines.AddDrive(line, Settings(38400, 'N', 1), "A");
            _lines.AddDrive(line, Settings(38400, 'N', 200), "B");
            line.RemovedAt = 50;
            _lines.AddDrive(_lines.Add("COM5"), Settings(38400, 'N', 2), "C");
            var result = Find();
            Assert.Equal((SearchEnd.Finished, PortFailureKind.Removed), (result.End, result.UnusablePorts.Single().Failure.Kind));
            Assert.Equal(new[] { "COM3 38400 8N1 1 A Identified", "COM5 38400 8N1 2 C Identified" }, Shown);
        }

        [Fact]
        public void AnAdapterThatIsRemovedDuringTheIdentificationGivesNoDevice()
        {
            var line = _lines.Add("COM3");
            _lines.AddDrive(line, DriveFixtures.Settings);
            line.RemovedAt = 2;
            var result = Find();
            Assert.Equal((SearchEnd.Finished, 0, 1), (result.End, result.DeviceCount, result.UnusablePorts.Count));
        }

        [Fact]
        public void SettingsThatAnAdapterRefusesAreLeftOut()
        {
            var line = _lines.Add("COM5");
            line.RefusedBaudRate = 38400;
            _lines.AddDrive(line, Settings(9600, 'N', 2));
            var result = Find();
            Assert.Equal("COM5 9600 8N1 2 SN-0042 Identified", Assert.Single(Shown));
            Assert.Equal(PortFailureKind.Other, result.UnusablePorts.Single().Failure.Kind);
        }

        [Fact]
        public void EndsWithoutAUsablePort()
        {
            Assert.Equal(SearchEnd.NoPort, Find().End);
            _lines.Add("COM5").Failure = PortFailure.FromOpening(32);
            var result = Find();
            Assert.Equal((SearchEnd.NoPort, 0, 1), (result.End, result.AttemptCount, result.UnusablePorts.Count));
        }

        /// <summary>At every request, so also between the requests about the identity.</summary>
        [Fact]
        public void StoppingKeepsTheDevicesAndReleasesThePort()
        {
            var line = _lines.Add("COM5");
            _lines.AddDrive(line, Settings(38400, 'N', 1), "A");
            _lines.AddDrive(line, Settings(38400, 'N', 4), "B");
            Find(Request(baudRate: 38400, frame: new SerialFrame('N', 1)));
            var total = _lines.Requests.Count;
            var requests = _lines.Requests.Select(r => r.Settings.Address).ToList();
            var counts = new HashSet<int>();
            for (var stop = 1; stop <= 20; stop++)
            {
                using (var source = new CancellationTokenSource())
                {
                    _lines.Requests.Clear();
                    var cancelled = TimeSpan.Zero;
                    _lines.OnRequest = number =>
                    {
                        if (number != stop)
                            return;
                        source.Cancel();
                        cancelled = _lines.Clock.Elapsed;
                    };
                    var result = Find(token: source.Token);
                    Assert.Equal((SearchEnd.Cancelled, stop), (result.End, _lines.Requests.Count));
                    Assert.True(_lines.Clock.Elapsed - cancelled < TimeSpan.FromSeconds(2));
                    // A device is in the list if its last request was answered, and that one may be the request that was running.
                    Assert.InRange(result.DeviceCount, CountComplete(stop - 1), CountComplete(stop));
                    counts.Add(result.DeviceCount);
                }
            }

            int CountComplete(int sent) => new[] { 1, 4 }.Count(a => requests.Take(sent).Count(r => r == a) == requests.Count(r => r == a));
            Assert.True(total > 20);
            Assert.Equal(new[] { 0, 1, 2 }, counts.OrderBy(c => c));
            _lines.OnRequest = number => { };
            _lines.Requests.Clear();
            Assert.Equal(SearchEnd.Cancelled, Find(token: new CancellationToken(true)).End);
            Assert.Empty(_lines.Requests);
        }

        [Fact]
        public void ARequestAcceptsOnlyWhatModbusAllows()
        {
            var proposal = new ConnectionProposal(Drive(), new PreviousSession[0], null);
            var adapters = new[] { DriveFixtures.Adapter };
            Assert.Throws<ArgumentException>(() => new SearchRequest(proposal, proposal.Interface, adapters, baudRate: 49));
            Assert.Throws<ArgumentException>(() => new SearchRequest(proposal, proposal.Interface, adapters, baudRate: 4000001));
            Assert.Throws<ArgumentException>(() => new SearchRequest(proposal, proposal.Interface, adapters, address: 0));
            Assert.Throws<ArgumentException>(() => new SearchRequest(proposal, proposal.Interface, adapters, address: 248));
            Assert.Throws<ArgumentException>(() => new SearchRequest(proposal, proposal.Interface, adapters, frame: new SerialFrame('X', 1)));
            Assert.Throws<ArgumentException>(() => new SearchRequest(proposal, Drive().Description.Interfaces[0], adapters));
            Assert.Throws<ArgumentNullException>(() => new SearchRequest(proposal, proposal.Interface, null));
            Assert.Throws<ArgumentNullException>(() => new SearchRequest(null, proposal.Interface, adapters));
            Assert.Equal(247, new SearchRequest(proposal, proposal.Interface, adapters, 50, null, 247).Address);
        }

        private sealed class Recorder : IProgress<OperationProgress>
        {
            private readonly List<OperationProgress> _reports;

            public Recorder(List<OperationProgress> reports) => _reports = reports;

            public void Report(OperationProgress value) => _reports.Add(value);
        }
    }
}
