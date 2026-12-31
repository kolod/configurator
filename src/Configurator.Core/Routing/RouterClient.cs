using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;

namespace Configurator.Core.Routing
{
    /// <summary>
    /// The work of a router for the main program that has proved the key ("After the authentication" in
    /// specs/004-modbus-router/contracts/router-exchange.md). One thread reads, so that signs of life and withdrawals are answered during a
    /// request; another one uses the line. The line is released at the end in any case.
    /// </summary>
    internal sealed class RouterClient
    {
        private readonly ProtectedStream _stream;
        private readonly RouterSettings _settings;
        private readonly RouterAccess _access;
        private readonly AdapterMemory _adapters;
        private readonly Action<Func<RouterStatus, RouterStatus>> _report;
        private readonly BlockingCollection<Work> _work = new BlockingCollection<Work>();
        private readonly object _lock = new object();

        /// <summary>The request that is not answered yet, or null.</summary>
        private Work _present;

        private bool _isStopping;
        private Timer _loss;

        // Only on the thread that uses the line.
        private ILine _line;
        private int _lineNumber;

        /// <param name="report">Changes the status of the router.</param>
        public RouterClient(ProtectedStream stream, RouterSettings settings, RouterAccess access, AdapterMemory adapters, Action<Func<RouterStatus, RouterStatus>> report)
        {
            _stream = stream;
            _settings = settings;
            _access = access;
            _adapters = adapters;
            _report = report;
        }

        /// <summary>Tells a second main program that the router is in use, whatever it asks for.</summary>
        public static void Refuse(ProtectedStream stream, RouterAccess access)
        {
            using (stream)
            using (new Timer(state => stream.Dispose(), null, access.Times.Protection, Timeout.InfiniteTimeSpan))
            {
                try
                {
                    // The refusal has arrived when the other side ends the connection.
                    for (var request = stream.Read(); request != null; request = stream.Read())
                        stream.Write(request.Refuse(RouterMessage.InUse, GetClock(access)));
                }
                catch (Exception e) when (IsEnd(e))
                {
                }
            }
        }

        /// <summary>Works until the connection has ended and the line is released.</summary>
        public void Run()
        {
            var worker = new Thread(UseLine) { IsBackground = true, Name = "Router line" };
            using (_stream)
            using (_loss = new Timer(state => _stream.Dispose(), null, _access.Times.Loss, Timeout.InfiniteTimeSpan))
            {
                worker.Start();
                try
                {
                    for (var request = _stream.Read(); request != null; request = _stream.Read())
                    {
                        lock (_lock)
                            if (!_isStopping)
                                _loss.Change(_access.Times.Loss, Timeout.InfiniteTimeSpan);
                        Receive(request);
                    }
                }
                catch (Exception e) when (IsEnd(e))
                {
                }

                // What has not been sent yet must not be sent any more: nobody would learn the result.
                lock (_lock)
                {
                    _isStopping = true;
                    _present?.Withdraw();
                    _work.CompleteAdding();
                }

                worker.Join();
            }

            _work.Dispose();
        }

        /// <summary>Finishes the present request, tells the main program and ends the connection.</summary>
        public void Stop()
        {
            lock (_lock)
            {
                if (_isStopping)
                    return;
                _isStopping = true;
                _work.Add(new Work(RouterMessage.Stopping()));
            }
        }

        private static uint GetClock(RouterAccess access) => (uint)(long)access.Clock.Elapsed.TotalMilliseconds;

        private static bool IsEnd(Exception e) => e is IOException || e is ObjectDisposedException || e is FormatException || e is InvalidOperationException;

        private void Receive(RouterMessage request)
        {
            switch (request.Function)
            {
                case RouterMessage.Living:
                    break;
                case RouterMessage.Withdrawing:
                    var withdrawn = request.ReadWithdrawn();
                    lock (_lock)
                        if (_present?.Request.Transaction == withdrawn)
                            _present.Withdraw();
                    break;
                default:
                    lock (_lock)
                    {
                        if (_isStopping)
                            return;
                        if (_present != null)
                            throw new FormatException("Only one request at a time.");
                        _present = new Work(request);
                        _work.Add(_present);
                    }

                    return;
            }

            _stream.Write(request.AnswerDone(GetClock(_access)));
        }

