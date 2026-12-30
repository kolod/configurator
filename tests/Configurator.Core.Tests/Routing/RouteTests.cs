using System;
using System.Linq;
using System.Net.Sockets;
using Configurator.Core.Communication;
using Configurator.Core.Problems;
using Configurator.Core.Routing;
using Xunit;

namespace Configurator.Core.Tests.Routing
{
    /// <summary>The rules of data-model.md for routes and what the other side tells.</summary>
    public class RouteTests
    {
        [Theory]
        [InlineData("192.168.1.20")]
        [InlineData("fe80::1")]
        [InlineData("hall-3")]
        [InlineData("hall3.example.org")]
        public void HostsAreNamesOrAddresses(string host) =>
            Assert.Equal(host, new Route(RouteDirection.Calls, " " + host + " ", 47502, RouteKind.Router).Host);

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("a b")]
        [InlineData("host:502")]
        [InlineData("[fe80::1]")]
        [InlineData("http://host")]
        [InlineData("host/path")]
        [InlineData("host\n")]
        public void OtherTextsAreNoHosts(string host)
        {
            Assert.False(Route.IsHost(host));
            if (host?.Trim() == host)
                Assert.Throws<ArgumentException>(() => new Route(RouteDirection.Calls, host, 47502, RouteKind.Router));
        }

        [Fact]
        public void LimitsOfHostAndPort()
        {
            Assert.False(Route.IsHost(string.Join(".", Enumerable.Repeat(new string('a', 50), 6))));
            foreach (var port in new[] { 0, -1, 65536 })
                Assert.Throws<ArgumentOutOfRangeException>(() => new Route(RouteDirection.Waits, "", port, RouteKind.Router));
            Assert.Throws<ArgumentException>(() => new Route(RouteDirection.Waits, "host", 1, RouteKind.Router));
            Assert.Equal("", new Route(RouteDirection.Waits, null, 65535, RouteKind.Router).Host);
        }

        [Fact]
        public void RoutesAreComparedWithoutTheName()
        {
            var route = new Route(RouteDirection.Calls, "Hall", 502, RouteKind.Router, "first");
            var same = new Route(RouteDirection.Calls, "hall", 502, RouteKind.Router, "second");
            Assert.Equal(route, same);
            Assert.Equal(route.GetHashCode(), same.GetHashCode());
            Assert.NotEqual(route, new Route(RouteDirection.Calls, "hall", 503, RouteKind.Router));
            Assert.NotEqual(route, new Route(RouteDirection.Calls, "hall", 502, RouteKind.Transparent));
            Assert.NotEqual(route, new Route(RouteDirection.Calls, "hall2", 502, RouteKind.Router));
            Assert.NotEqual(route, new Route(RouteDirection.Waits, "", 502, RouteKind.Router));
        }

        [Theory]
        [InlineData(null, null)]
        [InlineData(" \t ", null)]
        [InlineData("Hall 3", "Hall 3")]
        [InlineData("a\r\nb\0", "a  b")]
        [InlineData("a\u202Eb\u2028c", "a b c")] // would turn the direction of the text around it
        public void WhatTheOtherSideTellsIsCleaned(string told, string expected)
        {
            var identity = new RouteIdentity(RouteKind.Translating, told, told, told, told, told);
            Assert.All(new[] { identity.Name, identity.Manufacturer, identity.Model, identity.Version, identity.Greeting, new Route(RouteDirection.Waits, "", 1, RouteKind.Router, told).Name },
                t => Assert.Equal(expected, t));
        }

        [Fact]
        public void LongTextsAreCutBetweenCharacters()
        {
            Assert.Equal(new string('a', 100), new RouteIdentity(RouteKind.Unknown, new string('a', 500)).Name);
            Assert.Equal(new string('a', 99), new RouteIdentity(RouteKind.Unknown, new string('a', 99) + "\U0001F600").Name);
        }

        [Theory]
        [InlineData(SocketError.ConnectionRefused, RouteFailureKind.NotReachable)]
        [InlineData(SocketError.TimedOut, RouteFailureKind.NotReachable)]
        [InlineData(SocketError.HostNotFound, RouteFailureKind.NameUnknown)]
        [InlineData(SocketError.AddressAlreadyInUse, RouteFailureKind.PortInUse)]
        [InlineData(SocketError.AccessDenied, RouteFailureKind.NotAllowed)]
        [InlineData(SocketError.NoBufferSpaceAvailable, RouteFailureKind.Other)]
        public void ErrorsOfTheNetworkHaveACause(SocketError error, RouteFailureKind expected)
        {
            var failure = RouteFailure.From(new SocketException((int)error));
            Assert.Equal((expected, (int)error), (failure.Kind, failure.SystemCode));
        }

        [Fact]
        public void EveryFailureHasItsOwnText()
        {
            foreach (var language in ProblemText.Languages)
            {
                var texts = Enum.GetValues(typeof(RouteFailureKind)).Cast<RouteFailureKind>().Select(k => DeviceText.Get(new RouteFailure(k, 7), language)).ToList();
                Assert.Equal(texts.Count, texts.Distinct().Count());
                Assert.All(texts, t => Assert.DoesNotContain("{", t));
            }

            Assert.Contains("7", DeviceText.Get(new RouteFailure(RouteFailureKind.Other, 7), "en"));
        }
    }
}
