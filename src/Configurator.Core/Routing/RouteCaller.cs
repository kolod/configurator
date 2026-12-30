using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Communication;

namespace Configurator.Core.Routing
{
    /// <summary>Makes the network connection to the address that the user gave, and to no other (FR-019).</summary>
    internal static class RouteCaller
    {
        /// <summary>Tries the addresses of the name one after the other.</summary>
        /// <exception cref="RouteException">None of them can be reached.</exception>
        /// <exception cref="OperationCanceledException"/>
        public static TcpClient Call(string host, int port, RouteTimes times, CancellationToken token)
        {
            var end = SystemClock.Instance.Elapsed + times.Connecting;
            var addresses = Wait(Dns.GetHostAddressesAsync(host), end)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork || a.AddressFamily == AddressFamily.InterNetworkV6).ToList();
            var failure = new RouteFailure(addresses.Count == 0 ? RouteFailureKind.NameUnknown : RouteFailureKind.NotReachable);
            for (var i = 0; i < addresses.Count; i++)
            {
                var now = SystemClock.Instance.Elapsed;
                var client = new TcpClient(addresses[i].AddressFamily) { NoDelay = true };
                try
                {
                    // One that does not answer leaves time for the others.
                    Wait(client.ConnectAsync(addresses[i], port).ContinueWith(t =>
                    {
                        t.GetAwaiter().GetResult();
                        return true;
                    }, TaskScheduler.Default), now + TimeSpan.FromTicks((end - now).Ticks / (addresses.Count - i)));
                    return client;
                }
                catch (RouteException e)
                {
                    client.Close();
                    failure = e.Failure;
                }
                catch
                {
                    client.Close();
                    throw;
                }
            }

            throw new RouteException(failure);

            T Wait<T>(Task<T> task, TimeSpan until)
            {
                try
                {
                    var rest = until - SystemClock.Instance.Elapsed;
                    if (task.Wait(rest > TimeSpan.Zero ? (int)rest.TotalMilliseconds : 0, token))
                        return task.Result;
                    // Nobody looks at it any more.
                    task.ContinueWith(t => t.Exception, TaskScheduler.Default);
                    throw new RouteException(RouteFailureKind.NotReachable);
                }
                catch (AggregateException e) when (e.GetBaseException() is SocketException error)
                {
                    throw new RouteException(RouteFailure.From(error), error);
                }
            }
        }
    }
}
