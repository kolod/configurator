using System;
using System.Linq;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Interfaces;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class SerialPortTests
    {
        [Theory]
        [InlineData("COM254")]
        [InlineData("")]
        [InlineData(null)]
        [InlineData(@"C:\")]
        [InlineData("PhysicalDrive0:")]
        public void MissingPortIsAResult(string name)
        {
            var error = Assert.Throws<PortException>(() => Win32SerialPort.Open(name, DriveFixtures.Settings));
            Assert.Equal(PortFailureKind.NotFound, error.Failure.Kind);
        }

        [Fact]
        public void SessionOnAMissingPortFailsWithoutAnException()
        {
            var attempt = ConnectionAttempt.Manual(DriveFixtures.Drive.Interfaces[0], DriveFixtures.Settings, new AdapterInfo("COM254", null, null, null));
            var result = DeviceSession.Open(DriveFixtures.Drive, attempt, null, default(System.Threading.CancellationToken));
            Assert.Null(result.Session);
            Assert.Equal((ExchangeKind.PortError, PortFailureKind.NotFound), (result.Failure.Kind, result.Failure.PortFailure.Kind));
        }

        [Theory]
        [InlineData(2, PortFailureKind.NotFound)]
        [InlineData(1167, PortFailureKind.NotFound)]
        [InlineData(32, PortFailureKind.InUse)]
        [InlineData(170, PortFailureKind.InUse)]
        [InlineData(5, PortFailureKind.AccessDenied)]
        [InlineData(87, PortFailureKind.Other)]
        public void ErrorsOfOpening(int code, PortFailureKind expected)
        {
            var failure = PortFailure.FromOpening(code);
            Assert.Equal((expected, code), (failure.Kind, failure.SystemCode));
        }

        [Theory]
        [InlineData(5, PortFailureKind.Removed)]
        [InlineData(22, PortFailureKind.Removed)]
        [InlineData(31, PortFailureKind.Removed)]
        [InlineData(433, PortFailureKind.Removed)]
        [InlineData(1167, PortFailureKind.Removed)]
        [InlineData(121, PortFailureKind.Other)]
        public void ErrorsOfUse(int code, PortFailureKind expected) => Assert.Equal(expected, PortFailure.FromUse(code).Kind);

        [Theory]
        [InlineData(@"USB\VID_1A86&PID_7523\5&2A3B4C5D&0&3", null, "1A86", "7523", null)] // CH340
        [InlineData(@"USB\VID_1A86&PID_55D3\58FA012345", null, "1A86", "55D3", "58FA012345")] // CH343
        [InlineData(@"FTDIBUS\VID_0403+PID_6001+A10XYZ12A\0000", null, "0403", "6001", "A10XYZ12")]
        [InlineData(@"FTDIBUS\VID_0403+PID_6010+FT2ABCDEB\0000", null, "0403", "6010", "FT2ABCDE")]
        [InlineData(@"FTDIBUS\VID_0403+PID_6001+5&1A2B3C4&0&2A\0000", null, "0403", "6001", null)]
        [InlineData(@"USB\VID_10C4&PID_EA60\0001", null, "10C4", "EA60", "0001")] // CP210x
        [InlineData(@"USB\VID_10C4&PID_EA70&MI_00\7&1A2B3C4D&0&0000", @"USB\VID_10C4&PID_EA70\01B2C3D4", "10C4", "EA70", "01B2C3D4")]
        [InlineData(@"USB\VID_10C4&PID_EA70&MI_00\7&1A2B3C4D&0&0000", @"USB\VID_10C4&PID_EA70\6&1A2B3C4&0&1", "10C4", "EA70", null)]
        [InlineData(@"USB\VID_10C4&PID_EA70&MI_00\7&1A2B3C4D&0&0000", null, "10C4", "EA70", null)]
        [InlineData(@"BTHENUM\{00001101-0000-1000-8000-00805F9B34FB}_VID&0001000A_PID&0001\7&1A2B&0&AABBCCDDEEFF_C00000000", null, null, null, null)]
        [InlineData(@"ACPI\PNP0501\1", null, null, null, null)]
        [InlineData(null, null, null, null, null)]
        public void FindsTheIdentityInTheInstance(string instance, string parent, string vid, string pid, string serial)
        {
            var adapter = SerialAdapters.Create("COM3", instance, parent, "Name");
            Assert.Equal(("COM3", vid, pid, serial, "Name"), (adapter.Port, adapter.Vid, adapter.Pid, adapter.Serial, adapter.Name));
        }

        /// <summary>The ports of the computer that runs the tests are not known, but listing them must work.</summary>
        [Fact]
        public void ListsThePresentPorts()
        {
            var adapters = SerialAdapters.GetPresent();
            Assert.All(adapters, a => Assert.StartsWith("COM", a.Port, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(adapters.Count, adapters.Select(a => a.Port).Distinct().Count());
        }
    }
}
