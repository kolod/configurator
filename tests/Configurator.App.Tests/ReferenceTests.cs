using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Configurator.App.Forms;
using Configurator.Core.Communication;
using Configurator.Core.Workspaces;
using Microsoft.Win32;
using Xunit;

namespace Configurator.App.Tests
{
    /// <summary>What the built files refer to (Principles I and IV): the compiled code, not the sources.</summary>
    public class ReferenceTests
    {
        private static readonly Assembly Program = typeof(MainForm).Assembly;
        private static readonly Assembly Library = typeof(Workspace).Assembly;
        private static readonly Assembly Parser = typeof(YamlDotNet.Core.Parser).Assembly;

        /// <summary>Services, other programs, code made at run time, and the network except for <see cref="RouteTypes"/>.</summary>
        private static readonly string[] ForbiddenNamespaces =
        {
            "System.Net", "System.Web", "System.ServiceModel", "System.ServiceProcess", "System.Configuration.Install", "System.Deployment",
            "System.Management", "System.Data", "System.Runtime.Remoting", "System.CodeDom", "Microsoft.CSharp", "Microsoft.VisualBasic", "Microsoft.Win32.TaskScheduler"
        };

        private static readonly Type[] ForbiddenTypes =
        {
            typeof(Registry), typeof(System.Diagnostics.Process), typeof(System.Diagnostics.EventLog), typeof(System.IO.IsolatedStorage.IsolatedStorageFile)
        };

        /// <summary>
        /// What the library needs for a protected connection to a router whose address the user gave (constitution 1.1.0, Principle IV).
        /// No clients for the web or for mail; the window has nothing of the network.
        /// </summary>
        private static readonly string[] RouteTypes =
        {
            // Only the end of sending, so that the last message still arrives.
            "System.Net.Sockets.SocketShutdown",
            "System.Net.Dns", "System.Net.EndPoint", "System.Net.IPAddress", "System.Net.IPEndPoint",
            // Only to show the addresses of this computer.
            "System.Net.NetworkInformation.GatewayIPAddressInformation",
            "System.Net.NetworkInformation.GatewayIPAddressInformationCollection",
            "System.Net.NetworkInformation.IPAddressInformation",
            "System.Net.NetworkInformation.IPInterfaceProperties",
            "System.Net.NetworkInformation.NetworkInformationException",
            "System.Net.NetworkInformation.NetworkInterface",
            "System.Net.NetworkInformation.NetworkInterfaceType",
            "System.Net.NetworkInformation.OperationalStatus",
            "System.Net.NetworkInformation.UnicastIPAddressInformation",
            "System.Net.NetworkInformation.UnicastIPAddressInformationCollection",
            "System.Net.Security.AuthenticatedStream", "System.Net.Security.RemoteCertificateValidationCallback", "System.Net.Security.SslPolicyErrors",
            "System.Net.Security.SslStream", "System.Net.Sockets.AddressFamily", "System.Net.Sockets.NetworkStream", "System.Net.Sockets.Socket",
            "System.Net.Sockets.SocketError", "System.Net.Sockets.SocketException", "System.Net.Sockets.TcpClient", "System.Net.Sockets.TcpListener",
            // Settings of such a connection to a converter: signs of life, waiting for data, and ending it at once.
            "System.Net.Sockets.IOControlCode", "System.Net.Sockets.LingerOption", "System.Net.Sockets.SelectMode",
            // Only to ask the internet router of the own network for the way to the bridge, if the user wants that (constitution 1.2.0, 007 R-6).
            "System.Net.HttpStatusCode", "System.Net.HttpWebRequest", "System.Net.HttpWebResponse", "System.Net.IWebProxy", "System.Net.ServicePoint", "System.Net.WebException",
            "System.Net.WebHeaderCollection", "System.Net.WebRequest", "System.Net.WebResponse", "System.Net.Sockets.ProtocolType", "System.Net.Sockets.SocketOptionLevel",
            "System.Net.Sockets.SocketOptionName", "System.Net.Sockets.SocketType"
        };

