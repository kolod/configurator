using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using Configurator.Core.Communication.Ports;

namespace Configurator.Core.Routing
{
    /// <summary>One network connection to a converter. It notices its end also at rest.</summary>
    internal sealed class ConverterStream : IDisposable
    {
        /// <summary>Of signs of life that nobody reads, only the newest are kept.</summary>
        private const int MaxKept = 4096;

        private const int WriteTimeoutMs = 5000;
        private const int KeepAliveMs = 10000;
        private const int KeepAliveIntervalMs = 1000;

        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly Action<ConverterStream> _onEnd;
        private readonly object _lock = new object();
        private readonly List<byte> _received = new List<byte>();
        private bool _isDisposed;

        /// <param name="onEnd">Called on any thread when the other side has ended the connection.</param>
        public ConverterStream(TcpClient client, Action<ConverterStream> onEnd)
        {
            _client = client;
            _onEnd = onEnd;
            _stream = client.GetStream();
            _stream.WriteTimeout = WriteTimeoutMs;
            // A part of TCP, of which neither converter nor device sees anything.
            client.Client.IOControl(IOControlCode.KeepAliveValues,
                BitConverter.GetBytes(1).Concat(BitConverter.GetBytes(KeepAliveMs)).Concat(BitConverter.GetBytes(KeepAliveIntervalMs)).ToArray(), null);
            new Thread(Receive) { IsBackground = true, Name = "Converter" }.Start();
        }

        public bool IsOpen { get; private set; } = true;

        /// <exception cref="PortException">The connection has ended.</exception>
        public void Write(byte[] data)
        {
            try
            {
                _stream.Write(data, 0, data.Length);
            }
            catch (Exception e) when (IsEnd(e))
            {
                throw CreateLost();
            }
        }

        /// <summary>Waits until something is there, but not longer than given.</summary>
        /// <returns>0 if nothing came.</returns>
        /// <exception cref="PortException">The connection has ended.</exception>
        public int Read(byte[] buffer, TimeSpan wait)
        {
            lock (_lock)
            {
                if (_received.Count == 0 && IsOpen)
                    Monitor.Wait(_lock, wait);
                var count = Math.Min(buffer.Length, _received.Count);
                if (count == 0 && !IsOpen)
                    throw CreateLost();
                _received.CopyTo(0, buffer, 0, count);
                _received.RemoveRange(0, count);
                return count;
            }
        }

        public void Discard()
        {
            lock (_lock)
                _received.Clear();
        }

        /// <summary>Without a farewell: the converter notices the end at once, and the network port is free for its next call.</summary>
        public void Dispose()
        {
            lock (_lock)
                _isDisposed = true;
            try
            {
                _client.LingerState = new LingerOption(true, 0);
            }
            catch (Exception e) when (IsEnd(e))
            {
            }

            _client.Close();
        }

        private static PortException CreateLost() => new PortException(new PortFailure(PortFailureKind.ConnectionLost, 0));

        private void Receive()
        {
            var chunk = new byte[1024];
            try
            {
                for (var count = _stream.Read(chunk, 0, chunk.Length); count > 0; count = _stream.Read(chunk, 0, chunk.Length))
                    lock (_lock)
                    {
                        _received.AddRange(chunk.Take(count));
                        if (_received.Count > MaxKept)
                            _received.RemoveRange(0, _received.Count - MaxKept);
                        Monitor.PulseAll(_lock);
                    }
            }
            catch (Exception e) when (IsEnd(e))
            {
            }

            bool isDisposed;
            lock (_lock)
            {
                IsOpen = false;
                isDisposed = _isDisposed;
                Monitor.PulseAll(_lock);
            }

            if (!isDisposed)
                _onEnd(this);
        }

        private static bool IsEnd(Exception e) => e is IOException || e is SocketException || e is ObjectDisposedException || e is InvalidOperationException;
    }
}
