using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Configurator.Core.Interfaces;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Workspaces
{
    public class ProgramSettingsTests : TemporaryFolder
    {
        private string SettingsPath => Path.Combine(Folder, ProgramSettings.FileName);

        private static void AssertDefaults(ProgramSettings settings)
        {
            Assert.Null(settings.Language);
            Assert.Null(settings.Window);
            Assert.Null(settings.Columns);
            Assert.Null(settings.Folder);
            Assert.Null(settings.Port);
            Assert.Null(settings.Connection);
            Assert.Null(settings.Device);
            Assert.Null(settings.Route);
            Assert.Null(settings.Key);
        }

        private static void Fill(ProgramSettings settings)
        {
            settings.Language = "uk";
            settings.Window = new WindowPlacement(-1900, 20, 1000, 700, true);
            settings.Columns = new[] { 100, 200, 90, 60, 400 };
            settings.Folder = @"C:\Мої файли\a=b";
            settings.Port = "COM7";
            settings.Connection = new ModbusRtuConnection(19200, new SerialFrame('E', 1), 17);
            settings.Device = new LastDevice("example.drive22", "Drive = 22 µ", "SN-0042");
            settings.Route = new Route(RouteDirection.Calls, "192.168.1.20", 47502, RouteKind.Router, "Цех = 3");
            settings.Key = Key;
        }

        private static readonly RouterKey Key = RouterKey.Create();

        [Fact]
        public void RemembersEverything()
        {
            var settings = ProgramSettings.Load(SettingsPath);
            AssertDefaults(settings);
            Fill(settings);
            settings.Save();

            settings = ProgramSettings.Load(SettingsPath);
            Assert.Equal("uk", settings.Language);
            Assert.Equal(new WindowPlacement(-1900, 20, 1000, 700, true), settings.Window);
            Assert.Equal(new[] { 100, 200, 90, 60, 400 }, settings.Columns);
            Assert.Equal(@"C:\Мої файли\a=b", settings.Folder);
            Assert.Equal("COM7", settings.Port);
            Assert.Equal(new ModbusRtuConnection(19200, new SerialFrame('E', 1), 17), settings.Connection);
            Assert.Equal(("example.drive22", "Drive = 22 µ", "SN-0042"), (settings.Device.DescriptionId, settings.Device.Model, settings.Device.Serial));
            Assert.Equal(new Route(RouteDirection.Calls, "192.168.1.20", 47502, RouteKind.Router), settings.Route);
            Assert.Equal("Цех = 3", settings.Route.Name);
            Assert.Equal(Key.Text, settings.Key.Text);
        }

        [Theory]
        [InlineData(RouteDirection.Waits, "", 502, RouteKind.Translating, null)]
        [InlineData(RouteDirection.Calls, "fe80::1", 65535, RouteKind.Transparent, "a\u0001b")]
        public void EveryRouteIsRemembered(RouteDirection direction, string host, int port, RouteKind kind, string name)
        {
            var route = new Route(direction, host, port, kind, name);
            var settings = ProgramSettings.Load(SettingsPath);
            settings.Route = route;
            settings.Save();
            settings = ProgramSettings.Load(SettingsPath);
            Assert.Equal(route, settings.Route);
            Assert.Equal(route.Name, settings.Route.Name);
            settings.Route = null;
            settings.Save();
            Assert.Null(ProgramSettings.Load(SettingsPath).Route);
        }

        [Fact]
        public void TheProtocolIsRememberedWithTheConnection()
        {
            var settings = ProgramSettings.Load(SettingsPath);
            settings.Connection = new OvenConnection(9600, new SerialFrame('N', 1), 0);
            settings.Save();
            Assert.Contains("connection=9600 8N1 0 oven", File.ReadAllLines(SettingsPath));
            Assert.Equal(new OvenConnection(9600, new SerialFrame('N', 1), 0), ProgramSettings.Load(SettingsPath).Connection);
            foreach (var text in new[] { "9600 8N1 0", "9600 8N1 256 oven", "9600 8N1 1 other", "9600 8N1 1 oven 1" })
            {
                File.WriteAllText(SettingsPath, "connection=" + text + "\n");
                Assert.Null(ProgramSettings.Load(SettingsPath).Connection);
            }
        }

        /// <summary>The file may lie on a stick that anybody can read (FR-007).</summary>
        [Fact]
        public void TheKeyIsNeverReadable()
        {
            var settings = ProgramSettings.Load(SettingsPath);
            Fill(settings);
            settings.Save();
            var content = File.ReadAllText(SettingsPath);
            foreach (var form in new[] { Key.Text, Key.Password })
            {
                Assert.DoesNotContain(form, content, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(Convert.ToBase64String(Encoding.ASCII.GetBytes(form)).TrimEnd('=').Substring(0, 20), content);
            }

            settings.Key = null;
            settings.Save();
            Assert.Null(ProgramSettings.Load(SettingsPath).Key);
            Assert.DoesNotContain(File.ReadAllLines(SettingsPath), l => l.StartsWith("key=") && l.Length > 4);
        }

        /// <summary>For example the settings of another user, or a damaged file.</summary>
        [Fact]
        public void AKeyThatCannotBeDecryptedCountsAsMissing()
        {
            var foreign = ProtectedData.Protect(Encoding.ASCII.GetBytes(Key.Text), null, DataProtectionScope.CurrentUser);
            var noKey = ProtectedData.Protect(Encoding.ASCII.GetBytes("no key"), Encoding.ASCII.GetBytes("Configurator router key"), DataProtectionScope.CurrentUser);
            foreach (var value in new[] { Key.Text, "AAAA", "%%", Convert.ToBase64String(foreign), Convert.ToBase64String(noKey) })
            {
                File.WriteAllText(SettingsPath, "key=" + value + "\n");
                var settings = ProgramSettings.Load(SettingsPath);
                Assert.Null(settings.Key);
                settings.Key = Key;
                Assert.Equal(Key.Text, settings.Key.Text);
            }
        }

        [Fact]
        public void WritesNothingWithoutAChange()
        {
            var settings = ProgramSettings.Load(SettingsPath);
            settings.Language = null;
            settings.Save();
            Assert.Empty(Directory.EnumerateFileSystemEntries(Folder));

            Fill(settings);
            settings.Save();
            File.Delete(SettingsPath);
            Fill(settings);
            settings.Save();
            Assert.False(File.Exists(SettingsPath));
        }

        [Theory]
        [InlineData("")]
        [InlineData("\0\u0001garbage\n===\n=x\nlanguage")]
        [InlineData("window=1 2 3\ncolumns=100 x\nconnection=9600 8X1 1\nlanguage=\nfolder=  \nport=\ndevice=\nmodel=22\nserial=5")]
        [InlineData("window=1 2 -3 4 0\ncolumns=0 5\nconnection=9600 8N1 248")]
        [InlineData("window=1 2 3 4 99999999999\ncolumns=\nconnection=-1 8N1 5")]
        [InlineData("route=calls router 47502\nroutename=x\nkey=")]
        [InlineData("route=calls router 47502 a b")]
        [InlineData("route=calls router 0 a")]
        [InlineData("route=calls unknown 1 a")]
        [InlineData("route=both router 1 a")]
        [InlineData("route=waits router 1 a")]
        [InlineData("route=router\nkey=0")]
        public void UnusableValuesGiveDefaults(string content)
        {
            File.WriteAllText(SettingsPath, content);
            AssertDefaults(ProgramSettings.Load(SettingsPath));
        }

        /// <summary>A device can send anything as its serial number.</summary>
        [Theory]
        [InlineData("A\nlanguage=xx")]
        [InlineData("A\u0001")]
        [InlineData("A\u2028B")]
        [InlineData(null)]
        public void ATextThatDoesNotFitInALineIsNotRemembered(string serial)
        {
            var settings = ProgramSettings.Load(SettingsPath);
            settings.Device = new LastDevice("example.drive22", " 22 ", "old");
            settings.Device = new LastDevice("example.drive22", " 22 ", serial);
            settings.Save();
            settings = ProgramSettings.Load(SettingsPath);
            Assert.Null(settings.Language);
            Assert.Equal(("22", (string)null), (settings.Device.Model, settings.Device.Serial));
            settings.Device = null;
            Assert.Null(settings.Device);
        }

        [Fact]
        public void AHugeFileIsNotRead()
        {
            File.WriteAllText(SettingsPath, "language=uk\n" + string.Concat(Enumerable.Repeat("x=y\n", 100000)));
            AssertDefaults(ProgramSettings.Load(SettingsPath));
        }

        [Fact]
        public void WorksWithoutAccessToTheFile()
        {
            var settings = ProgramSettings.Load(SettingsPath);
            Fill(settings);
            settings.Save();
            using (new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var locked = ProgramSettings.Load(SettingsPath);
                AssertDefaults(locked);
                locked.Language = "de";
                locked.Save();
                Assert.Equal("de", locked.Language);
            }

            Assert.Equal("uk", ProgramSettings.Load(SettingsPath).Language);
            var readOnly = new FileInfo(SettingsPath) { IsReadOnly = true };
            settings.Language = "ja";
            settings.Save();
            readOnly.IsReadOnly = false;
            Assert.Equal("uk", ProgramSettings.Load(SettingsPath).Language);

            settings = ProgramSettings.Load(Folder + "\\missing\\a|b.ini");
            settings.Language = "fr";
            settings.Save();
        }
    }
}
