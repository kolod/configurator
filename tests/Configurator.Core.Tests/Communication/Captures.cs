using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Configurator.Core.Tests.Descriptions;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    /// <summary>
    /// A test that needs USB captures of a real device. They are private and not in the repository, so the test is skipped where they are
    /// missing (research R-15 of feature 002).
    /// </summary>
    internal sealed class CaptureFactAttribute : FactAttribute
    {
        /// <param name="path">Below the folder devices.</param>
        public CaptureFactAttribute(params string[] path)
        {
            if (Captures.Find(path) == null)
                Skip = "The private captures are not on this computer.";
        }
    }

    internal static class Captures
    {
        /// <summary>The full path of a file below the folder devices of the repository, or null.</summary>
        public static string Find(params string[] path)
        {
            var folder = new DirectoryInfo(DescriptionFixtures.OutputFolder);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Configurator.slnx")))
                folder = folder.Parent;
            var result = folder == null ? null : Path.Combine(new[] { folder.FullName, "devices" }.Concat(path).ToArray());
            return result != null && File.Exists(result) ? result : null;
        }

        /// <summary>The answers by request, from the bulk transfers of USBPcap.</summary>
        public static Dictionary<string, HashSet<string>> Read(string path)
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
