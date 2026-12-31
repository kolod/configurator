using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;

namespace Configurator.Core.Agents
{
    /// <summary>
    /// What agents did, one JSON object for each line (contracts/agent-log.md, research R-14). Lines can come from any thread. A failure is told
    /// by <see cref="IsWorking"/>, and the next line tries again.
    /// </summary>
    public sealed class AgentLog : IDisposable
    {
        private const int Version = 1;

        /// <summary>Longer answers are shortened, in characters.</summary>
        private const int MaxAnswer = 64 * 1024;

        private static readonly Regex Name = new Regex(@"\Aagent-([0-9]{4}-[0-9]{2}-[0-9]{2})-([0-9]{3,6})\.jsonl\z", RegexOptions.CultureInvariant);

        private readonly string _folder;
        private readonly string _program;
        private readonly Func<DateTimeOffset> _now;
        private readonly Func<IEnumerable<string>> _getSecrets;
        private readonly object _lock = new object();
        private Stream _stream;
        private string _day;
        private long _requests;
        private bool _isOver;

        /// <param name="getSecrets">The keys that must not be written, wherever they occur.</param>
        internal AgentLog(string folder, string program, Func<DateTimeOffset> now, Func<IEnumerable<string>> getSecrets) =>
            (_folder, _program, _now, _getSecrets) = (folder, program, now, getSecrets);

        /// <summary>On any thread.</summary>
        internal event EventHandler Changed;

        /// <summary>False after a line that could not be written.</summary>
        public bool IsWorking { get; private set; } = true;

        internal long MaxFile { get; set; } = 10 * 1024 * 1024;

        /// <summary>Of all files together.</summary>
        internal long MaxAll { get; set; } = 100 * 1024 * 1024;

        /// <summary>For tests. Throws if another program has the file.</summary>
        internal Func<string, Stream> Open { get; set; } = path => new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);

        /// <summary>The path of the newest file, or null.</summary>
        public static string GetNewest(string folder) => GetFiles(folder).Select(f => f.Path).LastOrDefault();

