using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Configurator.Core.Interfaces;
using Microsoft.Win32.SafeHandles;

namespace Configurator.Core.Communication.Ports
{
    /// <summary>
    /// A serial port over Win32. System.IO.Ports.SerialPort is not used, because its background thread can hang or
    /// throw when a USB adapter is unplugged (research R-1).
    /// </summary>
    internal sealed class Win32SerialPort : IByteChannel
    {
        private const uint SliceMs = 50;

        // fBinary, DTR_CONTROL_ENABLE and RTS_CONTROL_ENABLE; no flow control, and errors do not stop the port.
        private const uint Flags = 0x1 | (1 << 4) | (1 << 12);
        private const uint ParityFlag = 0x2;

        private readonly SafeFileHandle _port;

        private Win32SerialPort(SafeFileHandle port) => _port = port;

        /// <exception cref="PortException">The port cannot be opened or does not accept the settings.</exception>
        public static IByteChannel Open(string name, ModbusRtuConnection settings)
        {
            // Only a plain device name: "\\.\" would open files and disks as well.
            if (string.IsNullOrEmpty(name) || !name.All(char.IsLetterOrDigit))
                throw new PortException(new PortFailure(PortFailureKind.NotFound, 123));
            var handle = NativeMethods.CreateFileW(@"\\.\" + name, NativeMethods.GenericReadWrite, 0, IntPtr.Zero,
                NativeMethods.OpenExisting, 0, IntPtr.Zero);
            var error = Marshal.GetLastWin32Error();
            if (handle.IsInvalid)
            {
                handle.Dispose();
                throw new PortException(PortFailure.FromOpening(error));
            }

            var isReady = false;
            try
            {
                Configure(handle, settings);
                isReady = true;
                return new Win32SerialPort(handle);
            }
            finally
            {
                if (!isReady)
                    handle.Dispose();
            }
        }

        public void Configure(ModbusRtuConnection settings) => Configure(_port, settings);

        private static void Configure(SafeFileHandle port, ModbusRtuConnection settings)
        {
            var state = new NativeMethods.Dcb { Length = Marshal.SizeOf(typeof(NativeMethods.Dcb)) };
            CheckOpening(NativeMethods.GetCommState(port, ref state));
            var parity = settings.Frame.Parity;
            state.BaudRate = settings.BaudRate;
            state.Flags = Flags | (parity == 'N' ? 0 : ParityFlag);
            state.ByteSize = 8;
            state.Parity = (byte)(parity == 'N' ? 0 : parity == 'O' ? 1 : 2);
            state.StopBits = (byte)(settings.Frame.StopBits == 2 ? 2 : 0);
            CheckOpening(NativeMethods.SetCommState(port, ref state));

            // This combination returns at once when there are bytes and waits for the constant time otherwise.
            var timeouts = new NativeMethods.CommTimeouts
            {
                ReadInterval = uint.MaxValue,
                ReadTotalMultiplier = uint.MaxValue,
                ReadTotalConstant = SliceMs,
                WriteTotalMultiplier = (uint)(12000 / settings.BaudRate + 1),
                WriteTotalConstant = 500
            };
            CheckOpening(NativeMethods.SetCommTimeouts(port, ref timeouts));
            CheckOpening(NativeMethods.PurgeComm(port, NativeMethods.PurgeAll));
        }

        public void Write(byte[] data)
        {
            Check(NativeMethods.WriteFile(_port, data, data.Length, out var written, IntPtr.Zero));
            if (written != data.Length)
                throw new PortException(new PortFailure(PortFailureKind.Other, 121)); // ERROR_SEM_TIMEOUT
        }

        public int Read(byte[] buffer)
        {
            Check(NativeMethods.ReadFile(_port, buffer, buffer.Length, out var read, IntPtr.Zero));
            if (read == 0)
            {
                // Some drivers report a removed adapter only here, and some return without waiting.
                Check(NativeMethods.ClearCommError(_port, out _, IntPtr.Zero));
                Thread.Sleep(1);
            }

            return read;
        }

        public void DiscardInput() => Check(NativeMethods.PurgeComm(_port, NativeMethods.PurgeInput));

        public void Dispose() => _port.Dispose();

        private static void CheckOpening(bool isSuccess)
        {
            if (!isSuccess)
                throw new PortException(PortFailure.FromOpening(Marshal.GetLastWin32Error()));
        }

        private static void Check(bool isSuccess)
        {
            if (!isSuccess)
                throw new PortException(PortFailure.FromUse(Marshal.GetLastWin32Error()));
        }
    }
}
