using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Interfaces;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>
    /// Compares the library with USB captures of a real converter (research R-15).
    /// </summary>
    public class CapturedDeviceTests : TemporaryFolder
    {
        private const string Converter = "GMTCNT";
        private const string Capture = "invertor-to-pc.pcapng";

        [CaptureFact(Converter, Capture)]
        public void RequestsAndAnswersAgreeWithTheCapture()
        {
            // Made here from its sources, so that it cannot differ from an edited description.
            File.WriteAllBytes(ArchivePath, ArchiveFixtures.Zip(
                ("device.yaml", File.ReadAllBytes(Captures.Find(Converter, "gmtcnt.micno-00220h.yaml"))),
                ("values/0001.json", File.ReadAllBytes(Captures.Find(Converter, "gmtcnt.micno-00220h.0001.json")))));
            var opened = ParameterArchive.Open(ArchivePath);
            Assert.Empty(opened.Problems);
            var archive = opened.Value;
            var saved = archive.Versions[0];
            var description = archive.Description;
            var captured = Captures.Read(Captures.Find(Converter, Capture));
            var definition = description.Interfaces[0];
            var parameters = description.Items.Where(i => !i.Flags.HasFlag(ItemFlags.Volatile)).ToList();
            int Register(Item item) => ((ModbusAddress)item.GetAddress(definition)).Register;

            var device = new SimulatedDevice((SerialConnection)saved.Connection.Settings) { RefusesJointReads = true, AnswerMs = 15.6 };
            foreach (var item in parameters.Where(i => saved.Find(i.Key) != null))
                device.Registers[Register(item)] = unchecked((ushort)saved.Find(item.Key).Integer);

            var attempt = ConnectionAttempt.Manual(definition, saved.Connection.Settings, new AdapterInfo("COM1", null, null, null));
            var open = DeviceSession.Open(description, attempt, null, default(System.Threading.CancellationToken), device.OpenLine, device.Clock);
            ReadOutcome outcome;
            using (open.Session)
                outcome = DeviceReader.ReadAll(open.Session, DateTimeOffset.Now, "1");

            Assert.Equal(ReadEnd.Finished, outcome.End);
            Assert.DoesNotContain(VersionComparer.Compare(description, saved, outcome.Version, ComparisonMode.Everything), d => saved.Find(d.Key) != null);
            Assert.InRange(device.Clock.Elapsed.TotalSeconds, 1, 40); // SC-002

            // Every request of one register was also sent by the program of the manufacturer, and got the same answer. It
            // did not ask for the measured values.
            var measured = new HashSet<string>(description.Items.Where(i => i.Flags.HasFlag(ItemFlags.Volatile)).Select(i => Register(i).ToString("X4")));
            var frames = open.Frames.GetFrames();
            var compared = 0;
            for (var i = 0; i + 1 < frames.Count; i++)
            {
                var request = Text(frames[i]);
                if (!frames[i].IsSent || measured.Contains(request.Substring(6, 5).Replace("-", "")) || !request.EndsWith("-00-01", StringComparison.Ordinal))
                    continue;
                Assert.True(captured.TryGetValue(frames[i].ToString(), out var answers), frames[i].ToString());
                Assert.Contains(frames[i + 1].ToString(), answers);
                compared++;
            }

            Assert.True(compared >= saved.Values.Count, compared.ToString());

            string Text(ExchangedFrame frame) => BitConverter.ToString(frame.Bytes.Take(6).Select(b => b.Value).ToArray());
        }
    }
}
