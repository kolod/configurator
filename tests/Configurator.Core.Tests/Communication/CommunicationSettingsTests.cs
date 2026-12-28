using Configurator.Core.Communication;
using Configurator.Core.Interfaces;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>Changes of the settings that the connection itself uses (FR-025, research R-12).</summary>
    public class CommunicationSettingsTests
    {
        private static readonly ModbusRtuConnection Other = new ModbusRtuConnection(9600, new SerialFrame('N', 1), 2);

        private readonly SimulatedDevice _device = DriveFixtures.Create();

        /// <param name="lostAt">After this write the device listens only with other settings.</param>
        private ChangeReport Run(string lostAt, bool isAnswered, params (string Key, long Value)[] changes)
        {
            using (var session = DriveFixtures.Open(_device))
            {
                var plan = ChangeFixtures.Plan(session, changes);
                _device.GetFault = (n, r) =>
                {
                    if (lostAt == null || r.Function != 6 || r.Register != ChangeFixtures.Register(lostAt))
                        return null;
                    _device.Connection = Other;
                    return isAnswered ? null : Fault.Silent;
                };
                return ChangeFixtures.Execute(plan);
            }
        }

        [Fact]
        public void SettingsThatWorkLaterAreWrittenLast()
        {
            var report = Run(null, true, ("F0.23", 6), ("F0.22", 2), ("F1.01", 100), ("F9.01", 5));
            Assert.Equal("F1.01=Written F9.01=Written F0.22=Written F0.23=Written", ChangeFixtures.Text(report));
            Assert.Equal((ChangeEnd.Finished, Reconnection.Later), (report.End, report.Reconnection));
            Assert.Equal(new[] { 0xF101, ChangeFixtures.Register("F9.01"), 0xF01C, 0xF01D }, System.Linq.Enumerable.Select(_device.Writes, w => w.Register));
        }

        [Fact]
        public void SilentDeviceAfterwardsMeansReconnect()
        {
            var report = Run("F0.22", true, ("F0.23", 6), ("F0.22", 2), ("F1.01", 100));
            Assert.Equal("F1.01=Written F0.22=NotVerified F0.23=NotAttempted", ChangeFixtures.Text(report));
            Assert.Equal((ChangeEnd.CommunicationChanged, Reconnection.Now), (report.End, report.Reconnection));
            Assert.Equal("F0.22", report.StoppedAt.Key.ToString());
        }

        [Fact]
        public void LastSettingFinishesTheOperation()
        {
            var report = Run("F0.23", true, ("F0.23", 6), ("F1.01", 100));
            Assert.Equal("F1.01=Written F0.23=NotVerified", ChangeFixtures.Text(report));
            Assert.Equal((ChangeEnd.Finished, Reconnection.Now), (report.End, report.Reconnection));
        }

        [Fact]
        public void DeviceThatChangesBeforeItAnswersGivesAnUnknownResult()
        {
            var report = Run("F0.22", false, ("F0.23", 6), ("F0.22", 2));
            Assert.Equal("F0.22=Unknown F0.23=NotAttempted", ChangeFixtures.Text(report));
            Assert.Equal((ChangeEnd.WriteFailed, Reconnection.Now), (report.End, report.Reconnection));
        }

        [Fact]
        public void RefusedSettingChangesNothing()
        {
            _device.OnWrite = (register, value) => null;
            var report = Run(null, true, ("F0.22", 2));
            Assert.Equal((WriteState.Refused, Reconnection.NotNeeded), (report.Results[0].State, report.Reconnection));
        }
    }
}
