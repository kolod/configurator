using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Configurator.Core.Agents;
using Configurator.Core.Archives;
using Configurator.Core.Communication;
using Configurator.Core.Communication.Modbus;
using Configurator.Core.Communication.Oven;
using Configurator.Core.Communication.Ports;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Communication
{
    public class ConfirmationTests
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private readonly SimulatedDevice _device = DriveFixtures.Create();

        [Fact]
        public void MissingDecisionsAreNamed()
        {
            _device.Registers.Remove(ChangeFixtures.Register("F0.00"));
            _device.Registers.Remove(ChangeFixtures.Register("U0.00"));
            using (var session = DriveFixtures.Open(_device))
            {
                var plan = ChangeFixtures.Plan(session, ("F1.00", 10), ("F1.04", 10), ("F1.01", 100));
                var none = plan.Confirm(null);
                Assert.Null(none.Confirmation);
                Assert.Equal(new[] { Decision.ModelConfirmed, Decision.UnknownConditionsAccepted }, none.Missing);

                // Each parameter has to be accepted.
                var decisions = new Decisions { ModelConfirmed = true, UnknownConditionsAccepted = new[] { ArchiveFixtures.Key("F1.00") } };
                Assert.Equal(new[] { Decision.UnknownConditionsAccepted }, plan.Confirm(decisions).Missing);

                decisions.UnknownConditionsAccepted = new[] { ArchiveFixtures.Key("F1.00"), ArchiveFixtures.Key("F1.04") };
                Assert.Equal("F1.00=Written F1.01=Written F1.04=Written", ChangeFixtures.Text(ChangeFixtures.Execute(plan, decisions)));
            }
        }

        [Fact]
        public void LaterChangeOfTheDecisionsHasNoEffect()
        {
            _device.Registers.Remove(ChangeFixtures.Register("U0.00"));
            using (var session = DriveFixtures.Open(_device))
            {
                var accepted = new List<ItemKey> { ArchiveFixtures.Key("F1.00") };
                var confirmation = ChangeFixtures.Confirm(ChangeFixtures.Plan(session, ("F1.00", 10)), new Decisions { UnknownConditionsAccepted = accepted });
                accepted.Clear();
                Assert.Equal(ChangeEnd.Finished, ChangeExecutor.Execute(confirmation).End);
            }
        }

        [Fact]
        public void BlockedPlanCannotBeConfirmed()
        {
            DriveFixtures.Set(_device, "F0.00", 23);
            using (var session = DriveFixtures.Open(_device))
                Assert.Throws<InvalidOperationException>(() => ChangeFixtures.Plan(session, ("F1.01", 1)).Confirm(new Decisions { ModelConfirmed = true }));
        }

        /// <summary>FR-021c of feature 004: a converter can answer from its memory, so what is read is not certain.</summary>
        [Fact]
        public void AConverterHasToBeAccepted()
        {
            using (var session = OnlineFixtures.OpenByConverter(_device))
            {
                var plan = ChangeFixtures.Plan(session, ("F1.01", 100));
                Assert.Equal(new[] { Decision.ConverterAccepted }, plan.NeededDecisions);
                foreach (var decisions in new[] { null, new Decisions(), new Decisions { ModelConfirmed = true, OtherDeviceAccepted = true, CopyDeclined = true } })
                {
                    var none = plan.Confirm(decisions);
                    Assert.Null(none.Confirmation);
                    Assert.Equal(new[] { Decision.ConverterAccepted }, none.Missing);
                }

                Assert.Empty(_device.Writes);
                // Only a write remembers it, not the confirmation alone.
                var confirmation = plan.Confirm(new Decisions { ConverterAccepted = true }).Confirmation;
                Assert.Equal(new[] { Decision.ConverterAccepted }, ChangeFixtures.Plan(session, ("F1.04", 10)).NeededDecisions);
                Assert.Equal(ChangeEnd.Finished, ChangeExecutor.Execute(confirmation).End);
                Assert.Empty(ChangeFixtures.Plan(session, ("F1.04", 10)).NeededDecisions);
            }

            // Another connection needs it again, and a line without a converter never does.
            using (var session = OnlineFixtures.OpenByConverter(_device))
                Assert.Equal(new[] { Decision.ConverterAccepted }, ChangeFixtures.Plan(session, ("F1.04", 20)).NeededDecisions);
            using (var session = DriveFixtures.Open(_device))
                Assert.Empty(ChangeFixtures.Plan(session, ("F1.04", 20)).NeededDecisions);
        }

        [Fact]
        public void ConfirmationWorksOnce()
        {
            using (var session = DriveFixtures.Open(_device))
            {
                var confirmation = ChangeFixtures.Confirm(ChangeFixtures.Plan(session, ("F1.01", 100)));
                Assert.Equal(ChangeEnd.Finished, ChangeExecutor.Execute(confirmation).End);
                DriveFixtures.Set(_device, "F1.01", 879);
                var requests = _device.Requests.Count;
                Assert.Throws<InvalidOperationException>(() => ChangeExecutor.Execute(confirmation));
                Assert.Equal(requests, _device.Requests.Count);
            }
        }

        [Fact]
        public void ConfirmationIsOnlyForItsSession()
        {
            Confirmation confirmation;
            using (var session = DriveFixtures.Open(_device))
                confirmation = ChangeFixtures.Confirm(ChangeFixtures.Plan(session, ("F1.01", 100)));
            using (DriveFixtures.Open(_device))
                Assert.Throws<ObjectDisposedException>(() => ChangeExecutor.Execute(confirmation));
            Assert.Empty(_device.Writes);
        }

        [Fact]
        public void NoOtherPublicWayToAWrite()
        {
            var types = typeof(DeviceSession).Assembly.GetTypes();
            foreach (var type in new[]
                     {
                         typeof(LineMaster), typeof(ModbusMaster), typeof(ModbusFrame), typeof(ModbusDriver), typeof(OvenMaster), typeof(OvenFrame), typeof(OvenDriver),
                         typeof(IProtocolDriver), typeof(ProtocolDrivers), typeof(ILine), typeof(IByteChannel), typeof(Win32SerialPort)
                     })
                Assert.False(type.IsVisible, type.Name);
            foreach (var type in new[] { typeof(Confirmation), typeof(ChangePlan), typeof(PlannedWrite) })
                Assert.Empty(type.GetConstructors());

            var write = typeof(DeviceSession).GetMethod("Write", All);
            Assert.False(write.IsPublic);
            // From the session every protocol has only its own driver and master on the way to the line.
            AssertCallers(typeof(IProtocolDriver), typeof(DeviceSession));
            AssertCallers(typeof(ModbusDriver));
            AssertCallers(typeof(OvenDriver));
            AssertCallers(typeof(ModbusMaster), typeof(ModbusDriver));
            AssertCallers(typeof(OvenMaster), typeof(OvenDriver));
            AssertCallers(typeof(LineMaster), typeof(ModbusMaster), typeof(OvenMaster));
            Assert.All(Callers(types, write), c => Assert.Equal(typeof(ChangeExecutor), c.DeclaringType.DeclaringType ?? c.DeclaringType));
            Assert.NotEmpty(Callers(types, write));
            var step = typeof(DeviceSession).GetMethod("WriteStep", All);
            Assert.False(step.IsPublic);
            Assert.All(Callers(types, step), c => Assert.Equal(typeof(ChangeExecutor), c.DeclaringType.DeclaringType ?? c.DeclaringType));

            var takers = types.Where(t => t.IsVisible).SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                .Where(m => m.GetParameters().Any(p => p.ParameterType == typeof(Confirmation)));
            Assert.Equal(new[] { (typeof(AgentServer), "Confirm"), (typeof(ChangeExecutor), "Execute"), (typeof(Workspace), "Execute") },
                takers.Select(m => (m.DeclaringType, m.Name)).OrderBy(m => m.DeclaringType.Name));
            // The workspace only hands the confirmation on, by its worker.
            Assert.All(Callers(types, typeof(ChangeExecutor).GetMethod("Execute")), c => Assert.Equal(typeof(DeviceWorker), c.DeclaringType.DeclaringType ?? c.DeclaringType));
            Assert.NotEmpty(Callers(types, typeof(ChangeExecutor).GetMethod("Execute")));
            var makers = types.SelectMany(t => t.GetMethods(All).Cast<MethodBase>().Concat(t.GetConstructors(All)))
                .Where(m => Calls(m, typeof(Confirmation).GetConstructors(All).Single()));
            Assert.Equal((typeof(ChangePlan), "Confirm"), (makers.Single().DeclaringType, makers.Single().Name));

            // What an agent sends never becomes a confirmation: only the window calls these (FR-024).
            foreach (var called in new[]
                     {
                         typeof(ChangePlan).GetMethod("Confirm"), typeof(ChangePlanner).GetMethod("PlanChanges"), typeof(ChangePlanner).GetMethod("PlanRestore"),
                         typeof(Workspace).GetMethod("PlanChange"), typeof(Workspace).GetMethod("PlanRestore")
                     })
            {
                Assert.NotNull(called);
                Assert.DoesNotContain(Callers(types, called), c => c.DeclaringType.Namespace == typeof(AgentServer).Namespace);
            }

            // Within the library nobody hands on a confirmation of a proposal but the member that the window calls.
            var hand = typeof(Proposals).GetMethod("Confirm", new[] { typeof(Proposal), typeof(Confirmation) });
            Assert.Equal((typeof(AgentServer), "Confirm"), Assert.Single(Callers(types, hand).Select(c => (c.DeclaringType, c.Name))));
            Assert.Empty(Callers(types, typeof(AgentServer).GetMethod("Confirm", new[] { typeof(Proposal), typeof(Confirmation) })));
            Assert.Empty(Callers(types, typeof(AgentServer).GetMethod("Show")));

            void AssertCallers(Type type, params Type[] expected) => Assert.Equal(expected.Select(e => e.Name),
                Callers(types, type.GetMethod("Write", All | BindingFlags.DeclaredOnly)).Select(c => c.DeclaringType.Name).Distinct().OrderBy(n => n));
        }

        /// <summary>The same for the open file (FR-035 of feature 008).</summary>
        [Fact]
        public void NoOtherWayToAChangeOfTheOpenFile()
        {
            var types = typeof(DeviceSession).Assembly.GetTypes();
            foreach (var type in new[] { typeof(FileConfirmation), typeof(FileChangePlan) })
                Assert.Empty(type.GetConstructors());
            var maker = Assert.Single(types.SelectMany(t => t.GetMethods(All)), m => Calls(m, typeof(FileConfirmation).GetConstructors(All).Single()));
            Assert.Equal((typeof(FileChangePlan), "Confirm"), (maker.DeclaringType, maker.Name));
            // Only the window calls these.
            Assert.Empty(Callers(types, maker));
            Assert.Empty(Callers(types, typeof(AgentServer).GetMethod("Confirm", new[] { typeof(Proposal), typeof(FileConfirmation) })));
            Assert.Empty(Callers(types, typeof(AgentServer).GetMethod("ShowFile")));
            AssertCaller(typeof(Proposals).GetMethod("Confirm", new[] { typeof(Proposal), typeof(FileConfirmation) }), typeof(AgentServer));
            AssertCaller(typeof(Workspace).GetMethod("Apply", All), typeof(Proposals));
            AssertCaller(typeof(ParameterArchive).GetMethod("AddVersionToSame", All), typeof(Workspace));
            AssertCaller(typeof(ParameterArchive).GetMethod("ReplaceDescription", All), typeof(Workspace));
            // No tool saves into an existing file; a new one is made in one place.
            foreach (var name in new[] { "AddVersion", "ReplaceLast" })
                Assert.DoesNotContain(Callers(types, typeof(ParameterArchive).GetMethod(name)), c => c.DeclaringType.Namespace == typeof(AgentServer).Namespace);
            Assert.Equal(new[] { typeof(NewFiles) }, types.Where(t => t.Namespace == typeof(AgentServer).Namespace)
                .Where(t => t.GetMethods(All).Any(m => typeof(ParameterArchive).GetMethods().Where(c => c.Name == "Create").Any(c => Calls(m, c)))));

            void AssertCaller(MethodBase called, Type expected) =>
                Assert.All(Assert.IsAssignableFrom<IReadOnlyList<MethodBase>>(Callers(types, called)).DefaultIfEmpty(), c => Assert.Equal(expected, FindOuter(c?.DeclaringType)));
        }

        private static Type FindOuter(Type type) => type?.DeclaringType == null ? type : FindOuter(type.DeclaringType);

        private static IReadOnlyList<MethodBase> Callers(IEnumerable<Type> types, MethodBase called) =>
            types.SelectMany(t => t.GetMethods(All).Cast<MethodBase>().Concat(t.GetConstructors(All))).Where(m => Calls(m, called)).ToList();

        /// <summary>The method body contains call, callvirt, newobj or ldftn with this method.</summary>
        private static bool Calls(MethodBase method, MethodBase called)
        {
            var code = method.GetMethodBody()?.GetILAsByteArray();
            if (code == null)
                return false;
            var token = BitConverter.GetBytes(called.MetadataToken);
            for (var i = 1; i + 4 <= code.Length; i++)
            {
                if ((code[i - 1] == 0x28 || code[i - 1] == 0x6F || code[i - 1] == 0x73 || code[i - 1] == 0x06) &&
                    code.Skip(i).Take(4).SequenceEqual(token))
                    return true;
            }

            return false;
        }
    }
}
