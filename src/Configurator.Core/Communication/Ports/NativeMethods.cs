using System;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Configurator.Core.Communication.Ports
{
    /// <summary>Win32 functions for serial ports and the list of adapters.</summary>
    internal static class NativeMethods
    {
        public const uint GenericReadWrite = 0xC0000000;
        public const uint OpenExisting = 3;
        public const uint PurgeInput = 0x0008; // PURGE_RXCLEAR
        public const uint PurgeAll = 0x000F;

        public const uint Present = 2; // DIGCF_PRESENT
        public const uint FriendlyName = 0x0C; // SPDRP_FRIENDLYNAME
        public const uint GlobalScope = 1; // DICS_FLAG_GLOBAL
        public const uint HardwareKey = 1; // DIREG_DEV
        public const uint QueryValue = 1; // KEY_QUERY_VALUE

        public static readonly IntPtr InvalidHandle = new IntPtr(-1);

        /// <summary>GUID_DEVCLASS_PORTS.</summary>
        public static readonly Guid PortsClass = new Guid("4D36E978-E325-11CE-BFC1-08002BE10318");

        [StructLayout(LayoutKind.Sequential)]
        public struct Dcb
        {
            public int Length;
            public int BaudRate;
            public uint Flags;
            public ushort Reserved;
            public ushort XonLimit;
            public ushort XoffLimit;
            public byte ByteSize;
            public byte Parity;
            public byte StopBits;
            public byte XonChar;
            public byte XoffChar;
            public byte ErrorChar;
            public byte EofChar;
            public byte EventChar;
            public ushort Reserved1;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct CommTimeouts
        {
            public uint ReadInterval;
            public uint ReadTotalMultiplier;
            public uint ReadTotalConstant;
            public uint WriteTotalMultiplier;
            public uint WriteTotalConstant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DeviceInfoData
        {
            public int Size;
            public Guid Class;
            public uint Instance;
            public IntPtr Reserved;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        public static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition,
            uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetCommState(SafeFileHandle port, ref Dcb state);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetCommState(SafeFileHandle port, ref Dcb state);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetCommTimeouts(SafeFileHandle port, ref CommTimeouts timeouts);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PurgeComm(SafeFileHandle port, uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ClearCommError(SafeFileHandle port, out uint errors, IntPtr status);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ReadFile(SafeFileHandle file, [Out] byte[] buffer, int count, out int read, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool WriteFile(SafeFileHandle file, byte[] buffer, int count, out int written, IntPtr overlapped);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        public static extern IntPtr SetupDiGetClassDevsW(ref Guid deviceClass, string enumerator, IntPtr window, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref DeviceInfoData data);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref DeviceInfoData data, StringBuilder id, int size,
            IntPtr requiredSize);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr set, ref DeviceInfoData data, uint property,
            IntPtr type, StringBuilder buffer, int sizeInBytes, IntPtr requiredSize);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern IntPtr SetupDiOpenDevRegKey(IntPtr set, ref DeviceInfoData data, uint scope, uint profile, uint keyType,
            uint access);

        [DllImport("cfgmgr32.dll")]
        public static extern int CM_Get_Parent(out uint parent, uint instance, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern int CM_Get_Device_IDW(uint instance, StringBuilder id, int size, uint flags);
    }
}
