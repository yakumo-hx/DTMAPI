using System;
using System.Threading;
using DTMAPI.Abstractions;
using DTMAPI.Core.Manifesting;
using DTMAPI.Core.Runtime;
using DTMAPI.ModConfigMenu;

namespace DTMAPI.UnitTests
{
    internal static partial class Program
    {
        private static void ModalSessionsRejectStaleClosure()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                var runtime = new DtmApiRuntime(new FakeHost(NewTempGameDir()), new ConfigMenuRegistry());
                runtime.Start(string.Empty);
                var owner = new ManifestModel { UniqueID = "DTMAPI.Tests.ModalA", Name = "Modal A", Version = "1.0.0" };
                var other = new ManifestModel { UniqueID = "DTMAPI.Tests.ModalB", Name = "Modal B", Version = "1.0.0" };
                runtime.BeginOwnerEntry(owner.UniqueID);
                runtime.ActivateOwnerEntry(owner);
                runtime.BeginOwnerEntry(other.UniqueID);
                runtime.ActivateOwnerEntry(other);
                IUiModalSessions Modal(string id) => (IUiModalSessions)runtime.UI.CreateOwnerBound(id,
                    () => runtime.EnsureModHelperRuntimeThread(id), () => runtime.EnsureModOwnerRegistrationAllowed(id));
                IUiModalSessions a = Modal(owner.UniqueID);
                IUiModalSessions b = Modal(other.UniqueID);
                DtmModalOpenResult result = a.OpenModal("modal");
                Assert(b.OpenModal("other").Status == DtmModalOpenStatus.Busy, "A second owner must wait for the modal to close.");
                IUiModalSession old = result.Session!;
                DtmModalOpenResult repeated = a.OpenModal("MODAL");
                Assert(repeated.Status == DtmModalOpenStatus.AlreadyOpen && repeated.Session!.Sequence == old.Sequence,
                    "Repeated same-owner/menu open aliases the current generation without dispatching another open.");
                Assert(old.Close() && !old.IsOpen, "Close must report that the exact session was released even if a subscriber throws.");
                IUiModalSession newer = a.OpenModal("modal").Session!;
                Assert(newer.Sequence > old.Sequence && !old.Close(), "Old Close cannot release a same-ID successor.");
                repeated.Session!.Dispose();
                old.Dispose();
                old.Dispose();
                Assert(newer.IsOpen, "Repeated Dispose and aliases of an old session cannot release its successor.");
                Exception? offThread = null;
                var thread = new Thread(() => { try { newer.Close(); } catch (Exception ex) { offThread = ex; } });
                thread.Start(); thread.Join();
                Assert(offThread is InvalidOperationException && newer.IsOpen, "Off-thread release must fail before mutation.");
                runtime.RollbackFailedEntry(owner.UniqueID);
                newer.Dispose();
                Assert(!newer.IsOpen && !runtime.UI.IsOpen, "Owner teardown releases the modal.");
                AssertThrows(() => a.OpenModal("modal"), "A deactivated helper cannot acquire again.");
                runtime.NotifyRuntimeShutdown();
            }
            finally { RestorePersistentRoot(previousRoot); }
        }
    }
}
