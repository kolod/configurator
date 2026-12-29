using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Configurator.App.Localization;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Routing;
using Xunit;

namespace Configurator.Router.Tests
{
    /// <summary>"Command line" in contracts/router-program.md. Nothing here waits on an address that others can reach.</summary>
    [Collection(nameof(AppText))]
    public class CommandLineTests : TemporaryFolder, IDisposable
    {
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
        private readonly SimulatedLines _lines = new SimulatedLines();
        private readonly StringWriter _output = new StringWriter();
        private readonly StringWriter _error = new StringWriter();
        private readonly ManualResetEvent _end = new ManualResetEvent(false);
        private readonly LocalRouter _router;
        private readonly SimulatedLine _line;
        private int _created;

        public CommandLineTests()
        {
            AppText.SetLanguage("en");
            _line = _lines.Add(new AdapterInfo("COM5", "A10X", "0403", "6001", "USB Serial Port (COM5)"));
            _lines.Add("COM12");
            _router = new LocalRouter(_lines);
        }

        private string Output => Read(_output);
        private string Error => Read(_error);

        private static string Read(StringWriter writer)
        {
            lock (writer)
                return writer.ToString();
        }

        /// <summary>The lines about states, without their times.</summary>
        private string[] States => Regex.Matches(Output, @"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d (.*?)\r$", RegexOptions.Multiline).Cast<Match>().Select(m => m.Groups[1].Value).ToArray();

        private int Run(params string[] arguments) => new CommandLine(new LockedWriter(_output), new LockedWriter(_error), () => _lines.Adapters, settings =>
        {
            _created++;
            return _router.Create(settings);
        }).Run(arguments, _end);

        private Task<int> Start(params string[] arguments)
        {
            var task = TestRouter.Run(() => Run(arguments));
            TestRouter.Wait(() => task.IsCompleted || States.Length > 0, Limit);
            Assert.False(task.IsCompleted, Error);
            return task;
        }

        private string WriteKey(string text)
        {
            var file = Path.Combine(Folder, "router.key");
            File.WriteAllText(file, text);
            return file;
        }

        [Fact]
        public void ListsThePorts()
        {
            Assert.Equal(CommandLine.Success, Run("--list"));
            Assert.Equal("COM5    USB Serial Port (COM5)\r\nCOM12\r\n", Output);
            Assert.Equal("", Error);
            Assert.Equal((0, 0), (_created, _lines.OpenPorts));
        }

        [Fact]
        public void TellsThatThereIsNoPort()
        {
            var output = new StringWriter();
            var error = new StringWriter();
            Assert.Equal(0, new CommandLine(output, error, () => new AdapterInfo[0], s => null).Run(new[] { "--list" }, _end));
            Assert.Equal(("", "No serial port is present.\r\n"), (output.ToString(), error.ToString()));
        }

        [Fact]
        public void WithoutArgumentsItExplainsItself()
        {
            Assert.Equal(CommandLine.Success, Run());
            Assert.StartsWith("Configurator router ", Output);
            Assert.Contains("  ConfiguratorRouter --ports COM5[,COM7] --listen [47502]", Output);
        }

        [Theory]
        [InlineData("--port COM5 --listen", "Unknown argument: --port")]
        [InlineData("COM5", "Unknown argument: COM5")]
        [InlineData("--ports COM5 --listen --key 7K2M", "Unknown argument: --key")]
        [InlineData("--ports COM5 COM12 --listen", "Unknown argument: COM12")]
        [InlineData("--ports COM5 --ports COM12 --listen", "--ports is given twice.")]
        [InlineData("--ports --listen", "A value is missing after --ports.")]
        [InlineData("--ports , --listen", "A value is missing after --ports.")]
        [InlineData("--ports COM5 --listen --key-file", "A value is missing after --key-file.")]
        [InlineData("--listen", "--ports is missing.")]
        [InlineData("--ports COM5", "Either --listen or --call is needed.")]
        [InlineData("--ports COM5 --listen --call hall3", "--listen and --call exclude each other.")]
        [InlineData("--ports COM5 --call", "A value is missing after --call.")]
        [InlineData("--ports COM5 --call hall3:0", "“hall3:0” is not a name or address")]
        [InlineData("--ports COM5 --call hall3:", "“hall3:” is not a name or address")]
        [InlineData("--ports COM5 --call :47502", "“:47502” is not a name or address")]
        [InlineData("--ports COM5 --call http://hall3", "“http://hall3” is not a name or address")]
        [InlineData("--ports COM5 --call [::1", "“[::1” is not a name or address")]
        [InlineData("--ports COM5 --call [::1]47502", "“[::1]47502” is not a name or address")]
        [InlineData("--ports COM5 --call [hall3]:5", "“[hall3]:5” is not a name or address")]
        [InlineData("--ports COM5 --call ]:5", "“]:5” is not a name or address")]
        [InlineData("--list --ports COM5", "--list cannot be used together with other arguments.")]
        [InlineData("--ports COM5 --listen 0", "“0” is not a network port.")]
        [InlineData("--ports COM5 --listen 65536", "“65536” is not a network port.")]
        [InlineData("--ports COM5 --listen -1", "“-1” is not a network port.")]
        [InlineData("--ports COM5 --listen abc", "“abc” is not a network port.")]
        public void WrongArgumentsOpenNothing(string arguments, string expected)
        {
            Assert.Equal(CommandLine.WrongArguments, Run(arguments.Split(' ')));
            Assert.StartsWith(expected, Error);
            Assert.Contains("Usage:", Error);
            Assert.Equal(("", 0), (Output, _created));
        }

