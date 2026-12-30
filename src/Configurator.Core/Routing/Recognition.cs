using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using Configurator.Core.Communication;

namespace Configurator.Core.Routing
{
    /// <summary>Finds out who is at the other end, with one question that only reads (research R-8 and R-9 of specs/004-modbus-router).</summary>
    internal static class Recognition
    {
        private const int MaxReceived = 4096;
        private const int MacLength = 6;
        private const int SliceMs = 100;

        /// <returns>Null for a router of this project, otherwise what the converter tells about itself.</returns>
        /// <exception cref="RouteException">The other side has ended the connection.</exception>
        public static RouteIdentity Ask(TcpClient client, RouteTimes times, string address)
        {
            var stream = client.GetStream();
            var question = RouterMessage.Identify();
            var bytes = question.ToBytes();
            stream.Write(bytes, 0, bytes.Length);
            var received = new byte[MaxReceived];
            var (count, position) = (0, 0);
            var end = SystemClock.Instance.Elapsed + times.Recognition;
            while (SystemClock.Instance.Elapsed < end && count < received.Length)
            {
                // Unlike a time limit for reading, this leaves the connection usable.
                if (!client.Client.Poll(SliceMs * 1000, SelectMode.SelectRead))
                    continue;
                var added = stream.Read(received, count, received.Length - count);
                if (added == 0)
                    throw new RouteException(RouteFailureKind.NotARouter);
                count += added;
                for (var content = ModbusTcp.Find(received, count, question.Transaction, ref position, out var start); content != null;
                     content = ModbusTcp.Find(received, count, question.Transaction, ref position, out start))
                {
                    // A transparent converter whose adapter returns everything.
                    if (bytes.SequenceEqual(received.Skip(start).Take(position - start)))
                        continue;
                    var names = ReadNames(content);
                    if (Find(names, 0) == RouterMessage.Maker && Find(names, 1) == RouterMessage.Product)
                        return null;
                    return new RouteIdentity(RouteKind.Translating, null, Find(names, 0), Find(names, 1), Find(names, 2), ReadGreeting(received, start), address);
                }
            }

            return new RouteIdentity(RouteKind.Unknown, greeting: ReadGreeting(received, count), address: address);
        }

        /// <summary>Empty for a refusal and for an answer that cannot be read; both show the kind nevertheless.</summary>
        private static IReadOnlyDictionary<int, string> ReadNames(byte[] content)
        {
            try
            {
                if (content[1] == RouterMessage.Identification)
                    return new RouterMessage(0, content[1], content.Skip(2).ToArray()).ReadIdentity();
            }
            catch (FormatException)
            {
            }

            return new Dictionary<int, string>();
        }

        private static string Find(IReadOnlyDictionary<int, string> names, int number) => names.TryGetValue(number, out var name) ? name : null;

        /// <summary>A text, or the address of the network adapter; null for everything else.</summary>
        private static string ReadGreeting(byte[] received, int count)
        {
            var bytes = received.Take(count).ToArray();
            if (count > 0 && bytes.All(b => b >= ' ' && b <= '~' || b == '\r' || b == '\n' || b == '\t'))
                return Encoding.ASCII.GetString(bytes);
            return count == MacLength ? BitConverter.ToString(bytes) : null;
        }
    }
}
