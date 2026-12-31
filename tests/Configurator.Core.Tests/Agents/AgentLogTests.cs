using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Configurator.Core.Agents;
using Configurator.Core.Bridging;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Xunit;

namespace Configurator.Core.Tests.Agents
{
    /// <summary>The log of the work of agents, read as contracts/agent-log.md tells, without the code under test.</summary>
    public class AgentLogTests : TemporaryFolder
    {
        private readonly AgentToken _token = AgentToken.Create();
        private readonly RouterKey _key = RouterKey.Create();
        private DateTimeOffset _now = new DateTimeOffset(2026, 12, 31, 23, 59, 58, 123, TimeSpan.FromHours(2));

        private AgentLog Create(string folder = null) => new AgentLog(folder ?? LogFolder, "Configurator 1.2.3", () => _now, () => new[] { _token.Text, _key.Text });
        private string LogFolder => Path.Combine(Folder, "log");
        private string PathOf(string name) => Path.Combine(LogFolder, name + ".jsonl");
        private IEnumerable<string> Names => Directory.GetFiles(LogFolder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal);

        /// <summary>Also while the program has the file open.</summary>
        internal static List<Dictionary<string, object>> Read(string path)
        {
            using (var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false, true), false))
            {
                var text = reader.ReadToEnd();
                Assert.EndsWith("\n", text);
                Assert.DoesNotContain("\r", text);
                Assert.NotEqual('\uFEFF', text[0]);
                return text.TrimEnd('\n').Split('\n').Select(l => new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(l)).ToList();
            }
        }

        [Fact]
        public void TheLastLinesCanBeReadWhileTheFileIsWritten()
        {
            var path = Path.Combine(Folder, "x.jsonl");
            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes("first\nдруга\nthird\nunfin");
                file.Write(bytes, 0, bytes.Length);
                file.Flush();
                Assert.Equal(new[] { "first", "друга", "third" }, AgentLog.ReadLast(path, 1000));
                Assert.Equal(new[] { "друга", "third" }, AgentLog.ReadLast(path, bytes.Length - 3));
                // The beginning can lie within a letter.
                Assert.Equal(new[] { "third" }, AgentLog.ReadLast(path, 14));
            }

            Assert.Null(AgentLog.ReadLast(Path.Combine(Folder, "missing"), 1000));
        }

        [Fact]
        public void HasTheFormOfTheContract()
        {
            using (var log = Create())
            {
                Assert.Null(AgentLog.GetNewest(LogFolder));
                var number = log.BeginRequest(3, "read_parameters", new JsonTree { { "numbers", JsonTree.List(new[] { "P1" }) } }, null);
                Assert.Equal(1, number);
                // Already there before anything is done.
                Assert.Equal(new[] { "start", "request" }, Read(PathOf("agent-2026-12-31-001")).Select(l => l["kind"]));
                log.EndRequest(number.Value, true, new JsonTree { { "values", JsonTree.List(new string[0]) } }, TimeSpan.FromTicks(127000));
                Assert.Equal(2, log.BeginRequest(3, "search_devices", null, "not-permitted"));
                Assert.Equal(3, log.BeginRequest(null, null, null, "not-json", 17));
                log.EndRequest(2, false, null, TimeSpan.Zero);
                Assert.Equal(PathOf("agent-2026-12-31-001"), AgentLog.GetNewest(LogFolder));
                Assert.True(log.IsWorking);
            }

            Assert.Equal(new[]
            {
                "{\"time\":\"2026-12-31T23:59:58.123+02:00\",\"kind\":\"start\",\"log\":1,\"program\":\"Configurator 1.2.3\"}",
                "{\"time\":\"2026-12-31T23:59:58.123+02:00\",\"kind\":\"request\",\"request\":1,\"session\":3,\"tool\":\"read_parameters\",\"arguments\":{\"numbers\":[\"P1\"]},\"decision\":\"permitted\"}",
                "{\"time\":\"2026-12-31T23:59:58.123+02:00\",\"kind\":\"result\",\"request\":1,\"ok\":true,\"answer\":{\"values\":[]},\"durationMs\":12}",
                "{\"time\":\"2026-12-31T23:59:58.123+02:00\",\"kind\":\"request\",\"request\":2,\"session\":3,\"tool\":\"search_devices\",\"decision\":\"refused\",\"reason\":\"not-permitted\"}",
                "{\"time\":\"2026-12-31T23:59:58.123+02:00\",\"kind\":\"request\",\"request\":3,\"length\":17,\"decision\":\"refused\",\"reason\":\"not-json\"}",
                "{\"time\":\"2026-12-31T23:59:58.123+02:00\",\"kind\":\"result\",\"request\":2,\"ok\":false,\"durationMs\":0}"
            }, File.ReadAllLines(PathOf("agent-2026-12-31-001")));
        }

        [Fact]
        public void KeysAreNeverWritten()
        {
            using (var log = Create())
            {
                var mixed = _key.Text.Replace("-", " ").ToLowerInvariant();
                log.BeginRequest(1, "x", new JsonTree { { "a", "see " + _token.Text + "!" }, { "b", JsonTree.List(new[] { "good", mixed }) }, { _token.Text, 1 }, { "c", "Bearer" } }, null);
                log.EndRequest(1, true, new JsonTree { { "deep", new JsonTree { { "key", _key.Text } } } }, TimeSpan.Zero);
            }

            var text = File.ReadAllText(PathOf("agent-2026-12-31-001"));
            Assert.DoesNotContain(_token.Text, text);
            Assert.DoesNotContain(_key.Text, text);
            Assert.Contains("\"arguments\":{\"a\":{\"hidden\":true},\"b\":[\"good\",{\"hidden\":true}],\"hidden\":1,\"c\":\"Bearer\"}", text);
            Assert.Contains("\"answer\":{\"deep\":{\"key\":{\"hidden\":true}}}", text);
        }

        [Fact]
        public void LongAnswersAreShortened()
        {
            using (var log = Create())
            {
                log.EndRequest(1, true, new JsonTree { { "a", new string('x', 60000) } }, TimeSpan.Zero);
                log.EndRequest(2, true, new JsonTree { { "a", string.Concat(Enumerable.Repeat("😀", 60000)) } }, TimeSpan.Zero);
                log.EndRequest(3, true, new JsonTree { { "ab", string.Concat(Enumerable.Repeat("😀", 60000)) } }, TimeSpan.Zero);
            }

            var lines = Read(PathOf("agent-2026-12-31-001"));
            Assert.False(lines[1].ContainsKey("shortened"));
            foreach (var line in lines.Skip(2))
            {
                Assert.Equal(true, line["shortened"]);
                var answer = Assert.IsType<string>(line["answer"]);
                Assert.InRange(answer.Length, 65535, 65536);
                Assert.Equal("{\"a", answer.Substring(0, 3));
                Assert.True(answer.IndexOf('\ufffd') < 0 && !char.IsHighSurrogate(answer.Last()));
            }
        }

        [Fact]
        public void ANewDayHasANewFile()
        {
            using (var log = Create())
            {
                log.Write("access", new JsonTree());
                _now = _now.AddSeconds(2);
                log.Write("access", new JsonTree());
                log.Write("access", new JsonTree());
            }

            Assert.Equal(new[] { "agent-2026-12-31-001.jsonl", "agent-2027-01-01-001.jsonl" }, Names);
            Assert.Equal(new[] { "start", "access" }, Read(PathOf("agent-2026-12-31-001")).Select(l => l["kind"]));
            Assert.Equal(new[] { "start", "access", "access" }, Read(PathOf("agent-2027-01-01-001")).Select(l => l["kind"]));
            Assert.Equal(PathOf("agent-2027-01-01-001"), AgentLog.GetNewest(LogFolder));
        }

        /// <summary>Another start goes on with the last file, also behind a line that was never finished.</summary>
        [Fact]
        public void GoesOnInTheLastFile()
        {
            using (var log = Create())
                log.Write("access", new JsonTree());
            File.AppendAllText(PathOf("agent-2026-12-31-001"), "{\"time\":\"20");
            using (var log = Create())
                log.Write("functions", new JsonTree());
            Assert.Single(Names);
            var lines = File.ReadAllLines(PathOf("agent-2026-12-31-001"));
            Assert.Equal((4, "{\"time\":\"20"), (lines.Length, lines[2]));
            Assert.Contains("\"functions\"", lines[3]);
        }

        [Fact]
        public void TwoProgramsHaveTheirOwnFiles()
        {
            using (var first = Create())
            using (var second = Create())
            {
                first.Write("access", new JsonTree());
                second.Write("functions", new JsonTree());
                first.Write("access", new JsonTree());
                second.Write("functions", new JsonTree());
                Assert.Equal(new[] { "start", "access", "access" }, Read(PathOf("agent-2026-12-31-001")).Select(l => l["kind"]));
                Assert.Equal(new[] { "start", "functions", "functions" }, Read(PathOf("agent-2026-12-31-002")).Select(l => l["kind"]));
            }
        }

        [Fact]
        public void SizeIsLimited()
        {
            Directory.CreateDirectory(LogFolder);
            var foreign = new[] { "agent-2026-12-31.jsonl", "agent-2020-01-01-001.jsonl.bak", "xagent-2020-01-01-001.jsonl", "agent-2020-01-01-1.jsonl", "notes.txt" };
            foreach (var name in foreign)
                File.WriteAllBytes(Path.Combine(LogFolder, name), new byte[30000]);
            File.WriteAllText(PathOf("agent-2026-12-30-007"), "{}\n");
            var written = 0;
            using (var log = Create())
            {
                (log.MaxFile, log.MaxAll) = (10000, 50000);
                for (; written < 100; written++)
                {
                    log.Write("access", new JsonTree { { "n", written }, { "text", new string('x', 1000) } });
                    var own = Directory.GetFiles(LogFolder).Where(f => !foreign.Contains(Path.GetFileName(f))).Select(f => new FileInfo(f).Length).ToList();
                    Assert.True(own.Sum() <= 50000 && own.All(l => l <= 10000), string.Join(" ", own));
                }
            }

            Assert.Equal(foreign.OrderBy(n => n), Names.Intersect(foreign).OrderBy(n => n));
            Assert.False(File.Exists(PathOf("agent-2026-12-30-007")));
            // Complete from some line on, with increasing numbers of the files.
            var files = Names.Except(foreign).ToList();
            Assert.True(files.Count >= 4);
            var rest = files.SelectMany(f => Read(Path.Combine(LogFolder, f)).Skip(1)).Select(l => (int)l["n"]).ToList();
            Assert.Equal(Enumerable.Range(100 - rest.Count, rest.Count), rest);
            Assert.All(files, f => Assert.Equal("start", Read(Path.Combine(LogFolder, f))[0]["kind"]));
            Assert.Equal(Path.Combine(LogFolder, files.Last()), AgentLog.GetNewest(LogFolder));
        }

        /// <summary>More than 999 on one day.</summary>
        [Fact]
        public void NumbersAreNotSortedAsText()
        {
            Directory.CreateDirectory(LogFolder);
            foreach (var number in new[] { "999", "1000" })
                File.WriteAllText(PathOf("agent-2026-12-31-" + number), new string(' ', 100) + "\n");
            using (var log = Create())
            {
                (log.MaxFile, log.MaxAll) = (100, 1000);
                log.Write("access", new JsonTree());
            }

            Assert.Equal(PathOf("agent-2026-12-31-1001"), AgentLog.GetNewest(LogFolder));
        }

        /// <summary>The disk is full, or the stick was taken out: it is told, and a later line is tried again (FR-043).</summary>
        [Fact]
        public void FailuresAreToldAndEnd()
        {
            var stream = new FullStream();
            using (var log = Create())
            {
                log.Open = path => stream;
                var changes = new List<bool>();
                log.Changed += (sender, e) => changes.Add(log.IsWorking);
                Assert.True(log.Write("access", new JsonTree()));
                stream.IsFull = true;
                Assert.Null(log.BeginRequest(1, "x", null, null));
                Assert.False(log.EndRequest(1, true, null, TimeSpan.Zero));
                Assert.False(log.IsWorking);
                stream.IsFull = false;
                Assert.Equal(2, log.BeginRequest(1, "x", null, null));
                Assert.Equal(new[] { false, true }, changes);
            }

            // Nothing is left of the lines that were not complete.
            var kinds = Encoding.UTF8.GetString(stream.Content.ToArray()).TrimEnd('\n').Split('\n').Select(l => (string)new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(l)["kind"]);
            Assert.Equal(new[] { "start", "access", "request" }, kinds);
        }

        [Fact]
        public void WorksWithoutAFolder()
        {
            File.WriteAllText(LogFolder, "a file");
            using (var log = Create())
            {
                Assert.False(log.Write("access", new JsonTree()));
                Assert.False(log.IsWorking);
                Assert.Null(AgentLog.GetNewest(LogFolder));
                File.Delete(LogFolder);
                Assert.True(log.Write("access", new JsonTree()));
            }
        }

        [Fact]
        public void RequestsComeAtTheSameTime()
        {
            using (var log = Create())
                Parallel.For(0, 200, i => log.EndRequest(log.BeginRequest(1, "x", new JsonTree { { "n", i } }, null).Value, true, null, TimeSpan.Zero));
            var lines = Read(PathOf("agent-2026-12-31-001")).Skip(1).ToList();
            Assert.Equal(Enumerable.Range(1, 200), lines.Where(l => (string)l["kind"] == "request").Select(l => (int)l["request"]));
            Assert.Equal(Enumerable.Range(1, 200), lines.Where(l => (string)l["kind"] == "result").Select(l => (int)l["request"]).OrderBy(n => n));
        }

        /// <summary>Takes half of a line before it fails.</summary>
        private sealed class FullStream : Stream
        {
            public MemoryStream Content { get; } = new MemoryStream();
            public bool IsFull { get; set; }
            public override bool CanRead => false;
            public override bool CanSeek => true;
            public override bool CanWrite => true;
            public override long Length => Content.Length;
            public override long Position { get => Content.Position; set => Content.Position = value; }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => Content.Seek(offset, origin);
            public override void SetLength(long value) => Content.SetLength(value);

            public override void Write(byte[] buffer, int offset, int count)
            {
                Content.Write(buffer, offset, IsFull ? count / 2 : count);
                if (IsFull)
                    throw new IOException("full");
            }
        }
    }
}
