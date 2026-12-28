using System.Linq;
using System.Text;
using Configurator.Core.Problems;
using Configurator.Core.Text;
using Xunit;

namespace Configurator.Core.Tests.Text
{
    public class YamlNodeReaderTests
    {
        private static TextNode Read(string yaml, out ProblemList problems)
        {
            problems = new ProblemList("t.yaml");
            return YamlNodeReader.Read(Encoding.UTF8.GetBytes(yaml), problems);
        }

        private static Problem Single(string yaml)
        {
            Read(yaml, out var problems);
            return Assert.Single(problems.Items);
        }

        [Fact]
        public void KeepsPositionsOfNestedNodes()
        {
            var root = Read("a: 1\nb:\n  - x\n  - { c: y }\n", out var problems);
            Assert.Empty(problems.Items);
            var list = root.Entries[1].Value;
            Assert.Equal(NodeKind.Sequence, list.Kind);
            var y = list.Items[1].Entries[0];
            Assert.Equal(4, y.Key.Line);
            Assert.Equal(7, y.Key.Column);
            Assert.Equal("y", y.Value.Value);
        }

        [Theory]
        [InlineData("010")]
        [InlineData("No")]
        [InlineData("0x10")]
        [InlineData("1.10")]
        public void KeepsPlainScalarsAsText(string text)
        {
            var root = Read("a: " + text, out var problems);
            Assert.Empty(problems.Items);
            Assert.Equal(text, root.Entries[0].Value.Value);
            Assert.False(root.Entries[0].Value.IsQuoted);
        }

        [Theory]
        [InlineData("a: 1\nb: &x 2\n", 2)]
        [InlineData("a: 1\nb: 2\nc: *x\n", 3)]
        [InlineData("a: !!str 1\n", 1)]
        [InlineData("a: !<!System.IO.FileInfo> {}\n", 1)]
        public void ForbidsAnchorsAliasesAndTags(string yaml, int line)
        {
            var problem = Single(yaml);
            Assert.Equal(ProblemCode.ForbiddenYaml, problem.Code);
            Assert.Equal(line, problem.Line);
        }

        [Fact]
        public void ReportsDuplicateKeyAtSecondKey()
        {
            var problem = Single("a: 1\nb: 2\na: 3\n");
            Assert.Equal(ProblemCode.Duplicate, problem.Code);
            Assert.Equal(3, problem.Line);
        }

        [Theory]
        [InlineData("")]
        [InlineData("# only a comment\n")]
        [InlineData("a: 1\n---\nb: 2\n")]
        [InlineData("a:\n\tb: 1\n")]
        [InlineData("a: [1\nb: 2\n")]
        [InlineData("a: 1\nb: [1, 2\n")]
        [InlineData("a: \"unclosed\n")]
        [InlineData("{ a: 1\n")]
        public void ReportsSyntaxErrorsWithPosition(string yaml)
        {
            Assert.Null(Read(yaml, out var problems));
            var problem = Assert.Single(problems.Items);
            Assert.Equal(ProblemCode.Syntax, problem.Code);
            Assert.True(problem.Line >= 1);
        }

        [Theory]
        [InlineData("a: 1\nb:\n\tc: 1\n", 3, true)]
        [InlineData("a: 1\nb:\n\n  # note\n\tc: 1\n", 5, true)]
        [InlineData("a:\n  b: 1\n\tc: 1\n", 3, true)]
        [InlineData("a: 1\nb: x: y\nc:\n\td: 1\n", 2, false)]
        [InlineData("a: 1\nb: @x\n", 2, false)]
        [InlineData("a: 1\nb:\n  c: 1\n d: 2\n", 4, false)]
        [InlineData("a: 1\nb: [1, 2\nc: 3\n", 2, false)]
        public void LocatesSyntaxErrors(string yaml, int line, bool isTab)
        {
            var problem = Single(yaml);
            Assert.Equal(line, problem.Line);
            Assert.Equal(isTab ? Term.TabIndentation : Term.InvalidSyntax, problem.Arguments[0]);
        }

        [Fact]
        public void ReportsInvalidUtf8()
        {
            var problems = new ProblemList("t.yaml");
            Assert.Null(YamlNodeReader.Read(new byte[] { (byte)'a', (byte)':', (byte)' ', 0xFF }, problems));
            Assert.Equal(ProblemCode.Syntax, problems.Items.Single().Code);
        }

        [Fact]
        public void AcceptsByteOrderMarkAndWindowsLineEnds()
        {
            var problems = new ProblemList("t.yaml");
            var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("a: 1\r\nb: 2\r\n")).ToArray();
            var root = YamlNodeReader.Read(bytes, problems);
            Assert.Empty(problems.Items);
            Assert.Equal("a", root.Entries[0].Key.Value);
            Assert.Equal(2, root.Entries[1].Key.Line);
        }

        [Theory]
        [InlineData(32, true)]
        [InlineData(33, false)]
        [InlineData(20000, false)]
        public void LimitsNesting(int depth, bool accepted)
        {
            Read(new string('[', depth) + new string(']', depth), out var problems);
            if (accepted)
                Assert.Empty(problems.Items);
            else
                Assert.Equal(ProblemCode.LimitExceeded, Assert.Single(problems.Items).Code);
        }

        [Fact]
        public void LimitsSize()
        {
            var problem = Single(new string('#', ReadLimits.MaxFileBytes + 1));
            Assert.Equal(ProblemCode.LimitExceeded, problem.Code);
        }
    }
}