        /// <summary>All types of other assemblies, and all members of them, that the code of an assembly uses.</summary>
        private static List<MemberInfo> GetReferences(Assembly assembly)
        {
            var module = assembly.ManifestModule;
            var found = new List<MemberInfo>();
            // The tables TypeRef and MemberRef of the metadata. Of the parser the types suffice; its generic members cannot all be resolved.
            foreach (var table in assembly == Parser ? new[] { 0x01000000 } : new[] { 0x01000000, 0x0A000000 })
            {
                for (var token = table + 1; ; token++)
                {
                    try
                    {
                        found.Add(Resolve(module, token));
                    }
                    catch (ArgumentOutOfRangeException)
                    {
                        break;
                    }
                }
            }

            Assert.True(found.Count > 50);
            return found;
        }

        private static MemberInfo Resolve(Module module, int token)
        {
            // Generic types and methods need any arguments, some of them a structure and others a class.
            try
            {
                return ResolveWith(typeof(object));
            }
            catch (TypeLoadException)
            {
                return ResolveWith(typeof(int));
            }

            MemberInfo ResolveWith(Type argument)
            {
                var arguments = Enumerable.Repeat(argument, 8).ToArray();
                return module.ResolveMember(token, arguments, arguments);
            }
        }

        private static Type GetType(MemberInfo member) => member as Type ?? member.DeclaringType;

        private static bool IsPublic(MemberInfo member)
        {
            switch (member)
            {
                case Type type:
                    return type.IsVisible;
                case MethodBase method:
                    return method.IsPublic && method.DeclaringType.IsVisible;
                case FieldInfo field:
                    return field.IsPublic && field.DeclaringType.IsVisible;
                default:
                    return false;
            }
        }

        /// <summary>The methods that write are internal, so the window cannot reach them.</summary>
        [Fact]
        public void TheProgramUsesOnlyPublicMembersOfTheLibrary()
        {
            var used = GetReferences(Program).Where(m => GetType(m)?.Assembly == Library).ToList();
            Assert.Contains(used, m => m.Name == nameof(Workspace.Execute));
            Assert.All(used, m => Assert.True(IsPublic(m), GetType(m) + " " + m.Name));
            Assert.Equal(new[] { "Configurator.Core.Tests" }, Library.GetCustomAttributes<InternalsVisibleToAttribute>().Select(a => a.AssemblyName));

            // Only the workspace talks to a device and carries out a plan. The window may choose again what a plan includes.
            Assert.DoesNotContain(used, m => GetType(m) == typeof(ChangeExecutor) || GetType(m) == typeof(DeviceSession));
            Assert.Equal(new[] { nameof(ChangePlanner.WithIncluded) }, used.Where(m => m is MethodBase && m.DeclaringType == typeof(ChangePlanner)).Select(m => m.Name));
            // There is no way around the access rules.
            Assert.DoesNotContain(GetReferences(Program), m => m is MethodBase && (typeof(MethodBase).IsAssignableFrom(m.DeclaringType) && m.Name == "Invoke" ||
                typeof(Type).IsAssignableFrom(m.DeclaringType) && (m.Name.StartsWith("GetMethod", StringComparison.Ordinal) || m.Name.StartsWith("GetField", StringComparison.Ordinal) || m.Name == "InvokeMember")));
        }

