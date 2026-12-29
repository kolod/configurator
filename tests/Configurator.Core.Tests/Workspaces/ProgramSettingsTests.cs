using System.IO;
using System.Linq;
using Configurator.Core.Interfaces;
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
        }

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
