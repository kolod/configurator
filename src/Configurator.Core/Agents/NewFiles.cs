using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Problems;

namespace Configurator.Core.Agents
{
    /// <summary>The files that agents create during one access (research R-15 of specs/008-mcp-server). Used on any thread.</summary>
    internal sealed class NewFiles
    {
        public const int MaxCount = 50;
        public const long MaxBytes = 100L * 1024 * 1024;
        public const int MaxName = 100;

        private static readonly Regex Form = new Regex(@"\A[\p{L}\p{M}\p{Nd} ._()\-]+\z", RegexOptions.CultureInvariant);
        private static readonly Regex Ends = new Regex(@"\A[\p{L}\p{Nd}(].*(?<=[\p{L}\p{M}\p{Nd})])\z", RegexOptions.CultureInvariant);

        /// <summary>Windows means a device by these, also with an extension.</summary>
        private static readonly Regex Reserved = new Regex(@"\A(con|prn|aux|nul|com[0-9]|lpt[0-9])\s*(\.|\z)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private readonly Func<string> _getFolder;
        private readonly Func<string, bool> _isAllowed;
        private readonly long _maxBytes;
        private readonly object _lock = new object();
        private int _count;
        private long _bytes;

        /// <param name="getFolder">The folder of the settings.</param>
        /// <param name="isAllowed">Whether it is not that of the descriptions.</param>
        public NewFiles(Func<string> getFolder, Func<string, bool> isAllowed, long maxBytes = MaxBytes) => (_getFolder, _isAllowed, _maxBytes) = (getFolder, isAllowed, maxBytes);

        /// <summary>The name of the file that was created last, or null.</summary>
        public string Last { get; private set; }

        public int Count
        {
            get
            {
                lock (_lock)
                    return _count;
            }
        }

        /// <summary>The name with its extension.</summary>
        /// <exception cref="ToolException">It could lead to another place.</exception>
        public static string CheckName(string name)
        {
            if (name.EndsWith(ParameterArchive.FileExtension, StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - ParameterArchive.FileExtension.Length);
            if (name.Length == 0 || name.Length > MaxName || !Form.IsMatch(name) || !Ends.IsMatch(name) || Reserved.IsMatch(name))
                throw ToolException.Argument("name", $"A name has 1 to {MaxName} letters, digits, spaces and . - _ ( ), and begins and ends with a letter, a digit or a bracket. A folder is not possible.");
            return name + ParameterArchive.FileExtension;
        }

        /// <summary>Creates a file with its description and one version, or nothing.</summary>
        /// <returns>The file, and its length and SHA-256 for the log.</returns>
        /// <exception cref="ToolException">It was not created.</exception>
        public (ParameterArchive File, long Length, IReadOnlyList<Problem> Problems) Create(string name, byte[] description, ValueVersion version)
        {
            name = CheckName(name);
            lock (_lock)
            {
                if (_count >= MaxCount || _bytes + description.Length > _maxBytes)
                    throw new ToolException("limit-reached", $"During one access at most {MaxCount} files with together {_maxBytes / 1024 / 1024} MB can be created.");
                var folder = _getFolder();
                try
                {
                    var path = Path.GetFullPath(Path.Combine(folder, name));
                    if (!_isAllowed(folder) || !string.Equals(Path.GetDirectoryName(path), Path.GetFullPath(folder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) || Path.GetFileName(path) != name)
                        throw ToolException.Argument("name", "This name leads to another folder.");
                    Directory.CreateDirectory(folder);
                    var created = ParameterArchive.Create(path, description, version);
                    if (created.Value == null)
                        throw new ToolException("invalid-description", "The file would not be valid, so it was not created.", ("problems", FileTools.CreateProblems(created.Problems)));
                    var length = new FileInfo(path).Length;
                    (_count, _bytes, Last) = (_count + 1, _bytes + length, name);
                    return (created.Value, length, created.Problems);
                }
                catch (ArchiveSaveException e) when (e.Failure == SaveFailure.FileExists)
                {
                    throw new ToolException("file-exists", "There is a file with this name already. Nothing was changed.");
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is NotSupportedException || e is ArgumentException)
                {
                    throw new ToolException("not-saved", "The file could not be created.", ("cause", JsonTree.Of(DeviceText.Get(e, "en"))));
                }
            }
        }
    }
}
