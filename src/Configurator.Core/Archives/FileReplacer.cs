using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Configurator.Core.Text;

namespace Configurator.Core.Archives
{
    /// <summary>The file operations of saving; tests replace them to simulate failures.</summary>
    internal interface IArchiveFiles
    {
        bool Exists(string path);

        byte[] Read(string path, int limit);

        /// <summary>Creates a file that must not exist and that nobody else can open until it is closed.</summary>
        Stream CreateNew(string path);

        /// <summary>Writes everything through to the disk.</summary>
        void Write(Stream stream, byte[] content);

        /// <summary>Gives the temporary file its final name in one step.</summary>
        void Move(string temporary, string path, bool replace);

        void Delete(string path);
    }

    internal sealed class FileReplacer : IArchiveFiles
    {
        private const int ReplaceExisting = 1;
        private const int WriteThrough = 8;

        public static readonly FileReplacer Instance = new FileReplacer();

        public bool Exists(string path) => File.Exists(path);

        public byte[] Read(string path, int limit)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                return StreamReading.ReadUpTo(stream, limit);
        }

        public Stream CreateNew(string path) =>
            new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        public void Write(Stream stream, byte[] content)
        {
            stream.Write(content, 0, content.Length);
            ((FileStream)stream).Flush(true);
        }

        public void Move(string temporary, string path, bool replace)
        {
            if (MoveFileEx(temporary, path, WriteThrough | (replace ? ReplaceExisting : 0)))
                return;
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            throw new IOException(error.Message, error);
        }

        public void Delete(string path) => File.Delete(path);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool MoveFileEx(string existing, string target, int flags);
    }
}
