using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Configurator.Core.Archives;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Values;

namespace Configurator.Core.Communication
{
    /// <summary>A session, or the reason why there is none.</summary>
    public sealed class OpenResult
    {
        internal OpenResult(DeviceSession session, ExchangeResult failure, FrameRecord frames)
        {
            Session = session;
            Failure = failure;
            Frames = frames;
        }

        /// <summary>Null after a failure; the port is released then.</summary>
        public DeviceSession Session { get; }

        public ExchangeResult Failure { get; }

        /// <summary>What was exchanged, also when it failed.</summary>
        public FrameRecord Frames { get; }
    }

    /// <summary>
    /// A connected device. The port is held until <see cref="Dispose"/> or a port error. Operations block and are for
    /// one thread at a time.
    /// </summary>
    public sealed class DeviceSession : IDisposable
    {
        private static readonly TimeSpan PauseSlice = Milliseconds.ToTime(100);

        private readonly IProtocolDriver _driver;
        private readonly IClock _clock;

        private IValueLookup _identification = ValueLookup.Empty;
        private readonly ReadingMemory _memory = new ReadingMemory();
        private int _isBusy;
        private volatile bool _isDisposed;

        private DeviceSession(DeviceDescription description, ConnectionAttempt attempt, IProtocolDriver driver, FrameRecord frames,
            IClock clock)
        {
            Description = description;
            Attempt = attempt;
            Frames = frames;
            _driver = driver;
            _clock = clock;
            Identity = IdentityComparer.GetIdentity(description, _identification);
            IsConverterAccepted = !attempt.Adapter.IsConverter;
        }

        public DeviceDescription Description { get; }
        public ConnectionAttempt Attempt { get; }
        public FrameRecord Frames { get; }

        /// <summary>What the device tells about itself; read when opening and at the start of a whole reading.</summary>
        public DeviceIdentity Identity { get; private set; }

        /// <summary>
        /// Opens the port and reads the items named in "identification". It fails when the port cannot be used, when it
        /// is cancelled, and when the device answers none of these requests.
        /// </summary>
        /// <param name="options">Null for the defaults.</param>
        /// <exception cref="ArgumentException">The attempt is not one for a serial interface of the description, or its protocol cannot use the route.</exception>
        public static OpenResult Open(DeviceDescription description, ConnectionAttempt attempt, SessionOptions options,
            CancellationToken token) =>
            Open(description, attempt, options, token, SerialLine.Open, SystemClock.Instance);

        internal static OpenResult Open(DeviceDescription description, ConnectionAttempt attempt, SessionOptions options,
            CancellationToken token, Func<AdapterInfo, SerialConnection, ILine> openLine, IClock clock)
        {
            if (description == null)
                throw new ArgumentNullException(nameof(description));
            if (attempt == null)
                throw new ArgumentNullException(nameof(attempt));
            if (!(attempt.Settings is SerialConnection connection) || attempt.Adapter == null ||
                !ProtocolDrivers.Supports(attempt.Interface) || !attempt.Interface.Accepts(attempt.Adapter) || !description.Interfaces.Contains(attempt.Interface))
                throw new ArgumentException("Only serial interfaces of the description are supported.", nameof(attempt));

            var frames = new FrameRecord();
            if (token.IsCancellationRequested)
                return new OpenResult(null, ExchangeResult.Cancelled, frames);
            ILine line;
            try
            {
                line = openLine(attempt.Adapter, connection);
            }
            catch (PortException e)
            {
                return new OpenResult(null, ExchangeResult.Failed(e.Failure), frames);
            }
            catch (OperationCanceledException)
            {
                return new OpenResult(null, ExchangeResult.Cancelled, frames);
            }

            var isOpen = false;
            try
            {
                var result = Identify(description, attempt, options, token, line, clock, frames);
                isOpen = result.Session != null;
                return result;
            }
            finally
            {
                if (!isOpen)
                    line.Dispose();
            }
        }

        /// <summary>
        /// Asks a device who it is, on an open line. The line still belongs to the caller; only disposing the session
        /// closes it too.
        /// </summary>
        internal static OpenResult Identify(DeviceDescription description, ConnectionAttempt attempt, SessionOptions options,
            CancellationToken token, ILine line, IClock clock, FrameRecord frames)
        {
            var driver = ProtocolDrivers.Create(description, attempt, line, clock, frames, options ?? SessionOptions.Default);
            var session = new DeviceSession(description, attempt, driver, frames, clock);
            var reading = session.StartReading(token);
            session.Identify(reading);
            var isFailed = reading.End == ReadEnd.PortError || reading.End == ReadEnd.Cancelled ||
                           (!reading.IsAnswered && reading.LastFailure != null);
            return new OpenResult(isFailed ? null : session, isFailed ? reading.LastFailure : null, frames);
        }

        /// <summary>Compares the device with the description and, if given, with the device of a version.</summary>
        public IdentityResult Compare(DeviceIdentity saved) => IdentityComparer.Compare(Description, saved, _identification);

