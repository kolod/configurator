using System;
using System.IO;
using System.Reflection;

namespace Configurator.App
{
    /// <summary>Loads the libraries that are embedded in the executable, so that the program is one file.</summary>
    internal static class EmbeddedLibraries
    {
        private const string Prefix = "Configurator.Libraries.";

        /// <summary>Must run before any method that names a type of these libraries is compiled.</summary>
        public static void Register() => AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => Load(new AssemblyName(e.Name).Name);

        /// <summary>The licences of these libraries.</summary>
        public static string ReadNotices()
        {
            using (var reader = new StreamReader(typeof(EmbeddedLibraries).Assembly.GetManifestResourceStream("Configurator.THIRD-PARTY-NOTICES.md")))
                return reader.ReadToEnd();
        }

        internal static Assembly Load(string name)
        {
            using (var stream = typeof(EmbeddedLibraries).Assembly.GetManifestResourceStream(Prefix + name + ".dll"))
            {
                if (stream == null)
                    return null;
                var content = new byte[stream.Length];
                for (var read = 0; read < content.Length;)
                    read += stream.Read(content, read, content.Length - read);
                return Assembly.Load(content);
            }
        }
    }
}
