using System;
using System.IO;
using DTMAPI.Abstractions;
using DTMAPI.Abstractions.Internal;
using DTMAPI.Core.Manifesting;
using DTMAPI.Core.Runtime;
using DTMAPI.Core.Services;

namespace DTMAPI.UnitTests
{
    internal static partial class Program
    {
        private static void BuiltinProviderOriginSurvivesUnavailableComponents()
        {
            var registry = new ModRegistryService();
            registry.ReserveRuntimeProvider("Builtin.Capability");
            Assert(registry.IsRuntimeProvider("Builtin.Capability") && !registry.IsLoaded("Builtin.Capability"),
                "Reserved origin and available API are distinct facts.");
            var metadata = new ManifestModel { UniqueID = "Builtin.Capability", Version = "1.0.0" };
            AssertThrows<InvalidOperationException>(() => registry.AddLoaded(metadata), "A package cannot impersonate an unavailable built-in Provider.");
            registry.RegisterRuntimeApiFactory<IUnitProbeApi>(metadata.UniqueID, "1.0.0", (_, _) => new ContentScopeProbe());
            Assert(registry.IsLoaded(metadata.UniqueID), "Publishing an API makes the built-in capability available.");
            Assert(registry.Get(metadata.UniqueID) == null && registry.GetAll().Count == 0 && registry.TryGetVersion(metadata.UniqueID, out string version) && version == "1.0.0", "A built-in Provider has a version and API without a fabricated package manifest.");
            int roots = registry.TotalRootCount;
            Assert(registry.GetContributionApi<IUnitProbeApi>(new ManifestModel { UniqueID = "Consumer" }, metadata.UniqueID, () => { }) != null && registry.TotalRootCount == roots, "Internal domain lookup does not create an unowned facade cache root.");
            registry.RemoveOwner(metadata.UniqueID);
            Assert(registry.IsRuntimeProvider(metadata.UniqueID) && !registry.IsLoaded(metadata.UniqueID) && registry.TotalRootCount == 0,
                "Closing a Provider removes active roots but retains its origin reservation.");
            AssertThrows<InvalidOperationException>(() => registry.AddLoaded(metadata), "Failed or closed modules cannot become ordinary Mods.");
        }
        private sealed class ContentScopeProbe : IUnitProbeApi, IOwnerBoundApiFactory
        {
            private readonly Action guard;
            private readonly string owner;
            internal ContentScopeProbe(Action? guard = null, string owner = "root") { this.guard = guard ?? (() => { }); this.owner = owner; }
            public string Owner { get { guard(); return owner; } }
            public object CreateOwnerBoundApi(Type apiType, IManifest consumer, Action ensureOwnerActive) => new ContentScopeProbe(ensureOwnerActive, consumer.UniqueID);
        }

        private sealed class ProbePackActivation : IRuntimeContentSource
        {
            private readonly Action activate, dispose;
            internal ProbePackActivation(Action activate, Action dispose) { this.activate = activate; this.dispose = dispose; }
            public void Activate() => activate();
            public void Dispose() => dispose();
        }
    }
}
