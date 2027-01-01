using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Configurator.Core.Archives;
using Configurator.Core.Problems;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Archives
{
    /// <summary>The mark of a version that was saved because of an agent (research R-11 of feature 008).</summary>
    public class AgentMarkTests : TemporaryFolder
    {
        private static readonly Core.Descriptions.DeviceDescription Relay = DescriptionFixtures.Device("relay.yaml");

        private static ValueVersion Version(string agent) =>
            new ValueVersion(Relay, ArchiveFixtures.Time, ValueOrigin.BeforeRestore, "1", ArchiveFixtures.RelayValues(), comment: "why", agent: agent);

        private static ValueVersion Read(string field, out IReadOnlyList<Problem> problems)
        {
            var version = ArchiveFixtures.Read("{ \"format\": 1, \"created\": \"2026-12-28T09:30:15+02:00\", \"origin\": \"before-restore\", \"complete\": false, " +
                                               "\"program\": \"1.0\", \"description\": { \"id\": \"example.relay1\", \"revision\": 1 }, \"values\": {}" + field + " }", Relay, out problems);
            return version;
        }

        [Theory]
        [InlineData("Claude Code")]
        [InlineData("Агент \"5\" \\ Цех")]
        public void TheNameReturnsUnchanged(string name)
        {
            var read = ArchiveFixtures.Read(ArchiveFixtures.Write(Version(name), Relay), Relay, out var problems);
            Assert.Empty(problems);
            Assert.Equal((name, "why", ValueOrigin.BeforeRestore), (read.Agent, read.Comment, read.Origin));
            Assert.Equal(name, read.WithComment("later").Agent);
        }

        [Fact]
        public void WithoutAnAgentThereIsNoField()
        {
            Assert.DoesNotContain("agent", ArchiveFixtures.Write(Version(null), Relay));
            foreach (var none in new[] { "", ", \"agent\": null" })
            {
                Assert.Null(Read(none, out var problems).Agent);
                Assert.Empty(problems);
            }
        }

        /// <summary>The values are more important than the mark, so the file can still be opened.</summary>
        [Fact]
        public void AnUnusableNameGivesAWarningAndIsShortened()
        {
            var read = Read(", \"agent\": \"" + new string('x', 101) + "\"", out var problems);
            Assert.Equal(new string('x', 100), read.Agent);
            Assert.Equal((Severity.Warning, ProblemCode.OutOfRange), (Assert.Single(problems).Severity, problems[0].Code));
            // It must not look like something that the program says.
            Assert.Equal("a b", Read(", \"agent\": \"a\\nb\"", out problems).Agent);
            Assert.Single(problems);
            Assert.Null(Read(", \"agent\": \" \"", out problems).Agent);
            Assert.Single(problems);
        }

        [Fact]
        public void ADraftIsShortenedBeforeItIsSaved()
        {
            var read = ArchiveFixtures.Read(ArchiveFixtures.Write(Version(new string('x', 5000)), Relay), Relay, out var problems);
            Assert.Empty(problems);
            Assert.Equal(100, read.Agent.Length);
        }

        /// <summary>A build before this field treats it as any field that it does not know.</summary>
        [Fact]
        public void AReaderWithoutTheFieldGivesOnlyAWarning()
        {
            var json = ArchiveFixtures.Write(Version("Claude Code"), Relay).Replace("\"agent\"", "\"agentOfALaterBuild\"");
            var read = ArchiveFixtures.Read(json, Relay, out var problems);
            Assert.Equal("unknown-field", ArchiveFixtures.Codes(problems));
            Assert.Equal(Severity.Warning, problems[0].Severity);
            Assert.Equal(ArchiveFixtures.RelayValues().Count, read.Values.Count);
        }

        [Fact]
        public void TheMarkIsInTheFile()
        {
            Assert.True(ParameterArchive.Create(ArchivePath, ArchiveFixtures.RelayBytes, Version("Claude Code")).Succeeded);
            Assert.Contains("\"agent\": \"Claude Code\"", Encoding.UTF8.GetString(ArchiveFixtures.Unzip(ArchivePath)["values/0001.json"]));
            Assert.Equal("Claude Code", ParameterArchive.Open(ArchivePath).Value.Versions.Single().Agent);
            Assert.True(File.Exists(ArchivePath));
        }
    }
}
