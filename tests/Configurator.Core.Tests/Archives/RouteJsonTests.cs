using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Problems;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Archives
{
    /// <summary>The way to a router in a version (specs/004-modbus-router/data-model.md, "connection.route").</summary>
    public class RouteJsonTests
    {
        private static readonly DeviceDescription Relay = DescriptionFixtures.Device("relay.yaml");
        private static readonly ModbusRtuConnection Settings = new ModbusRtuConnection(19200, new SerialFrame('E', 1), 3);

        private static ValueVersion Version(Route route) => new ValueVersion(Relay, ArchiveFixtures.Time, ValueOrigin.Device, "1", ArchiveFixtures.Values(),
            connection: new ConnectionData(Relay.Interfaces[0], Settings, new AdapterIdentity("A1", "0403", "6001", "COM5"), route));

        private static ConnectionData Read(string route, out IReadOnlyList<Problem> problems)
        {
            var json = "{ \"format\": 1, \"created\": \"2026-12-28T09:30:15+02:00\", \"origin\": \"device\", \"complete\": false, \"program\": \"1.0\", " +
                       "\"description\": { \"id\": \"example.relay1\", \"revision\": 1 }, \"values\": {}, \"connection\": { \"interface\": \"rs485\", \"type\": \"modbus-rtu\", " +
                       "\"adapter\": { \"lastPort\": \"COM5\" }, \"baudRate\": 19200, \"frame\": \"8E1\", \"address\": 3" + route + " } }";
            var version = ArchiveFixtures.Read(json, Relay, out problems);
            Assert.NotNull(version);
            return version.Connection;
        }

        [Theory]
        [InlineData(RouteDirection.Calls, "192.168.1.20", 47502, RouteKind.Router, "Hall 3")]
        [InlineData(RouteDirection.Calls, "fe80::1", 1, RouteKind.Translating, null)]
        [InlineData(RouteDirection.Calls, "gateway.example", 65535, RouteKind.Transparent, "O'Neil \"5\" \\ Цех")]
        [InlineData(RouteDirection.Waits, "", 502, RouteKind.Router, "Hall 3")]
        public void TheRouteReturnsUnchanged(RouteDirection direction, string host, int port, RouteKind kind, string name)
        {
            var route = new Route(direction, host, port, kind, name);
            var json = ArchiveFixtures.Write(Version(route), Relay);
            Assert.Equal(direction == RouteDirection.Calls, json.Contains("\"host\""));
            Assert.Equal(name != null, json.Contains("\"name\""));
            var read = ArchiveFixtures.Read(json, Relay, out var problems).Connection;
            Assert.Empty(problems);
            Assert.Equal(route, read.Route);
            Assert.Equal(name, read.Route.Name);
            Assert.Equal(Settings, read.Settings);
            Assert.Equal("COM5", read.Adapter.LastPort);
        }

        /// <summary>The exact form, because files are exchanged between versions of the program.</summary>
        [Fact]
        public void TheWrittenFormIsTheOneOfTheContract()
        {
            var json = ArchiveFixtures.Write(Version(new Route(RouteDirection.Calls, "10.0.0.5", 47502, RouteKind.Router, "Hall 3")), Relay);
            var compact = string.Concat(json.Where(c => !char.IsWhiteSpace(c)));
            Assert.Contains("\"lastPort\":\"COM5\"},\"route\":{\"direction\":\"calls\",\"kind\":\"router\",\"host\":\"10.0.0.5\",\"port\":47502,\"name\":\"Hall3\"},\"baudRate\"", compact);
        }

        [Fact]
        public void ADirectConnectionHasNoRoute()
        {
            Assert.DoesNotContain("route", ArchiveFixtures.Write(Version(null), Relay));
            foreach (var none in new[] { "", ", \"route\": null" })
            {
                var read = Read(none, out var problems);
                Assert.Empty(problems);
                Assert.Null(read.Route);
                Assert.Equal(Settings, read.Settings);
            }
        }

        /// <summary>Without the route it would be a direct connection, perhaps to another device; so it has no settings to propose.</summary>
        [Theory]
        [InlineData("{}", "direction, kind, port")]
        [InlineData("5", "route")]
        [InlineData("[]", "route")]
        [InlineData("{ \"kind\": \"router\", \"host\": \"a\", \"port\": 1 }", "direction")]
        [InlineData("{ \"direction\": \"both\", \"kind\": \"router\", \"host\": \"a\", \"port\": 1 }", "direction")]
        [InlineData("{ \"direction\": \"calls\", \"host\": \"a\", \"port\": 1 }", "kind")]
        [InlineData("{ \"direction\": \"calls\", \"kind\": \"unknown\", \"host\": \"a\", \"port\": 1 }", "kind")]
        [InlineData("{ \"direction\": \"calls\", \"kind\": \"router\", \"port\": 1 }", "host")]
        [InlineData("{ \"direction\": \"calls\", \"kind\": \"router\", \"host\": \"\", \"port\": 1 }", "host")]
        [InlineData("{ \"direction\": \"calls\", \"kind\": \"router\", \"host\": \"a b\", \"port\": 1 }", "host")]
        [InlineData("{ \"direction\": \"calls\", \"kind\": \"router\", \"host\": 5, \"port\": 1 }", "host")]
        [InlineData("{ \"direction\": \"waits\", \"kind\": \"router\", \"host\": \"a\", \"port\": 1 }", "host")]
        [InlineData("{ \"direction\": \"calls\", \"kind\": \"router\", \"host\": \"a\" }", "port")]
        [InlineData("{ \"direction\": \"calls\", \"kind\": \"router\", \"host\": \"a\", \"port\": 0 }", "port")]
        [InlineData("{ \"direction\": \"calls\", \"kind\": \"router\", \"host\": \"a\", \"port\": 65536 }", "port")]
        [InlineData("{ \"direction\": \"calls\", \"kind\": \"router\", \"host\": \"a\", \"port\": 1.5 }", "port")]
        [InlineData("{ \"direction\": \"waits\", \"kind\": \"router\", \"port\": 1, \"name\": 7 }", "name")]
        public void AnImpossibleRouteGivesAWarningAndNoConnection(string route, string fields)
        {
            var read = Read(", \"route\": " + route, out var problems);
            var problem = Assert.Single(problems);
            Assert.Equal((Severity.Warning, ProblemCode.InvalidRoute, "connection"), (problem.Severity, problem.Code, problem.Subject));
            Assert.Equal(fields, Assert.Single(problem.Arguments));
            Assert.Null(read.Route);
            Assert.Null(read.Settings);
        }

        [Fact]
        public void UnknownFieldsAreIgnoredWithAWarning()
        {
            var read = Read(", \"route\": { \"direction\": \"waits\", \"kind\": \"router\", \"port\": 7, \"key\": \"x\" }", out var problems);
            Assert.Equal("unknown-field", ArchiveFixtures.Codes(problems));
            Assert.Equal(new Route(RouteDirection.Waits, "", 7, RouteKind.Router), read.Route);
            Assert.Equal(Settings, read.Settings);
        }

        /// <summary>The name comes from another computer.</summary>
        [Fact]
        public void ANameCannotDisguiseTheText()
        {
            var read = Read(", \"route\": { \"direction\": \"waits\", \"kind\": \"router\", \"port\": 7, \"name\": \"A\\u202EB\\n" + new string('x', 200) + "\" }", out _);
            Assert.StartsWith("A B x", read.Route.Name);
            Assert.Equal(100, read.Route.Name.Length);
        }
    }
}
