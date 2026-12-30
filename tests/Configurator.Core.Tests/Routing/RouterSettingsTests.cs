using System;
using System.IO;
using System.Linq;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Routing
{
    /// <summary>The file of the router program (FR-022, data-model.md).</summary>
    public class RouterSettingsTests : TemporaryFolder
    {
        private static readonly RouterKey Key = RouterKey.Create();
        private string SettingsPath => Path.Combine(Folder, RouterSettings.FileName);

        private static void AssertDefaults(RouterSettings settings)
        {
            Assert.Empty(settings.Ports);
            Assert.Equal((RouteDirection.Waits, null, Route.DefaultPort), (settings.Direction, settings.Host, settings.NetworkPort));
            Assert.Equal((null, Environment.MachineName, null, null), (settings.Key, settings.Name, settings.Language, settings.Window));
        }

        private static void Fill(RouterSettings settings)
        {
            settings.Ports = new[] { "COM5", "COM12" };
            settings.Direction = RouteDirection.Calls;
            settings.Host = "2001:db8::1";
            settings.NetworkPort = 50123;
            settings.Key = Key;
            settings.Name = "Цех = 3";
            settings.Language = "uk";
            settings.Window = new WindowPlacement(-1900, 20, 400, 300, false);
        }

        [Fact]
        public void RemembersEverything()
        {
            var settings = RouterSettings.Load(SettingsPath);
            AssertDefaults(settings);
            Fill(settings);
            settings.Save();
            settings = RouterSettings.Load(SettingsPath);
            Assert.Equal(new[] { "COM5", "COM12" }, settings.Ports);
            Assert.Equal((RouteDirection.Calls, "2001:db8::1", 50123), (settings.Direction, settings.Host, settings.NetworkPort));
            Assert.Equal((Key.Text, "Цех = 3", "uk"), (settings.Key.Text, settings.Name, settings.Language));
            Assert.Equal(new WindowPlacement(-1900, 20, 400, 300, false), settings.Window);
        }

        /// <summary>Each field alone, with everything else missing.</summary>
        [Fact]
        public void EveryFieldIsOptional()
        {
            var full = RouterSettings.Load(SettingsPath);
            Fill(full);
            full.Save();
            var lines = File.ReadAllLines(SettingsPath);
            Assert.Equal(8, lines.Length);
            foreach (var line in lines)
            {
                File.WriteAllText(SettingsPath, line);
                var settings = RouterSettings.Load(SettingsPath);
                var different = new[]
                {
                    settings.Ports.Count > 0, settings.Direction != RouteDirection.Waits, settings.Host != null, settings.NetworkPort != Route.DefaultPort,
                    settings.Key != null, settings.Name != Environment.MachineName, settings.Language != null, settings.Window != null
                };
                Assert.Equal(1, different.Count(d => d));
            }
        }

        [Theory]
        [InlineData("")]
        [InlineData("\0\u0001garbage\n===\n=x\nports")]
        [InlineData("ports=,, \ndirection=both\nhost=http://a\nport=0\nkey=1234\nname=  \nlanguage=xx\nwindow=1 2 3")]
        [InlineData("ports=LPT1,COM,COM5:,..\\COM5\ndirection=Calls\nhost=a b\nport=65536\nkey=0\nwindow=1 2 0 4 0")]
        [InlineData("direction=\nhost=[::1]\nport=4x\nwindow=a b c d e")]
        public void UnusableValuesGiveDefaults(string content)
        {
            File.WriteAllText(SettingsPath, content);
            AssertDefaults(RouterSettings.Load(SettingsPath));
        }

        [Fact]
        public void PortsAreThereOnlyOnce()
        {
            File.WriteAllText(SettingsPath, "ports= COM5 ,com5,COM7,?");
            Assert.Equal(new[] { "COM5", "COM7" }, RouterSettings.Load(SettingsPath).Ports);
        }

        /// <summary>The folder can be prepared for another computer.</summary>
        [Fact]
        public void TheNameOfTheComputerIsNotKept()
        {
            var settings = RouterSettings.Load(SettingsPath);
            Fill(settings);
            settings.Name = Environment.MachineName;
            settings.Save();
            Assert.DoesNotContain(File.ReadAllLines(SettingsPath), l => l.StartsWith("name="));
        }

        /// <summary>For example of a later version.</summary>
        [Fact]
        public void OtherLinesStay()
        {
            File.WriteAllText(SettingsPath, "later=1\n");
            var settings = RouterSettings.Load(SettingsPath);
            Fill(settings);
            settings.Save();
            Assert.Contains("later=1", File.ReadAllLines(SettingsPath));
        }

        [Fact]
        public void WorksWithoutAccessToTheFile()
        {
            var settings = RouterSettings.Load(SettingsPath);
            Fill(settings);
            settings.Save();
            using (new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var locked = RouterSettings.Load(SettingsPath);
                AssertDefaults(locked);
                locked.Language = "de";
                locked.Save();
            }

            var file = new FileInfo(SettingsPath) { IsReadOnly = true };
            settings.Language = "ja";
            settings.Save();
            file.IsReadOnly = false;
            Assert.Equal("uk", RouterSettings.Load(SettingsPath).Language);

            // There is no such folder, and settings without a file have nothing to write.
            var nowhere = RouterSettings.Load(Path.Combine(Folder, "missing", RouterSettings.FileName));
            Fill(nowhere);
            nowhere.Save();
            new RouterSettings { Key = Key }.Save();
            Assert.Single(Directory.GetFileSystemEntries(Folder));
        }

        [Fact]
        public void WritesNothingWithoutAChange()
        {
            var settings = RouterSettings.Load(SettingsPath);
            Fill(settings);
            settings.Save();
            File.Delete(SettingsPath);
            settings.Save();
            Assert.False(File.Exists(SettingsPath));
        }
    }
}
