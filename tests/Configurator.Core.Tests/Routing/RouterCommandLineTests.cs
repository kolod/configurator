using System;
using System.Linq;
using Configurator.Core.Resources;
using Configurator.Core.Routing;
using Xunit;

namespace Configurator.Core.Tests.Routing
{
    /// <summary>The arguments in "Command line" of contracts/router-program.md (FR-024).</summary>
    public class RouterCommandLineTests
    {
        private static RouterCommandLine Parse(string arguments) => RouterCommandLine.Parse(arguments.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));

        [Fact]
        public void TakesEveryArgument()
        {
            var line = RouterCommandLine.Parse(new[] { "--name", " Hall\t3 ", "--key-file", @"C:\my keys\router.key", "--language", "UK", "--call", "office:50123", "--ports", "COM5, com7,COM5," });
            Assert.Null(line.Mistake);
            Assert.Equal((RouterCommand.Run, @"C:\my keys\router.key"), (line.Command, line.KeyFile));
            var settings = line.Settings;
            Assert.Equal(new[] { "COM5", "com7" }, settings.Ports);
            Assert.Equal((RouteDirection.Calls, "office", 50123), (settings.Direction, settings.Host, settings.NetworkPort));
            Assert.Equal(("Hall 3", "uk", null), (settings.Name, settings.Language, settings.Key));
        }

        [Fact]
        public void HasDefaults()
        {
            var line = Parse("--ports COM5 --listen");
            Assert.Null(line.Mistake);
            var settings = line.Settings;
            Assert.Equal((RouteDirection.Waits, null, Route.DefaultPort), (settings.Direction, settings.Host, settings.NetworkPort));
            Assert.Equal((Environment.MachineName, null, null), (settings.Name, settings.Language, line.KeyFile));
            Assert.Equal(50123, Parse("--listen 50123 --ports COM5").Settings.NetworkPort);
        }

        [Theory]
        [InlineData("--list", RouterCommand.ListPorts)]
        [InlineData("--new-key", RouterCommand.NewKey)]
        [InlineData("--help", RouterCommand.Help)]
        public void CommandsStandAlone(string argument, RouterCommand command)
        {
            Assert.Equal((command, null), (Parse(argument).Command, Parse(argument).Mistake));
            foreach (var line in new[] { Parse(argument + " --language de"), Parse("--language de " + argument) })
                Assert.Equal((command, null, "de"), (line.Command, line.Mistake, line.Settings.Language));
            foreach (var other in new[] { "--ports COM5", "--listen", "--call hall3", "--key-file x", "--name x" })
                Assert.Equal((RouterMistakeKind.NotAlone, argument), GetMistake(argument + " " + other));
            Assert.Equal(RouterMistakeKind.NotAlone, GetMistake("--list --new-key --help").Item1);
        }

        private static (RouterMistakeKind, string) GetMistake(string arguments)
        {
            var mistake = Parse(arguments).Mistake;
            Assert.NotNull(mistake);
            return (mistake.Kind, mistake.Text);
        }

        [Theory]
        [InlineData("hall3", "hall3", 47502)]
        [InlineData("192.168.1.35:502", "192.168.1.35", 502)]
        [InlineData("[2001:db8::1]:50123", "2001:db8::1", 50123)]
        [InlineData("[2001:db8::1]", "2001:db8::1", 47502)]
        [InlineData("2001:db8::1", "2001:db8::1", 47502)]
        public void TakesTheAddressToCall(string argument, string host, int port)
        {
            var line = Parse("--ports COM5 --call " + argument);
            Assert.Null(line.Mistake);
            Assert.Equal((RouteDirection.Calls, host, port), (line.Settings.Direction, line.Settings.Host, line.Settings.NetworkPort));
        }