        [Fact]
        public void AnUnknownSerialPortIsAFailure()
        {
            Assert.Equal(CommandLine.Failure, Run("--ports", "COM5,COM6", "--listen"));
            Assert.StartsWith("There is no serial port COM6.", Error);
            Assert.Equal(("", 0), (Output, _created));
        }

        [Fact]
        public void AWrongKeyFileIsAFailure()
        {
            var missing = Path.Combine(Folder, "missing.key");
            Assert.Equal(CommandLine.Failure, Run("--ports", "COM5", "--listen", "--key-file", missing));
            var wrong = WriteKey("7K2M-0000-0000-0000-0001\r\n");
            Assert.Equal(CommandLine.Failure, Run("--ports", "COM5", "--listen", "--key-file", wrong));
            // Nor an empty file, and one whose key is not in the first line.
            Assert.Equal(CommandLine.Failure, Run("--ports", "COM5", "--listen", "--key-file", WriteKey("")));
            Assert.Equal(CommandLine.Failure, Run("--ports", "COM5", "--listen", "--key-file", WriteKey("\r\n" + RouterKey.Create().Text)));
            Assert.Equal("The file with the key cannot be read: " + missing + "\r\n" + string.Concat(Enumerable.Repeat("The first line of the file is not a valid key: " + wrong + "\r\n", 3)), Error);
            Assert.Equal(("", 0), (Output, _created));
        }

        [Fact]
        public async Task ANetworkPortInUseIsAFailure()
        {
            var other = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
            other.Start();
            _router.RealPort = ((IPEndPoint)other.LocalEndpoint).Port;
            var task = TestRouter.Run(() => Run("--ports", "COM5", "--listen"));
            Assert.Same(task, await Task.WhenAny(task, Task.Delay(Limit)));
            Assert.Equal(CommandLine.Failure, await task);
            Assert.Equal("The network port is used by another program. Choose another one on both sides.\r\n", Error);
            Assert.Empty(States);
            other.Stop();
        }

        /// <summary>The first two steps "by hand, at once" of quickstart.md.</summary>
        [Fact]
        public async Task AMainProgramWorksWithTheKeyThatIsShown()
        {
            var task = Start("--ports", "com5, COM12,COM5", "--listen");
            Assert.True(RouterKey.TryParse(Regex.Match(Output, "^Key for this run: (.*?)\r$", RegexOptions.Multiline).Groups[1].Value, out var key));
            Assert.Contains("Ctrl+C ends the program.", Output);
            Assert.Equal(new[] { "COM5", "COM12" }, _router.Settings.Ports);
            Assert.Equal((Core.Routing.Route.DefaultPort, Environment.MachineName), (_router.Settings.NetworkPort, _router.Settings.Name));

            Assert.Equal((Environment.MachineName, typeof(CommandLine).Assembly.GetName().Version.ToString(3)), GetNames(_router.Connect(key)));
            Assert.True(_router.OpenLine(0, new ModbusRtuConnection(19200, new SerialFrame('E', 1), 1)));
            Assert.True(_router.OpenLine(1, new ModbusRtuConnection(9600, new SerialFrame('N', 1), 1)));
            _router.Disconnect();
            var expected = new[]
            {
                "Waiting for the main program on network port 47502", "Connected with 127.0.0.1", "COM5 is open: 19200 8E1", "COM5 is released",
                "COM12 is open: 9600 8N1", "COM12 is released", "Waiting for the main program on network port 47502"
            };
            TestRouter.Wait(() => States.Length >= expected.Length, Limit);
            Assert.Equal(expected, States);
            Assert.False(task.IsCompleted);

            _end.Set();
            Assert.Equal(CommandLine.Success, await task);
            Assert.Equal(expected.Concat(new[] { "Stopped" }), States);
            Assert.Equal(("", 0), (Error, _lines.OpenPorts));
        }

