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

        private string SettingsPath => Path.Combine(Folder, RouterSettings.FileName);
        private string Output => Read(_output);
        private string Error => Read(_error);

        private static string Read(StringWriter writer)
        {
            lock (writer)
                return writer.ToString();
        }

        /// <summary>The lines about states, without their times.</summary>
        private string[] States => Regex.Matches(Output, @"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d (.*?)\r$", RegexOptions.Multiline).Cast<Match>().Select(m => m.Groups[1].Value).ToArray();

        private int Run(params string[] arguments) => new CommandLine(new LockedWriter(_output), new LockedWriter(_error), SettingsPath, () => _lines.Adapters, settings =>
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
            Assert.Equal(0, new CommandLine(output, error, SettingsPath, () => new AdapterInfo[0], s => null).Run(new[] { "--list" }, _end));
            Assert.Equal(("", "No serial port is present.\r\n"), (output.ToString(), error.ToString()));
        }

        [Fact]
        public void ExplainsItself()
        {
            Assert.Equal(CommandLine.Success, Run("--help"));
            Assert.StartsWith("Configurator router ", Output);
            Assert.Contains("  ConfiguratorRouter --ports COM5[,COM7] --listen [47502]", Output);
            // Every argument has its line.
            foreach (var name in typeof(RouterCommandLine).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()))
                Assert.Matches("(?m)^  " + name + " +\\w", Output);
            Assert.Equal(("", 0), (Error, _created));
        }

        /// <summary>One for each kind; the others are in RouterCommandLineTests.</summary>
        [Theory]
        [InlineData("--ports COM5 --listen --port", "Unknown argument: --port")]
        [InlineData("--ports COM5 --listen --key 7K2M", "A key cannot be an argument, because other programs can see it. Write it into a file and use --key-file.")]
        [InlineData("--ports COM5 --ports COM12 --listen", "--ports is given twice.")]
        [InlineData("--ports --listen", "A value is missing after --ports.")]
        [InlineData("--listen", "--ports is missing.")]
        [InlineData("--ports COM5", "Either --listen or --call is needed.")]
        [InlineData("--ports COM5 --listen --call hall3", "--listen and --call exclude each other.")]
        [InlineData("--ports COM5 --call hall3:0", "“hall3:0” is not a name or address")]
        [InlineData("--list --ports COM5", "--list can be used only alone or together with --language.")]
        [InlineData("--ports COM5 --listen 0", "“0” is not a network port.")]
        [InlineData("--ports COM5 --listen --language it", "“it” is not one of the languages en, uk, de, fr, es, ja.")]
        public void WrongArgumentsOpenNothing(string arguments, string expected)
        {
            Assert.Equal(CommandLine.WrongArguments, Run(arguments.Split(' ')));
            Assert.StartsWith(expected, Error);
            Assert.Contains("Usage:", Error);
            Assert.DoesNotContain("7K2M", Error);
            Assert.Equal(("", 0), (Output, _created));
            Assert.Empty(Directory.GetFileSystemEntries(Folder));
        }

        [Fact]
        public void SpeaksTheWantedLanguage()
        {
            Run("--ports", "COM6", "--listen", "--language", "de");
            Assert.StartsWith("Es gibt", Error);
            Run("--wrong", "--language", "uk");
            Assert.Contains("Використання:", Error);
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
            Assert.True(RouterKey.TryParse(Regex.Match(Output, "^New key: (.*?)\r$", RegexOptions.Multiline).Groups[1].Value, out var key));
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

        [Fact]
        public async Task TakesEverySetting()
        {
            _router.RealPort = TestRouter.GetFreePort();
            var task = Start("--ports", "COM12", "--call", "[2001:db8::1]:50123", "--name", "Hall 3");
            var settings = _router.Settings;
            Assert.Equal((RouteDirection.Calls, "2001:db8::1", 50123, "Hall 3"), (settings.Direction, settings.Host, settings.NetworkPort, settings.Name));
            Assert.Equal(new[] { "Calling the main program at 2001:db8::1, port 50123" }, States);
            _end.Set();
            Assert.Equal(CommandLine.Success, await task);
        }

        /// <summary>The key is made once, and nothing else in the file of the window is used or changed.</summary>
        [Fact]
        public async Task KeepsItsKeyInTheSettings()
        {
            File.WriteAllText(SettingsPath, "direction=calls\nhost=office\nlanguage=xx\nname=Hall 7\nport=50123\nports=COM12\n");
            var before = File.ReadAllLines(SettingsPath);
            Assert.Equal(CommandLine.Success, await RunOnce());
            var key = _router.Settings.Key;
            Assert.Contains("New key: " + key.Text + "\r\n", Output);
            Assert.Equal((RouteDirection.Waits, Core.Routing.Route.DefaultPort, Environment.MachineName), (_router.Settings.Direction, _router.Settings.NetworkPort, _router.Settings.Name));
            Assert.Equal(before.Concat(new[] { "key=" + key.Text }).OrderBy(l => l), File.ReadAllLines(SettingsPath).OrderBy(l => l));

            Assert.Equal(CommandLine.Success, await RunOnce());
            Assert.Equal(key.Text, _router.Settings.Key.Text);
            Assert.Single(Regex.Matches(Output, "New key").Cast<Match>());
            Assert.Equal("", Error);

            _output.GetStringBuilder().Clear();
            Assert.Equal(CommandLine.Success, Run("--new-key"));
            Assert.True(RouterKey.TryParse(Output.TrimEnd(), out var other));
            Assert.NotEqual(key.Text, other.Text);
            Assert.Equal(before.Concat(new[] { "key=" + other.Text }).OrderBy(l => l), File.ReadAllLines(SettingsPath).OrderBy(l => l));
        }

        private async Task<int> RunOnce()
        {
            _end.Set();
            return await TestRouter.Run(() => Run("--ports", "COM5", "--listen"));
        }

        /// <summary>For example on a write-protected stick.</summary>
        [Fact]
        public async Task WorksWithAKeyThatCannotBeKept()
        {
            Directory.CreateDirectory(SettingsPath);
            var expected = "The new key cannot be kept, because this file cannot be written: " + SettingsPath + "\r\n";
            Assert.Equal(CommandLine.Failure, Run("--new-key"));
            Assert.Equal(("", expected), (Output, Error));
            Assert.Equal(CommandLine.Success, await RunOnce());
            Assert.Contains("New key: " + _router.Settings.Key.Text, Output);
            Assert.Equal(expected + expected, Error);
        }

        /// <summary>A console stands still while something is marked in it, for example by a click.</summary>
        [Fact]
        public async Task AConsoleThatStandsStillDoesNotStopTheRouter()
        {
            var key = RouterKey.Create();
            var task = Start("--ports", "COM5", "--listen", "--key-file", WriteKey(key.Text));
            using (var isStill = new ManualResetEventSlim())
            using (var goesOn = new ManualResetEventSlim())
            {
                var mark = TestRouter.Run(() =>
                {
                    lock (_output)
                    {
                        isStill.Set();
                        return goesOn.Wait(Limit);
                    }
                });
                TestRouter.Wait(() => isStill.IsSet, Limit);
                var work = TestRouter.Run(() =>
                {
                    _router.Connect(key);
                    return _router.OpenLine(0, DriveFixtures.Settings);
                });
                Assert.Same(work, await Task.WhenAny(work, mark));
                Assert.True(await work);

                // At the end nothing is lost.
                _end.Set();
                TestRouter.Wait(() => _router.Loss != null, Limit);
                await Task.Delay(300);
                Assert.False(task.IsCompleted);
                goesOn.Set();
                Assert.True(await mark);
            }

            Assert.Equal(CommandLine.Success, await task);
            Assert.Equal(new[] { "Connected with 127.0.0.1", "COM5 is open: 38400 8N1", "COM5 is released", "Stopped" }, States.Skip(1));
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
            Assert.DoesNotContain("New key", Output);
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
