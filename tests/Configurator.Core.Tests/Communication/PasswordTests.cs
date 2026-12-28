using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class PasswordTests : TemporaryFolder
    {
        [Theory]
        [InlineData("accepted")]
        [InlineData("refused")]
        [InlineData("silent")]
        [InlineData("odd answer")]
        [InlineData("echo")]
        [InlineData("not marked as secret")]
        public void PasswordIsNowhereAfterwards(string behaviour)
        {
            var device = ChangeFixtures.CreateLockable();
            device.HasEcho = behaviour == "echo";
            var description = behaviour == "not marked as secret"
                ? ChangeFixtures.Changed(("access: write, flags: [secret] }", "access: write }"))
                : DriveFixtures.Drive;
            using (var session = DriveFixtures.Open(device, description: description))
            {
                var archive = ParameterArchive.Create(ArchivePath, Encoding.UTF8.GetBytes(DescriptionFixtures.DeviceText("drive.yaml")),
                    ChangeFixtures.Backup(session)).Value;
                DriveFixtures.Set(device, "F1.01", 1);
                var plan = ChangeFixtures.PlanRestore(session, archive.Versions[0]);
                var confirmation = ChangeFixtures.Confirm(plan, ChangeFixtures.Decide());
                Assert.True(Holds(confirmation, new HashSet<object>(new ByReference()))); // the search works
                if (behaviour == "refused")
                    device.OnWrite = (register, value) => null;
                device.GetFault = (n, r) => r.Register != 0xF063 ? null : behaviour == "silent" ? Fault.Silent :
                    behaviour == "odd answer" ? new Fault { Before = new byte[] { 9 }, Change = a => a.Take(7).ToArray() } : null;

                var report = ChangeExecutor.Execute(confirmation, archive);
                Assert.Equal(ChangeFixtures.Password, device.Writes.First().Value);
                foreach (var result in new object[] { confirmation, plan, report })
                    Assert.False(Holds(result, new HashSet<object>(new ByReference())));
                Assert.DoesNotContain(session.Frames.GetFrames(), f => f.ToString().Replace(" ", "").Contains("5A7E"));
            }

            foreach (var entry in ArchiveFixtures.Unzip(ArchivePath).Values)
                Assert.DoesNotContain(ChangeFixtures.Password.ToString(), Encoding.UTF8.GetString(entry));
        }

        /// <summary>Whether the password can be reached through any field.</summary>
        private static bool Holds(object value, HashSet<object> seen)
        {
            if (value == null || value is string || value is Delegate || !value.GetType().IsValueType && !seen.Add(value))
                return false;
            if (value is RawValue raw)
                return raw.Kind == RawValueKind.Integer && raw.Integer == ChangeFixtures.Password;
            if (value is IEnumerable list)
                return list.Cast<object>().Any(v => Holds(v, seen));
            var type = value.GetType();
            var isPair = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>);
            if (type.Assembly != typeof(RawValue).Assembly && !isPair || type.IsEnum)
                return false;
            for (; type != null && type != typeof(object); type = type.BaseType)
            {
                if (type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                    .Any(f => Holds(f.GetValue(value), seen)))
                    return true;
            }

            return false;
        }

        private sealed class ByReference : IEqualityComparer<object>
        {
            bool IEqualityComparer<object>.Equals(object x, object y) => ReferenceEquals(x, y);

            public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