        [Theory]
        [InlineData("hall3", "hall3", 47502)]
        [InlineData("192.168.1.35:502", "192.168.1.35", 502)]
        [InlineData("[2001:db8::1]:50123", "2001:db8::1", 50123)]
        [InlineData("[2001:db8::1]", "2001:db8::1", 47502)]
        [InlineData("2001:db8::1", "2001:db8::1", 47502)]
        public async Task TakesTheAddressToCall(string argument, string host, int port)
        {
            _router.RealPort = TestRouter.GetFreePort();
            var task = Start("--ports", "COM5", "--call", argument);
            Assert.Equal((RouteDirection.Calls, host, port), (_router.Settings.Direction, _router.Settings.Host, _router.Settings.NetworkPort));
            Assert.Equal(new[] { $"Calling the main program at {host}, port {port}" }, States);
            _end.Set();
            Assert.Equal(CommandLine.Success, await task);
        }

        /// <summary>The router may be started first; it needs nobody while the main program comes and goes.</summary>
        [Fact]
        public async Task CallsTheMainProgramUntilItAnswers()
        {
            var key = RouterKey.Create();
            _router.RealPort = TestRouter.GetFreePort();
            var task = Start("--ports", "COM5", "--call", "office", "--key-file", WriteKey(key.Text));
            TestRouter.Wait(() => Error.Contains("The main program does not answer yet."), Limit);
            for (var i = 0; i < 2; i++)
            {
                await TestRouter.Run(() => _router.Connect(key));
                Assert.True(_router.OpenLine(0, DriveFixtures.Settings));
                _router.Disconnect();
                TestRouter.Wait(() => States.Length == 1 + (i + 1) * 4, Limit);
            }

            const string Calling = "Calling the main program at office, port 47502";
            var once = new[] { "Connected with 127.0.0.1", "COM5 is open: 38400 8N1", "COM5 is released", Calling };
            Assert.Equal(new[] { Calling }.Concat(once).Concat(once), States);
            _end.Set();
            Assert.Equal(CommandLine.Success, await task);
        }

        private static (string, string) GetNames(RouteIdentity identity) => (identity.Name, identity.Version);

        [Fact]
        public async Task TakesTheKeyOfTheFileWithoutShowingIt()
        {
            var key = RouterKey.Create();
            var task = Start("--ports", "COM5", "--listen", "50123", "--key-file", WriteKey(key.Text.ToLowerInvariant() + "\r\nfor hall 3"));
            Assert.Equal(50123, _router.Settings.NetworkPort);
            Assert.Equal(new[] { "Waiting for the main program on network port 50123" }, States);
            _router.Connect(key);
            _end.Set();
            Assert.Equal(CommandLine.Success, await task);
            Assert.DoesNotContain(key.Text, Output + Error, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Key for this run", Output);
        }

        [Fact]
        public async Task FailuresGoToTheErrorOutput()
        {
            var key = RouterKey.Create();
            var task = Start("--ports", "COM5", "--listen", "--key-file", WriteKey(key.Text));
            Assert.Equal(RouteFailureKind.WrongKey, _router.ConnectWrongly());
            TestRouter.Wait(() => Error.Contains("The keys of the program and of the router are different."), Limit);
            // Every attempt is told, not only the first.
            Assert.Equal(RouteFailureKind.WrongKey, _router.ConnectWrongly());
            TestRouter.Wait(() => Error.Split('\n').Length == 3, Limit);

            _router.Connect(key);
            LocalRouter.PullOut(_line);
            Assert.False(_router.OpenLine(0, DriveFixtures.Settings));
            TestRouter.Wait(() => Error.Contains("COM5: The port does not exist."), Limit);
            Assert.All(Error.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries), l => Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d ", l));
            Assert.False(task.IsCompleted);
            _end.Set();
            Assert.Equal(CommandLine.Success, await task);
        }

        public new void Dispose()
        {
            _end.Set();
            _router.Dispose();
            base.Dispose();
        }

        /// <summary>The router writes on its threads while the test reads.</summary>
        private sealed class LockedWriter : StringWriter
        {
            private readonly StringWriter _writer;
            public LockedWriter(StringWriter writer) => _writer = writer;

            public override void WriteLine(string value)
            {
                lock (_writer)
                    _writer.WriteLine(value);
            }
        }
    }
}
