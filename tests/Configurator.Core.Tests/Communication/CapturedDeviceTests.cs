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
    /// Compares the library with USB captures of a real converter. They are private and not in the repository, so the
    /// test is skipped where they are missing (research R-15).
    /// </summary>
    public class CapturedDeviceTests : TemporaryFolder
    {
        private static readonly string Captures = FindCaptures();

        private static string FindCaptures()
        {
            var folder = new DirectoryInfo(DescriptionFixtures.OutputFolder);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Configurator.slnx")))
                folder = folder.Parent;
            var result = folder == null ? null : Path.Combine(folder.FullName, "devices", "GMTCNT");
            return result != null && File.Exists(Path.Combine(result, Capture)) ? result : null;
        }

        private const string Capture = "invertor-to-pc.pcapng";

        private sealed class CaptureFactAttribute : FactAttribute
        {
            public CaptureFactAttribute()
            {
                if (Captures == null)
                    Skip = "The private captures are not on this computer.";
            }
        }

        [CaptureFact]
        public void RequestsAndAnswersAgreeWithTheCapture()
        {
            // Made here from its sources, so that it cannot differ from an edited description.
            File.WriteAllBytes(ArchivePath, ArchiveFixtures.Zip(
                ("device.yaml", File.ReadAllBytes(Path.Combine(Captures, "gmtcnt.micno-00220h.yaml"))),
                ("values/0001.json", File.ReadAllBytes(Path.Combine(Captures, "gmtcnt.micno-00220h.0001.json")))));
            var opened = ParameterArchive.Open(ArchivePath);
            Assert.Empty(opened.Problems);
            var archive = opened.Value;
            var saved = archive.Versions[0];
            var description = archive.Description;
            var captured = ReadCapture(Path.Combine(Captures, Capture));
            var definition = description.Interfaces[0];
            var parameters = description.Items.Where(i => !i.Flags.HasFlag(ItemFlags.Volatile)).ToList();
            int Register(Item item) => ((ModbusAddress)item.GetAddress(definition)).Register;

            var device = new SimulatedDevice((ModbusRtuConnection)saved.Connection.Settings) { RefusesJointReads = true, AnswerMs = 15.6 };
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

        /// <summary>The answers by request, from the bulk transfers of USBPcap.</summary>
        private static Dictionary<string, HashSet<string>> ReadCapture(string path)
        {
            var data = File.ReadAllBytes(path);
            var messages = new List<KeyValuePair<bool, List<byte>>>();
            for (var position = 0; position + 12 <= data.Length; position += BitConverter.ToInt32(data, position + 4))
            {
                if (BitConverter.ToInt32(data, position) != 6) // enhanced packet block
                    continue;
                var packet = data.Skip(position + 28).Take(BitConverter.ToInt32(data, position + 20)).ToArray();
                var content = packet.Skip(BitConverter.ToUInt16(packet, 0)).ToList();
                if (packet[22] != 3 || content.Count == 0) // not a bulk transfer
                    continue;
                var isAnswer = (packet[21] & 0x80) != 0;
                if (messages.Count > 0 && messages.Last().Key == isAnswer)
                    messages.Last().Value.AddRange(content);
                else
                    messages.Add(new KeyValuePair<bool, List<byte>>(isAnswer, content));
            }

            var result = new Dictionary<string, HashSet<string>>();
            for (var i = 0; i + 1 < messages.Count; i++)
            {
                if (messages[i].Key || !messages[i + 1].Key)
                    continue;
                var request = "> " + BitConverter.ToString(messages[i].Value.ToArray()).Replace('-', ' ');
                if (!result.TryGetValue(request, out var answers))
                    result.Add(request, answers = new HashSet<string>());
                answers.Add("< " + BitConverter.ToString(messages[i + 1].Value.ToArray()).Replace('-', ' '));
            }

            return result;
        }
    }
}
