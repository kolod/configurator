using System;
using System.Collections.Generic;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Values;

namespace Configurator.Core.Communication
{
    /// <summary>One request to read, and the items whose values are in its answer. It can be used again.</summary>
    internal interface IReadRequest
    {
        IReadOnlyList<Item> Items { get; }

        /// <summary>The answer contains a value that must not be shown.</summary>
        bool IsSecret { get; }

        /// <summary>The same in as many requests as possible, for a device that does not answer a joint one; one part if it is none.</summary>
        IReadOnlyList<IReadRequest> Parts { get; }
    }

    /// <summary>
    /// Everything that sessions, readings and searches need of a protocol: it turns items into requests and answers into values. What is
    /// asked when, and what follows from an answer, does not belong here.
    /// </summary>
    internal interface IProtocolDriver : IDisposable
    {
        EchoMode Echo { get; }

        /// <summary>
        /// The new value in the device proves a write also after an answer that was not understood, because its answers to writes are often
        /// damaged and nothing between it and the program could have made the value up.
        /// </summary>
        bool IsProvedByReading { get; }

        /// <param name="unsupported">Items that cannot be read on this interface.</param>
        IReadOnlyList<IReadRequest> CreateRequests(IEnumerable<Item> items, out IReadOnlyList<Item> unsupported);

        ExchangeResult Read(IReadRequest request, CancellationToken token);

        /// <summary>The value of one item of a request that succeeded; null, with a reason, if there is none in the answer.</summary>
        RawValue Decode(Item item, IReadRequest request, ExchangeResult result, out UnreadReason reason);

        /// <summary>Whether a value of this type can be written there with one request.</summary>
        /// <param name="address">Null if there is none on this interface.</param>
        bool CanWrite(DeviceAddress address, DataType type);

        /// <summary>Sends one write, once. Only for <see cref="DeviceSession"/>.</summary>
        ExchangeResult Write(DeviceAddress address, DataType type, ByteOrder byteOrder, RawValue value, bool isSecret, CancellationToken token);
    }
}
