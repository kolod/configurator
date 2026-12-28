using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Configurator.Core.Interfaces;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Configurator.Core.Communication.Ports
{
    /// <summary>The serial ports of the computer (research R-14).</summary>
    public static class SerialAdapters
    {
        private static readonly Regex UsbIds =
            new Regex(@"VID_([0-9A-F]{4})[&+]PID_([0-9A-F]{4})", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        /// <summary>The ports that are present now, in the order of their numbers.</summary>
        public static IReadOnlyList<AdapterInfo> GetPresent()
        {
            var result = new List<AdapterInfo>();
            var deviceClass = NativeMethods.PortsClass;
            var set = NativeMethods.SetupDiGetClassDevsW(ref deviceClass, null, IntPtr.Zero, NativeMethods.Present);
            if (set == NativeMethods.InvalidHandle)
                return result;
            try
            {
                var data = new NativeMethods.DeviceInfoData { Size = Marshal.SizeOf(typeof(NativeMethods.DeviceInfoData)) };
                for (uint i = 0; NativeMethods.SetupDiEnumDeviceInfo(set, i, ref data); i++)
                {
                    var port = GetPortName(set, ref data);
                    if (port != null && port.StartsWith("COM", StringComparison.OrdinalIgnoreCase))
                        result.Add(Create(port, GetInstance(set, ref data), GetParent(data.Instance), GetName(set, ref data)));
                }
            }
            finally
            {
                NativeMethods.SetupDiDestroyDeviceInfoList(set);
            }

            return result.OrderBy(a => a.Port.Length).ThenBy(a => a.Port, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <param name="instance">The device instance, for example "USB\VID_1A86&amp;PID_7523\5&amp;2A3B4C5D&amp;0&amp;3".</param>
        /// <param name="parent">The instance of the parent device, or null; it has the serial number of a composite device.</param>
        internal static AdapterInfo Create(string port, string instance, string parent, string name)
        {
            var ids = UsbIds.Match(instance ?? "");
            if (!ids.Success)
                return new AdapterInfo(port, null, null, null, name);
            return new AdapterInfo(port, FindSerial(instance, parent), ids.Groups[1].Value, ids.Groups[2].Value, name);
        }

        private static string FindSerial(string instance, string parent)
        {
            var parts = instance.Split('\\');
            if (parts.Length < 3)
                return null;
            if (parts[0].Equals("FTDIBUS", StringComparison.OrdinalIgnoreCase))
            {
                // VID_0403+PID_6001+A10XYZ12A: the last letter is the channel of the chip.
                var ids = parts[1].Split('+');
                return ids.Length < 3 || ids[2].Length < 2 ? null : Accept(ids[2].Substring(0, ids[2].Length - 1));
            }

            if (parts[1].IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) < 0)
                return Accept(parts[2]);
            var parentParts = (parent ?? "").Split('\\');
            return parentParts.Length < 3 ? null : Accept(parentParts[2]);
        }

        /// <summary>Windows makes up an identifier with "&amp;" for a device that reports no serial number.</summary>
        private static string Accept(string serial) => serial.Length == 0 || serial.Contains("&") ? null : serial;

        private static string GetPortName(IntPtr set, ref NativeMethods.DeviceInfoData data)
        {
            var handle = NativeMethods.SetupDiOpenDevRegKey(set, ref data, NativeMethods.GlobalScope, 0, NativeMethods.HardwareKey,
                NativeMethods.QueryValue);
            if (handle == NativeMethods.InvalidHandle)
                return null;
            using (var key = RegistryKey.FromHandle(new SafeRegistryHandle(handle, true)))
                return key.GetValue("PortName") as string;
        }

        private static string GetInstance(IntPtr set, ref NativeMethods.DeviceInfoData data)
        {
            var text = new StringBuilder(512);
            return NativeMethods.SetupDiGetDeviceInstanceIdW(set, ref data, text, text.Capacity, IntPtr.Zero) ? text.ToString() : null;
        }

        private static string GetName(IntPtr set, ref NativeMethods.DeviceInfoData data)
        {
            var text = new StringBuilder(512);
            return NativeMethods.SetupDiGetDeviceRegistryPropertyW(set, ref data, NativeMethods.FriendlyName, IntPtr.Zero, text,
                text.Capacity * 2, IntPtr.Zero)
                ? text.ToString()
                : null;
        }

        private static string GetParent(uint instance)
        {
            var text = new StringBuilder(512);
            return NativeMethods.CM_Get_Parent(out var parent, instance, 0) == 0 &&
                   NativeMethods.CM_Get_Device_IDW(parent, text, text.Capacity, 0) == 0
                ? text.ToString()
                : null;
        }
    }
}