        [Fact]
        public void NothingForbiddenIsUsed()
        {
            foreach (var assembly in new[] { Program, Library, Parser })
            {
                var references = GetReferences(assembly);
                var isLibrary = assembly == Library;
                Assert.All(references.Select(GetType).Where(t => t != null && !(isLibrary && RouteTypes.Contains(t.FullName))), t =>
                {
                    // Only to see whether another router still runs; see below.
                    if (isLibrary && t == typeof(System.Diagnostics.Process))
                        return;
                    Assert.DoesNotContain(ForbiddenNamespaces, n => t.Namespace == n || t.Namespace?.StartsWith(n + ".", StringComparison.Ordinal) == true);
                    Assert.DoesNotContain(t, ForbiddenTypes);
                });
                var process = references.Where(m => m is MethodBase && m.DeclaringType == typeof(System.Diagnostics.Process)).Select(m => m.Name).OrderBy(n => n);
                Assert.Equal(isLibrary ? new[] { "get_Id", "GetCurrentProcess", "GetProcessById" } : new string[0], process);
                // The name of a port is only read, in the key that Windows gives for the adapter.
                if (assembly == Parser)
                {
                    Assert.DoesNotContain(typeof(RegistryKey), references);
                    continue;
                }

                var registry = references.Where(m => m is MethodBase && m.DeclaringType == typeof(RegistryKey)).Select(m => m.Name).OrderBy(n => n);
                Assert.Equal(assembly == Library ? new[] { "FromHandle", "GetValue" } : new string[0], registry);
            }
        }

        /// <summary>Functions of Windows: files, serial ports, the list of adapters, and the names of the keys of routers.</summary>
        [Fact]
        public void OnlyKnownLibrariesOfWindowsAreUsed()
        {
            var imports = new[] { Program, Library, Parser }.SelectMany(a => a.GetTypes())
                .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                .Select(m => new { m.Name, Library = m.GetCustomAttribute<DllImportAttribute>()?.Value.ToLowerInvariant() }).Where(i => i.Library != null).ToList();
            Assert.Equal(new[] { "advapi32.dll", "cfgmgr32.dll", "kernel32.dll", "setupapi.dll", "user32.dll" }, imports.Select(i => i.Library).Distinct().OrderBy(n => n));
            // This one also has the registry, services and accounts.
            Assert.Equal(new[] { "CryptAcquireContext", "CryptGetProvParam", "CryptReleaseContext" }, imports.Where(i => i.Library == "advapi32.dll").Select(i => i.Name).OrderBy(n => n));
            // This one could also read keys and other windows.
            Assert.Equal("FlashWindow", Assert.Single(imports, i => i.Library == "user32.dll").Name);
        }

#if !DEBUG
        /// <summary>Its folder often has the name of the user.</summary>
        [Fact]
        public void TheProgramDoesNotTellWhereItWasBuilt() =>
            Assert.DoesNotMatch(@"[A-Za-z]:\\[^\0]*\.pdb", Encoding.ASCII.GetString(File.ReadAllBytes(new Uri(Program.CodeBase).LocalPath)));
#endif

        /// <summary>One small file for 32 and 64 bits, whose other parts are all in .NET Framework 4.8.</summary>
        [Fact]
        public void TheProgramIsOneSmallFile()
        {
            var file = new FileInfo(new Uri(Program.CodeBase).LocalPath);
            Assert.InRange(file.Length, 1, 5 * 1024 * 1024);

            Program.ManifestModule.GetPEKind(out var kind, out var machine);
            Assert.Equal((PortableExecutableKinds.ILOnly, ImageFileMachine.I386), (kind, machine));

            var embedded = Program.GetManifestResourceNames().Where(n => n.StartsWith("Configurator.Libraries.", StringComparison.Ordinal))
                .Select(n => Path.GetFileNameWithoutExtension(n.Substring("Configurator.Libraries.".Length))).ToList();
            Assert.Equal(new[] { "Configurator.Core", "YamlDotNet" }, embedded.OrderBy(n => n));
            var others = new[] { Program, Library, Parser }.SelectMany(a => a.GetReferencedAssemblies()).Where(n => !embedded.Contains(n.Name)).Distinct();
            Assert.All(others, n => Assert.True(Assembly.Load(n).GlobalAssemblyCache, n.FullName));
            Assert.All(others, n => Assert.Contains(string.Concat(n.GetPublicKeyToken().Select(b => b.ToString("x2"))), new[] { "b77a5c561934e089", "b03f5f7f11d50a3a" }));
        }
    }
}