        /// <summary>What a version keeps for a quick reconnection.</summary>
        internal ConnectionData GetConnection() => new ConnectionData(Attempt.Interface, Attempt.Settings, Attempt.Adapter.ToIdentity(), Attempt.Adapter.Route);

        /// <summary>The user knows that the converter may answer from its memory, or there is none (FR-021c of feature 004).</summary>
        internal bool IsConverterAccepted { get; set; }

        /// <summary>To be held during an operation.</summary>
        /// <exception cref="InvalidOperationException">Another operation is running.</exception>
        internal IDisposable Enter()
        {
            if (_isDisposed)
                throw new ObjectDisposedException(nameof(DeviceSession));
            if (Interlocked.CompareExchange(ref _isBusy, 1, 0) != 0)
                throw new InvalidOperationException("The session is used by another operation.");
            return new Operation(this);
        }

        internal ItemReading StartReading(CancellationToken token, IProgress<OperationProgress> progress = null, int total = 0) =>
            new ItemReading(_driver, _memory, token, progress, total);

        /// <summary>The items named in "identification" and those that their scales need.</summary>
        internal IReadOnlyList<Item> GetIdentificationItems()
        {
            var rules = Description.Identification;
            return ItemDependencies.WithScales(Description, rules.Match.Select(m => m.Item)
                .Concat(new[] { rules.Probe, rules.Model, rules.Firmware, rules.Serial })
                .Where(r => r != null).Select(r => Description.Find(r.Key)));
        }

        internal void Identify(ItemReading reading)
        {
            reading.Read(GetIdentificationItems());
            _identification = new ValueLookup(reading.Values.ToDictionary(v => v.Key, v => v.Value));
            Identity = IdentityComparer.GetIdentity(Description, _identification);
        }

        /// <summary>Whether an echo of the adapter can be told from an accepted write (research R-4).</summary>
        internal bool IsEchoKnown => _driver.Echo != EchoMode.Unknown;

        /// <summary>See <see cref="IProtocolDriver.IsProvedByReading"/>.</summary>
        internal bool IsProvedByReading => _driver.IsProvedByReading;

        /// <summary>The item may be written, and one request can do that.</summary>
        internal bool CanWrite(Item item) => item.Access != Access.Read &&
            _driver.CanWrite(item.GetAddress(Attempt.Interface), item.Representation.Type);

        /// <summary>Sends one write. Only for <see cref="ChangeExecutor"/>, which has the confirmation of the user.</summary>
        internal ExchangeResult Write(Item item, RawValue value, CancellationToken token)
        {
            if (!CanWrite(item))
                throw new InvalidOperationException("The item cannot be written.");
            return _driver.Write(item.GetAddress(Attempt.Interface), item.Representation.Type, item.Representation.ByteOrder, value,
                item.Flags.HasFlag(ItemFlags.Secret), token);
        }

        /// <summary>One request can carry out the step on this interface.</summary>
        internal bool CanWrite(WriteStep step) => step.Item != null
            ? CanWrite(Description.Find(step.Item.Key))
            : _driver.CanWrite(step.GetAddress(Attempt.Interface), step.Type.GetValueOrDefault());

        /// <summary>The value can be sent as the value of the step.</summary>
        internal bool Fits(WriteStep step, RawValue value) => value != null &&
            value.Fits(step.Item != null ? Description.Find(step.Item.Key).Representation.Type : step.Type.GetValueOrDefault(), step.Length);

        /// <summary>Sends an unlocking or commit step. Only for <see cref="ChangeExecutor"/>.</summary>
        /// <param name="value">The value of the step, or what the user entered; the latter is hidden in the record.</param>
        internal ExchangeResult WriteStep(WriteStep step, RawValue value, CancellationToken token)
        {
            if (!CanWrite(step))
                throw new InvalidOperationException("The step cannot be written.");
            var item = step.Item == null ? null : Description.Find(step.Item.Key);
            var address = item == null ? step.GetAddress(Attempt.Interface) : item.GetAddress(Attempt.Interface);
            return _driver.Write(address, item?.Representation.Type ?? step.Type.GetValueOrDefault(), item?.Representation.ByteOrder ?? step.ByteOrder, value,
                step.Ask != null || item?.Flags.HasFlag(ItemFlags.Secret) == true, token);
        }

        /// <summary>A pause that the description asks for; a cancellation ends it.</summary>
        internal void Pause(int milliseconds, CancellationToken token)
        {
            var end = _clock.Elapsed + Milliseconds.ToTime(milliseconds);
            for (var rest = end - _clock.Elapsed; rest > TimeSpan.Zero && !token.IsCancellationRequested; rest = end - _clock.Elapsed)
                _clock.Wait(rest < PauseSlice ? rest : PauseSlice);
        }

        /// <summary>Releases the port. A running operation should be cancelled and finished first.</summary>
        public void Dispose()
        {
            _isDisposed = true;
            _driver.Dispose();
        }

        private sealed class Operation : IDisposable
        {
            private readonly DeviceSession _session;

            public Operation(DeviceSession session) => _session = session;

            public void Dispose() => Interlocked.Exchange(ref _session._isBusy, 0);
        }
    }
}