        [Theory]
        [InlineData("", RouterMistakeKind.Missing, "--ports")]
        [InlineData("--listen", RouterMistakeKind.Missing, "--ports")]
        [InlineData("--language de", RouterMistakeKind.Missing, "--ports")]
        [InlineData("--port COM5 --listen", RouterMistakeKind.Unknown, "--port")]
        [InlineData("COM5", RouterMistakeKind.Unknown, "COM5")]
        [InlineData("--LIST", RouterMistakeKind.Unknown, "--LIST")]
        [InlineData("--list COM5", RouterMistakeKind.Unknown, "COM5")]
        [InlineData("--ports COM5 COM12 --listen", RouterMistakeKind.Unknown, "COM12")]
        [InlineData("--ports COM5 --ports COM12 --listen", RouterMistakeKind.Twice, "--ports")]
        [InlineData("--list --list", RouterMistakeKind.Twice, "--list")]
        [InlineData("--ports --listen", RouterMistakeKind.NoValue, "--ports")]
        [InlineData("--ports , --listen", RouterMistakeKind.NoValue, "--ports")]
        [InlineData("--ports COM5 --call", RouterMistakeKind.NoValue, "--call")]
        [InlineData("--ports COM5 --listen --key-file", RouterMistakeKind.NoValue, "--key-file")]
        [InlineData("--ports COM5 --listen --name", RouterMistakeKind.NoValue, "--name")]
        [InlineData("--ports COM5 --listen --name \u200E", RouterMistakeKind.NoValue, "--name")]
        [InlineData("--ports COM5 --listen --language", RouterMistakeKind.NoValue, "--language")]
        [InlineData("--ports COM5 --listen --language it", RouterMistakeKind.WrongLanguage, "it")]
        [InlineData("--help --language uk-UA", RouterMistakeKind.WrongLanguage, "uk-UA")]
        [InlineData("--ports COM5", RouterMistakeKind.NoWay, null)]
        [InlineData("--ports COM5 --listen --call hall3", RouterMistakeKind.BothWays, null)]
        [InlineData("--ports COM5 --listen 0", RouterMistakeKind.WrongPort, "0")]
        [InlineData("--ports COM5 --listen 65536", RouterMistakeKind.WrongPort, "65536")]
        [InlineData("--ports COM5 --listen -1", RouterMistakeKind.WrongPort, "-1")]
        [InlineData("--ports COM5 --listen abc", RouterMistakeKind.WrongPort, "abc")]
        [InlineData("--ports COM5 --call hall3:0", RouterMistakeKind.WrongAddress, "hall3:0")]
        [InlineData("--ports COM5 --call hall3:", RouterMistakeKind.WrongAddress, "hall3:")]
        [InlineData("--ports COM5 --call :47502", RouterMistakeKind.WrongAddress, ":47502")]
        [InlineData("--ports COM5 --call http://hall3", RouterMistakeKind.WrongAddress, "http://hall3")]
        [InlineData("--ports COM5 --call [::1", RouterMistakeKind.WrongAddress, "[::1")]
        [InlineData("--ports COM5 --call [::1]47502", RouterMistakeKind.WrongAddress, "[::1]47502")]
        [InlineData("--ports COM5 --call [::1]x:5", RouterMistakeKind.WrongAddress, "[::1]x:5")]
        [InlineData("--ports COM5 --call [hall3]:5", RouterMistakeKind.WrongAddress, "[hall3]:5")]
        [InlineData("--ports COM5 --call ]:5", RouterMistakeKind.WrongAddress, "]:5")]
        [InlineData("--ports COM5 --call []", RouterMistakeKind.WrongAddress, "[]")]
        public void NamesTheMistake(string arguments, RouterMistakeKind kind, string text) => Assert.Equal((kind, text), GetMistake(arguments));

        /// <summary>It is not repeated in the message either (FR-017a).</summary>
        [Fact]
        public void AKeyIsNoArgument()
        {
            var key = RouterKey.Create().Text;
            foreach (var arguments in new[] { "--key " + key, "--key=" + key, "--ports COM5 --listen " + "--key-file x " + key, key.ToLowerInvariant() })
                Assert.Equal((RouterMistakeKind.VisibleKey, null), GetMistake(arguments));
        }

        [Fact]
        public void AMistakeIsToldInTheWantedLanguage()
        {
            foreach (var language in TextTables.Languages)
                Assert.Equal(language, Parse("--wrong --language " + language).Settings.Language);
            Assert.Null(Parse("--wrong --language it").Settings.Language);
            Assert.Null(RouterCommandLine.Parse(new[] { "", "--language" }).Settings.Language);
        }

        /// <summary>A long name would be cut by the main program anyway.</summary>
        [Fact]
        public void TheNameIsShort() => Assert.Equal(100, Parse("--ports COM5 --listen --name " + new string('x', 200)).Settings.Name.Length);
    }
}
