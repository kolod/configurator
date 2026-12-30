using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>A workspace with the simulated drive; also for the tests of the windows.</summary>
    internal static class OnlineFixtures
    {
        public static string DriveYaml => DescriptionFixtures.DeviceText("drive.yaml");

        /// <param name="hasThread">False if the test does the steps itself, by <see cref="Run"/>.</param>
        public static Workspace Create(SimulatedDevice device, bool hasThread = false, Func<IReadOnlyList<AdapterInfo>> adapters = null) =>
            new Workspace(new DeviceAccess
            {
                OpenLine = device.OpenLine,
                Clock = device.Clock,
                GetAdapters = adapters ?? (() => new[] { DriveFixtures.Adapter }),
                HasThread = hasThread
            });

        /// <summary>With several devices.</summary>
        public static Workspace Create(SimulatedLines lines, bool hasThread = false, Func<IReadOnlyList<AdapterInfo>> adapters = null) =>
            new Workspace(new DeviceAccess
            {
                OpenLine = lines.OpenLine,
                Clock = lines.Clock,
                GetAdapters = adapters ?? (() => lines.Adapters),
                HasThread = hasThread
            });

        /// <summary>One line with a device of each kind: the one of the previous session, a known one, one that hides its firmware, another type.</summary>
        public static SimulatedLines CreateKinds()
        {
            var lines = new SimulatedLines();
            var line = lines.Add(DriveFixtures.Adapter);
            lines.AddDrive(line, At(1), "SN-0001");
            lines.AddDrive(line, At(3), "SN-0003");
            lines.AddDrive(line, At(12), "SN-0012").Registers.Remove(DriveFixtures.Address(DriveFixtures.Drive.Find("F0.01")).Register);
            DriveFixtures.Set(lines.AddDrive(line, At(247), "SN-0247"), "F0.00", 23);
            return lines;

            ModbusRtuConnection At(int address) => new ModbusRtuConnection(DriveFixtures.Settings.BaudRate, DriveFixtures.Settings.Frame, address);
        }

        /// <summary>What the program remembers of the first device of <see cref="CreateKinds"/>.</summary>
        public static ProgramSettings Remember(ProgramSettings settings)
        {
            (settings.Port, settings.Connection) = (DriveFixtures.Adapter.Port, DriveFixtures.Settings);
            settings.Device = new LastDevice("example.drive22", "22", "SN-0001");
            return settings;
        }

        public static DescriptionEntry Describe(string yaml)
        {
            var path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, yaml, new UTF8Encoding(false));
                var entry = DescriptionCatalog.Read(path);
                Assert.Empty(entry.Problems);
                return entry;
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>A translating converter that is not there.</summary>
        public static readonly AdapterInfo ConverterAdapter = new AdapterInfo("", null, null, null, null, new Route(RouteDirection.Calls, "hall3", 502, RouteKind.Translating));

        /// <summary>One that tells nothing about itself.</summary>
        public static readonly RouteIdentity UnknownConverter = new RouteIdentity(RouteKind.Unknown);

        public static readonly RouteIdentity NamedConverter = new RouteIdentity(RouteKind.Translating, null, "Fictional Instruments", "Gateway-485-Ethernet", "3.2.117");

        /// <summary>The line of the device, as if a converter were in between.</summary>
        public static DeviceSession OpenByConverter(SimulatedDevice device)
        {
            var result = DriveFixtures.TryOpen(device, attempt: ConnectionAttempt.Manual(DriveFixtures.Drive.Interfaces[0], DriveFixtures.Settings, ConverterAdapter));
            Assert.Null(result.Failure);
            return result.Session;
        }

        /// <summary>A request with the settings of the simulated drive.</summary>
        public static ConnectionRequest Direct(DescriptionEntry description, ModbusRtuConnection settings = null, SessionOptions options = null, AdapterInfo adapter = null) =>
            ConnectionRequest.Direct(description, ConnectionAttempt.Manual(description.Description.Interfaces[0], settings ?? DriveFixtures.Settings, adapter ?? DriveFixtures.Adapter), options);

        /// <summary>Does all steps that there are to do.</summary>
        public static int Run(Workspace workspace)
        {
            var steps = 0;
            for (var worker = workspace.Worker; worker?.RunNext() == true; worker = workspace.Worker)
                Assert.True(++steps < 1000);
            return steps;
        }

        /// <summary>The call throws. If it does not, the test fails instead of waiting for steps that nobody does.</summary>
        public static Task AssertRefused<T>(Func<Task> call) where T : Exception => Assert.ThrowsAsync<T>(async () =>
        {
            var task = call();
            if (await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(20))) == task)
                await task;
        });

        /// <summary>Connects without a file.</summary>
        public static async Task Connect(Workspace workspace, ConnectionRequest request = null)
        {
            var connecting = workspace.Connect(request ?? Direct(Describe(DriveYaml)));
            Run(workspace);
            var result = await connecting;
            Assert.True(result.Succeeded, result.GetText("en"));
            Assert.Equal(ConnectionState.Online, workspace.Connection);
        }

        public static Row Find(Workspace workspace, string name) => workspace.Rows.Rows.Single(r => r.ToString() == name);

        public static IEnumerable<Row> FindAll(Workspace workspace, params string[] names) => names.Select(n => Find(workspace, n));

        public static string TextOf(Workspace workspace, string name) => workspace.Values.Get(Find(workspace, name)).Text;

        /// <summary>One version with the values of a device, read by the code under test.</summary>
        public static void WriteDriveFile(string path, SimulatedDevice device, string yaml = null, AdapterInfo adapter = null)
        {
            yaml = yaml ?? DriveYaml;
            var description = Describe(yaml).Description;
            var attempt = ConnectionAttempt.Manual(description.Interfaces[0], DriveFixtures.Settings, adapter ?? DriveFixtures.Adapter);
            using (var session = DriveFixtures.TryOpen(device, description: description, attempt: attempt).Session)
            {
                var read = DeviceReader.ReadAll(session, ArchiveFixtures.Time, "1.0");
                Assert.True(ParameterArchive.Create(path, Encoding.UTF8.GetBytes(yaml), read.Version).Succeeded);
            }

            device.Requests.Clear();
        }
    }
}