        private void UseLine()
        {
            try
            {
                foreach (var work in _work.GetConsumingEnumerable())
                {
                    if (work.Request.IsStopping)
                    {
                        Release();
                        // The main program ends the connection; if it does not, this side does.
                        _stream.Write(work.Request);
                        _loss.Change(_access.Times.Farewell, Timeout.InfiniteTimeSpan);
                        continue;
                    }

                    var answer = Answer(work);
                    lock (_lock)
                        _present = null;
                    _stream.Write(answer);
                }
            }
            catch (Exception e) when (IsEnd(e))
            {
                _stream.Dispose();
            }
            finally
            {
                Release();
            }
        }

        private RouterMessage Answer(Work work)
        {
            var request = work.Request;
            try
            {
                switch (request.Function)
                {
                    case RouterMessage.Information:
                        var lines = GetLines();
                        return request.AnswerInformation(GetClock(_access), _settings.Name, _settings.Version, lines);
                    case RouterMessage.Opening:
                        var (number, settings) = request.ReadOpenLine();
                        if (number < 1 || number > _settings.Ports.Count)
                            throw new FormatException("There is no such line.");
                        var failure = Open(number, settings);
                        return request.AnswerOpenLine(GetClock(_access), failure);
                    case RouterMessage.Passing:
                    case RouterMessage.PassingOven:
                        var result = PassOn(work);
                        return request.AnswerPassOn(GetClock(_access), result);
                    case RouterMessage.Releasing:
                        Release();
                        return request.AnswerDone(GetClock(_access));
                    default:
                        return request.Refuse(RouterMessage.UnknownFunction, GetClock(_access));
                }
            }
            catch (FormatException)
            {
                return request.Refuse(RouterMessage.WrongData, GetClock(_access));
            }
        }

        /// <summary>A port whose adapter is missing at the moment is offered too; opening it tells what is wrong.</summary>
        private IReadOnlyList<RemoteLine> GetLines()
        {
            var present = _access.GetAdapters();
            return _settings.Ports.Select((port, i) =>
            {
                var adapter = Find(present, port);
                return new RemoteLine(i + 1, port, adapter.Name, adapter.Serial, adapter.Vid, adapter.Pid);
            }).ToList();
        }

        /// <summary>For the main program it keeps the name under which it was chosen.</summary>
        private AdapterInfo Find(IReadOnlyList<AdapterInfo> present, string port) => _adapters.Find(port, present) ?? new AdapterInfo(port, null, null, null);

        /// <summary>Opens the line, or changes the settings of the open one. Null after success.</summary>
        private PortFailure Open(int number, SerialConnection settings)
        {
            var port = _settings.Ports[number - 1];
            try
            {
                if (_line != null && _lineNumber != number)
                    Release();
                if (_line == null)
                    _line = _access.OpenLine(Find(_access.GetAdapters(), port), settings);
                else
                    _line.Configure(settings);
                _lineNumber = number;
                _report(s => s.WithLine(port, settings));
                return null;
            }
            catch (PortException e)
            {
                Fail(port, e.Failure);
                return e.Failure;
            }
        }

        private LineResult PassOn(Work work)
        {
            var (number, request, validUntil) = work.Request.ReadPassOn();
            if (_line == null || number != _lineNumber)
                throw new FormatException("The line is not open.");
            // Negative if it is over; the clock wraps around.
            var rest = (int)(validUntil - GetClock(_access));
            var limited = new LineRequest(request.Frame, request.Echo, request.Timeout, request.Pause, request.AnswerLength,
                _access.Clock.Elapsed + Milliseconds.ToTime(rest), request.Protocol);
            var result = _line.Exchange(limited, work.Token);
            if (result.SentAt != null)
                _report(s => s.WithRequest(result.Received.Length > 0));
            if (result.Status == LineStatus.PortFailed)
                Fail(_settings.Ports[number - 1], result.Failure);
            return result;
        }

        private void Fail(string port, PortFailure failure)
        {
            _line?.Dispose();
            _line = null;
            _report(s => s.WithFailedLine(port, failure));
        }

        private void Release()
        {
            if (_line == null)
                return;
            _line.Dispose();
            _line = null;
            _report(s => s.WithLine(null, null));
        }

        private sealed class Work
        {
            private readonly CancellationTokenSource _source = new CancellationTokenSource();

            public Work(RouterMessage request) => Request = request;

            public RouterMessage Request { get; }
            public CancellationToken Token => _source.Token;

            /// <summary>Has an effect until it is sent.</summary>
            public void Withdraw() => _source.Cancel();
        }
    }
}