        /// <summary>The last complete lines, the oldest first; null if the file cannot be read. It can be the one that is being written.</summary>
        /// <param name="length">The most that is read, in bytes.</param>
        public static IReadOnlyList<string> ReadLast(string path, int length)
        {
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var isCut = file.Length > length;
                    if (isCut)
                        file.Seek(-length, SeekOrigin.End);
                    var text = new StreamReader(file, new UTF8Encoding(false)).ReadToEnd();
                    // What follows the last line end is still being written.
                    var lines = text.Split('\n');
                    return lines.Take(lines.Length - 1).Skip(isCut ? 1 : 0).ToList();
                }
            }
            catch (Exception e) when (IsAccessError(e))
            {
                return null;
            }
        }

        /// <summary>To be called before anything is done for the request; it is on the disk afterwards.</summary>
        /// <param name="session">Null without one.</param>
        /// <param name="reason">Why it is refused, or null if it is permitted.</param>
        /// <param name="length">Of a request whose arguments are not written.</param>
        /// <returns>The number of the request, or null if it could not be written.</returns>
        internal long? BeginRequest(long? session, string tool, JsonTree arguments, string reason, int? length = null)
        {
            lock (_lock)
            {
                var number = _requests + 1;
                var fields = new JsonTree { { "request", number } };
                if (session != null)
                    fields.Add("session", session.Value);
                if (tool != null)
                    fields.Add("tool", tool);
                if (arguments != null)
                    fields.Add("arguments", arguments);
                if (length != null)
                    fields.Add("length", length.Value);
                fields.Add("decision", reason == null ? "permitted" : "refused");
                if (reason != null)
                    fields.Add("reason", reason);
                // A number is used only once, also if its line is missing.
                _requests = number;
                return Write("request", fields, true) ? number : (long?)null;
            }
        }

        internal bool EndRequest(long request, bool isOk, JsonTree answer, TimeSpan duration)
        {
            var fields = new JsonTree { { "request", request }, { "ok", isOk } };
            var isShortened = false;
            if (answer != null)
            {
                answer = Hide(answer);
                var text = answer.ToString();
                isShortened = text.Length > MaxAnswer;
                fields.Add("answer", isShortened ? JsonTree.Of(text.Substring(0, char.IsHighSurrogate(text[MaxAnswer - 1]) ? MaxAnswer - 1 : MaxAnswer)) : answer);
            }

            fields.Add("durationMs", (long)duration.TotalMilliseconds);
            if (isShortened)
                fields.Add("shortened", true);
            return Write("result", fields);
        }

        /// <param name="isSafe">It has to be on the disk before the next step.</param>
        /// <returns>False if it could not be written.</returns>
        internal bool Write(string kind, JsonTree fields, bool isSafe = false)
        {
            bool isWritten, isChanged;
            lock (_lock)
            {
                if (_isOver)
                    return false;
                var now = _now();
                isWritten = TryWrite(now, CreateLine(now, kind, Hide(fields)), isSafe);
                isChanged = isWritten != IsWorking;
                IsWorking = isWritten;
            }

            if (isChanged)
                Changed?.Invoke(this, EventArgs.Empty);
            return isWritten;
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _isOver = true;
                Close();
            }
        }

        private static byte[] CreateLine(DateTimeOffset time, string kind, JsonTree fields)
        {
            var line = new JsonTree { { "time", time.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture) }, { "kind", kind } };
            foreach (var field in fields.Members)
                line.Add(field.Key, field.Value);
            return new UTF8Encoding(false).GetBytes(line + "\n");
        }

        private bool TryWrite(DateTimeOffset now, byte[] line, bool isSafe)
        {
            try
            {
                var day = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (_stream == null || _day != day || _stream.Length + line.Length > MaxFile)
                    OpenNext(now, day, line.Length);
                var end = _stream.Position;
                try
                {
                    _stream.Write(line, 0, line.Length);
                    if (isSafe && _stream is FileStream file)
                        file.Flush(true);
                    else
                        _stream.Flush();
                    return true;
                }
                catch (IOException)
                {
                    // Not half a line.
                    _stream.SetLength(end);
                    throw;
                }
            }
            catch (Exception e) when (IsAccessError(e))
            {
                Close();
                return false;
            }
        }

        /// <summary>The last file of the day if it has space and is free, otherwise a new one.</summary>
        private void OpenNext(DateTimeOffset now, string day, int length)
        {
            Close();
            Directory.CreateDirectory(_folder);
            var start = CreateLine(now, "start", new JsonTree { { "log", Version }, { "program", _program } });
            var number = Math.Max(1, GetFiles(_folder).Where(f => f.Day == day).Select(f => f.Number).LastOrDefault());
            for (;; number++)
            {
                var path = Path.Combine(_folder, $"agent-{day}-{number.ToString("000", CultureInfo.InvariantCulture)}.jsonl");
                Stream stream;
                try
                {
                    stream = Open(path);
                }
                catch (IOException) when (File.Exists(path) && number < 999999)
                {
                    // Another one of these programs writes it.
                    continue;
                }

                // A new one takes any line, however long.
                if (stream.Length > 0 && stream.Length + length > MaxFile)
                {
                    stream.Dispose();
                    continue;
                }

                (_stream, _day) = (stream, day);
                GoToEnd(start);
                DeleteOldest(path);
                return;
            }
        }

        private void GoToEnd(byte[] start)
        {
            var length = _stream.Length;
            _stream.Position = length;
            if (length == 0)
                _stream.Write(start, 0, start.Length);
            else if (_stream.CanRead)
            {
                // The program was ended by force while it wrote.
                _stream.Position = length - 1;
                if (_stream.ReadByte() != '\n')
                    _stream.WriteByte((byte)'\n');
            }
        }

        /// <summary>So many that the present file can become as long as it may.</summary>
        private void DeleteOldest(string present)
        {
            var files = GetFiles(_folder).Where(f => f.Path != present).ToList();
            var all = files.Sum(f => f.Length);
            foreach (var file in files.TakeWhile(f => all > MaxAll - MaxFile))
            {
                try
                {
                    File.Delete(file.Path);
                    all -= file.Length;
                }
                catch (Exception e) when (IsAccessError(e))
                {
                    // Another one of these programs writes it, or somebody reads it.
                }
            }
        }

        private void Close()
        {
            try
            {
                _stream?.Dispose();
            }
            catch (IOException)
            {
                // What could not be written has been told already.
            }

            _stream = null;
        }

        /// <summary>Those of the log alone, the oldest first.</summary>
        private static IReadOnlyList<(string Path, string Day, int Number, long Length)> GetFiles(string folder)
        {
            try
            {
                return new DirectoryInfo(folder).GetFiles("agent-*.jsonl").Select(f => (File: f, Match: Name.Match(f.Name))).Where(f => f.Match.Success)
                    .Select(f => (f.File.FullName, f.Match.Groups[1].Value, int.Parse(f.Match.Groups[2].Value, CultureInfo.InvariantCulture), f.File.Length))
                    .OrderBy(f => f.Item2, StringComparer.Ordinal).ThenBy(f => f.Item3).ToList();
            }
            catch (Exception e) when (IsAccessError(e))
            {
                return new (string, string, int, long)[0];
            }
        }

        /// <summary>Without the keys, also if somebody has written them with other signs between their letters.</summary>
        private JsonTree Hide(JsonTree value)
        {
            var secrets = _getSecrets().Where(s => s != null).Select(Simplify).ToList();
            return Hide(value);

            JsonTree Hide(JsonTree tree)
            {
                switch (tree.Kind)
                {
                    case JsonKind.Text:
                        return IsSecret(tree.Text) ? new JsonTree { { "hidden", true } } : tree;
                    case JsonKind.List:
                        return JsonTree.List(tree.Items.Select(Hide));
                    case JsonKind.Object:
                        var result = new JsonTree();
                        foreach (var member in tree.Members)
                            result.Add(IsSecret(member.Key) ? "hidden" : member.Key, Hide(member.Value));
                        return result;
                    default:
                        return tree;
                }
            }

            bool IsSecret(string text)
            {
                if (secrets.Count == 0 || text.Length < secrets.Min(s => s.Length))
                    return false;
                var simple = Simplify(text);
                return secrets.Any(s => simple.IndexOf(s, StringComparison.Ordinal) >= 0);
            }
        }

        private static string Simplify(string text)
        {
            var result = new StringBuilder(text.Length);
            foreach (var c in text)
                if (c >= '0' && c <= '9' || c >= 'A' && c <= 'Z')
                    result.Append(c);
                else if (c >= 'a' && c <= 'z')
                    result.Append((char)(c - 'a' + 'A'));
            return result.ToString();
        }

        private static bool IsAccessError(Exception e) =>
            e is IOException || e is UnauthorizedAccessException || e is SecurityException || e is NotSupportedException || e is ArgumentException;
    }
}
