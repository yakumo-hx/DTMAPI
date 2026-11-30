using System;
using DTMAPI.Abstractions;
using DTMAPI.Core.Runtime;
using DTMAPI.Core.Services;

namespace DTMAPI.UnitTests
{
    internal static partial class Program
    {
        private static void OptionalServicesEnforceOwnerLifetime()
        {
            bool active = true;
            int made = 0;
            Action check = () => { if (!active) throw new InvalidOperationException("inactive owner"); };
            var scope = new OwnerServiceScope(check, () => { }, (type, guard) =>
                type == typeof(IServiceProbe) ? new ServiceProbe(guard, ++made) : null);
            var helper = new DtmHelper(null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, scope);
            IServiceProbe first = helper.GetRequiredService<IServiceProbe>("0.7.0", "0.7.0");
            Assert(ReferenceEquals(first, helper.GetOptionalService<IServiceProbe>()) && made == 1, "An owner must reuse its service instance.");
            Assert(helper.GetOptionalService<object>() == null, "Assignable object must not bypass the exact contract allowlist.");
            try { helper.GetRequiredService<IDisposable>("0.7.0", "0.7.0"); throw new Exception("missing service accepted"); }
            catch (NotSupportedException ex) { Assert(ex.Message.Contains("Runtime >= 0.7.0") && ex.Message.Contains("API target >= 0.7.0"), "Missing service must name both minimum targets."); }
            active = false;
            AssertThrows(() => first.Use(), "Held service must enforce owner validity on each operation.");
            active = true;
            var probe = (ServiceProbe)first;
            probe.OnDispose = () =>
            {
                AssertThrows(() => helper.GetOptionalService<IServiceProbe>(), "Dispose reentry must not reacquire a service.");
                scope.Close();
            };
            scope.Close();
            AssertThrows(() => first.Use(), "Closed service references reject new calls.");
            scope.Close();
            Assert(probe.DisposeCount == 1, "Disposal runs once.");

            var other = new OwnerServiceScope(() => { }, () => { }, (type, guard) =>
                type == typeof(IServiceProbe) ? new ServiceProbe(guard, 2) : null);
            IServiceProbe otherInstance = other.GetService<IServiceProbe>()!;
            Assert(!ReferenceEquals(first, otherInstance) && otherInstance.Use() == 2, "Closing owner A must not close owner B.");
            other.Close();

            var manager = new OwnerServiceManager();
            var a = manager.Create("Owner.A", () => { }, () => { });
            var b = manager.Create("Owner.B", () => { }, () => { });
            Assert(a.GetService<IServiceProbe>() == null, "Internal test service must not be available in the production catalog.");
            manager.RemoveOwner("owner.a");
            AssertThrows(() => a.GetService<IServiceProbe>(), "Entry failure closes the original helper scope.");
            Assert(b.GetService<IServiceProbe>() == null, "Cleanup must isolate owner IDs.");
            var replacement = manager.Create("Owner.A", () => { }, () => { });
            Assert(!ReferenceEquals(a, replacement), "A new owner activation must use a new scope.");
            AssertThrows(() => a.GetService<IServiceProbe>(), "Old helper must not revive when the same owner ID reactivates.");
            manager.RemoveOwner("Owner.A");
            manager.RemoveOwner("Owner.B");
        }

        private static void OptionalServicesHandleConstructionReentryAndThreadBoundary()
        {
            OwnerServiceScope? scope = null;
            ServiceProbe? constructed = null;
            scope = new OwnerServiceScope(() => { }, () => { }, (type, guard) =>
            {
                AssertThrows(() => scope!.GetService<IServiceProbe>(), "Recursive construction must be rejected.");
                scope!.Close();
                constructed = new ServiceProbe(guard, 3);
                return constructed;
            });
            AssertThrows(() => scope.GetService<IServiceProbe>(), "Closure during construction cannot return a live service.");
            Assert(constructed!.DisposeCount == 1, "A resource returned after reentrant close must still be cleaned up.");
            var wrongThread = new OwnerServiceScope(() => { }, () => throw new InvalidOperationException("wrong thread"), (type, guard) => throw new Exception("factory must not run"));
            AssertThrows(() => wrongThread.GetService<IServiceProbe>(), "Query must enforce the existing Runtime thread boundary before factory execution.");
        }

        private interface IServiceProbe { int Use(); }
        private sealed class ServiceProbe : IServiceProbe, IDisposable
        {
            private readonly Action guard;
            private readonly int value;
            public Action? OnDispose;
            public bool FailDisposeOnce;
            public int DisposeCount;
            public ServiceProbe(Action guard, int value) { this.guard = guard; this.value = value; }
            public int Use() { guard(); return value; }
            public void Dispose()
            {
                DisposeCount++;
                OnDispose?.Invoke();
                if (FailDisposeOnce) { FailDisposeOnce = false; throw new InvalidOperationException("retry disposal"); }
            }
        }
    }
}
