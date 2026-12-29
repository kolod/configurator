using System.IO;
using System.Linq;
using System.Reflection;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Workspaces
{
    /// <summary>FR-015. That the program embeds the right files is tested with the windows.</summary>
    public class DescriptionCatalogTests : TemporaryFolder
    {
        private static readonly Assembly Shipped = typeof(DescriptionCatalogTests).Assembly;

        /// <summary>Has no descriptions in it.</summary>
        private static readonly Assembly Empty = typeof(Workspace).Assembly;

        private string Write(string name, string text)
        {
            var path = Path.Combine(Folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
            return path;
        }

        [Fact]
        public void ListsShippedOnesAndThoseOfTheFolder()
        {
            var newer = OnlineFixtures.DriveYaml.Replace("revision: 1", "revision: 2");
            Write("b.yaml", newer);
            Write("a.yaml", WorkspaceFixtures.Yaml);
            Write("notes.txt", "nothing");
            Write(@"private\c.yaml", WorkspaceFixtures.Yaml);
            var all = DescriptionCatalog.GetAll(Folder, Shipped);
            Assert.Equal(new[] { "drive.yaml", "relay.yaml", Path.Combine(Folder, "a.yaml"), Path.Combine(Folder, "b.yaml") }, all.Select(e => e.Name));
            Assert.Equal(new[] { DescriptionPlace.Shipped, DescriptionPlace.Shipped, DescriptionPlace.Folder, DescriptionPlace.Folder }, all.Select(e => e.Place));
            Assert.All(all, e => Assert.NotNull(e.Description));
            // The same device twice, told apart by revision and place.
            Assert.Equal(new[] { 1, 2 }, all.Where(e => e.Description.Device.Id == "example.drive22").Select(e => e.Description.Device.Revision));
            Assert.False(all[0].HasSameBytes(all[3]));
            Assert.True(all[3].HasSameBytes(DescriptionCatalog.Read(Path.Combine(Folder, "b.yaml"))));
        }

        [Fact]
        public void ThereMayBeNone()
        {
            Assert.Empty(DescriptionCatalog.GetAll(Folder, Empty));
            Assert.Empty(DescriptionCatalog.GetAll(Path.Combine(Folder, "missing"), Empty));
        }

        [Fact]
        public void DamagedOnesAreListedWithTheirProblems()
        {
            Write("bad.yaml", OnlineFixtures.DriveYaml.Replace("format: 1", "format: 1\nnonsense: [").Replace("access: read,", "access: maybe,"));
            Write("wrong.yaml", OnlineFixtures.DriveYaml.Replace("access: read,", "access: maybe,"));
            var path = Write("locked.yaml", WorkspaceFixtures.Yaml);
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var all = DescriptionCatalog.GetAll(Folder, Empty);
                Assert.Equal(3, all.Count);
                Assert.All(all, e => Assert.Null(e.Description));
                Assert.NotEmpty(all[0].Problems);
                Assert.NotNull(all[1].Error);
                Assert.True(all[2].Problems.Count > 1);
                Assert.Equal("wrong.yaml", all[2].Problems[0].File);
            }
        }

        [Fact]
        public void ReadsAChosenFile()
        {
            Assert.Equal(DescriptionPlace.File, DescriptionCatalog.Read(Write("x.yaml", WorkspaceFixtures.Yaml)).Place);
            Assert.NotNull(DescriptionCatalog.Read(Path.Combine(Folder, "missing.yaml")).Error);
            Assert.NotNull(DescriptionCatalog.Read("a|b").Error);
        }
    }
}
