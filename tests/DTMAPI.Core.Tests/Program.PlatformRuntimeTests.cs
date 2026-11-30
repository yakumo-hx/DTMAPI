using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTMAPI.Abstractions;
using DTMAPI.Core.Runtime;
using DTMAPI.Core.Diagnostics;
using DTMAPI.Core.Services;

namespace DTMAPI.UnitTests
{
    internal static partial class Program
    {
        private static void PlatformContextInvalidatesBeforeCallbacksAndRejectsFailedReadiness()
        {
            var fixture = new PlatformFixture();
            var runtime = fixture.Runtime;
            var context = fixture.Service<IDtmRuntimeContext>("A");
            var scheduler = fixture.Runtime.GetScheduler("A");
            runtime.ReturnToTitle(true);
            Assert(scheduler.Post(() => throw new Exception(), DtmWorkScope.CurrentWorld).Status == DtmWorkStatus.Rejected, "Title cannot capture a world scope.");
            long failed = runtime.BeginSaveAttempt();
            runtime.ObserveAfterLoad();
            runtime.CompleteSaveAttempt(false);
            runtime.ObserveWorldReady();
            Assert(!context.Snapshot.IsWorldReady && !context.Snapshot.SaveSessionEpoch.HasValue, "Native false must invalidate even after a partial after-load observation.");
            long next = runtime.BeginSaveAttempt();
            Assert(next > failed, "Failure consumes a save generation.");
            runtime.ObserveWorldReady();
            Assert(!context.Snapshot.IsWorldReady, "Native presence before success/AfterLoad cannot make context ready.");
            runtime.ObserveAfterLoad(); runtime.CompleteSaveAttempt(true); runtime.ObserveWorldReady();
            var first = context.Snapshot;
            Assert(first.IsWorldReady && first.SaveSessionEpoch == next, "Fresh success plus native ready establishes the current world.");
            var world = scheduler.Delay(() => throw new Exception("old world executed"), TimeSpan.FromHours(1), DtmWorkScope.CurrentWorld);
            var save = scheduler.Delay(() => { }, TimeSpan.FromHours(1), DtmWorkScope.CurrentSaveSession);
            int notices = 0;
            using var subscription = context.Subscribe(snapshot =>
            {
                Assert(ReferenceEquals(snapshot, context.Snapshot), "Publish must precede the owner notification.");
                Assert(world.Status == DtmWorkStatus.Cancelled, "Old world work must be cancelled before notifications.");
                notices++;
            });
            runtime.BeginWorldTransition();
            Assert(context.Snapshot.Phase == DtmRuntimePhase.LoadingWorld && context.Snapshot.SaveSessionEpoch == next && save.Status == DtmWorkStatus.Queued, "Scene transition invalidates only world scope.");
            runtime.ObserveWorldReady();
            Assert(context.Snapshot.WorldEpoch > first.WorldEpoch && first.IsWorldReady, "New world epoch must increase without mutating old snapshots.");
            runtime.ReturnToTitle(false);
            Assert(save.Status == DtmWorkStatus.Cancelled && context.Snapshot.Phase == DtmRuntimePhase.ReturningToTitle && notices == 3, "Title request cancels save work before native cleanup.");
            var background = Task.Run(() => (context.Snapshot, context.IsMainThread)).GetAwaiter().GetResult();
            Assert(!background.IsMainThread && ReferenceEquals(background.Snapshot, context.Snapshot), "Background snapshot reads must avoid native/thread-dependent data.");
        }

        private static void PlatformSchedulerHonorsTickOrderFairnessAndDelay()
        {
            var idle = new PlatformFixture();
            idle.Runtime.GetScheduler("idle-owner");
            for (ulong tick = 1; tick <= 1024; tick++) { idle.Runtime.BeginTick(tick); idle.Runtime.Drain(); }
            long beforeIdle = GC.GetAllocatedBytesForCurrentThread();
            for (ulong tick = 1025; tick <= 11024; tick++) { idle.Runtime.BeginTick(tick); idle.Runtime.Drain(); }
            Assert(GC.GetAllocatedBytesForCurrentThread() == beforeIdle,
                "An activated but idle scheduler owner must not allocate across 10k frames.");
            var f = new PlatformFixture();
            var a = f.Runtime.GetScheduler("A");
            var b = f.Runtime.GetScheduler("B");
            var order = new List<string>();
            f.Runtime.BeginTick(1);
            a.NextTick(() => order.Add("next"));
            a.Post(() => { order.Add("post"); a.Post(() => order.Add("nested")); f.Runtime.Drain(); });
            f.Runtime.Drain(); f.Runtime.Drain();
            Assert(order.SequenceEqual(new[] { "post" }), "NextTick and callback submissions cannot run in the same drain, including reentrant/duplicate drains.");
            f.Runtime.BeginTick(2); f.Runtime.Drain();
            Assert(order.SequenceEqual(new[] { "post", "next", "nested" }), "Next tick must release eligible work in same-owner FIFO order.");
            var delayed = a.Delay(() => order.Add("delayed"), TimeSpan.FromMilliseconds(100));
            a.Post(() => order.Add("a1")); a.Post(() => order.Add("a2"));
            b.Post(() => order.Add("b1"));
            f.Runtime.BeginTick(3); f.Runtime.Drain();
            Assert(order.Skip(3).SequenceEqual(new[] { "b1", "a1", "a2" }), "Persistent round-robin fairness must admit B despite A flood and A's future delay.");
            f.Runtime.BeginTick(4); f.Runtime.Drain();
            Assert(order.Last() == "a2" && delayed.Status == DtmWorkStatus.Queued, "Future delay must not block ready same-owner work.");
            var expired = b.Delay(() => throw new Exception(), TimeSpan.FromDays(1), queueTimeout: TimeSpan.FromMilliseconds(10));
            f.Now = 100; f.Runtime.BeginTick(5); f.Runtime.Drain();
            Assert(delayed.Status == DtmWorkStatus.Succeeded && expired.Status == DtmWorkStatus.Expired, "Monotonic deadline and delay are independent.");
        }

        private static void PlatformSchedulerUsesMainThreadAndCompletesAsynchronously()
        {
            var f = new PlatformFixture();
            var scheduler = f.Runtime.GetScheduler("A");
            using var cancelled = new CancellationTokenSource();
            var pending = scheduler.Delay(() => throw new Exception(), TimeSpan.FromDays(1), cancellationToken: cancelled.Token);
            cancelled.Cancel();
            f.Runtime.BeginTick(0);
            f.Runtime.Drain();
            Assert(pending.Status == DtmWorkStatus.Cancelled && !pending.TryCancel() && f.Runtime.PendingWorkCount == 0,
                "The main thread drops cancelled delayed work before execution.");
            bool rejected = Task.Run(() =>
            {
                try { scheduler.Post(() => { }); return false; }
                catch (InvalidOperationException) { return true; }
            }).GetAwaiter().GetResult();
            Assert(rejected && f.Runtime.PendingWorkCount == 0, "Worker submissions cannot enter the queue.");
            bool couldCancel = true;
            IDtmScheduledWork? running = null;
            running = scheduler.Post(() => couldCancel = running!.TryCancel());
            int completionThread = 0;
            var continuation = running.Completion.ContinueWith(_ => completionThread = Thread.CurrentThread.ManagedThreadId, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            f.Runtime.BeginTick(1); f.Runtime.Drain(); continuation.GetAwaiter().GetResult();
            Assert(!couldCancel && running.Status == DtmWorkStatus.Succeeded && completionThread != f.MainThread, "Running work cannot be cancelled and completion continuations cannot inline on its Runtime callback.");
            Action fail = () => throw new InvalidOperationException(new string('x', 2000));
            var failed = scheduler.Post(fail);
            scheduler.Post(fail);
            int good = 0;
            var success = f.Runtime.GetScheduler("B").Post(() => good++);
            f.Runtime.BeginTick(2); f.Runtime.Drain();
            Assert(failed.Status == DtmWorkStatus.Failed && failed.Completion.Result.Message.Contains(new string('x', 2000)) && success.Status == DtmWorkStatus.Succeeded && good == 1 && f.Diagnostics.GetErrors().Count == 1, "A failed owner callback produces complete diagnostics and cannot block another owner.");
        }

        private static void PlatformResourcesCloseInReverseOrderAndRetryFailures()
        {
            OwnedCleanupAuthorExampleUsesActualPlatformResources();
            var f = new PlatformFixture();
            var resources = f.Service<IDtmOwnedResources>("A");
            var scheduler = f.Runtime.GetScheduler("A");
            var context = f.Service<IDtmRuntimeContext>("A");
            var order = new List<int>();
            int attempts = 0;
            resources.Register(new PlatformDispose(() => order.Add(1)));
            var failed = resources.Register(new PlatformDispose(() => { order.Add(2); if (++attempts == 1) throw new Exception("once"); }));
            var detached = resources.Register(new PlatformDispose(() => throw new Exception("unregistered must not dispose")));
            Assert(detached.Unregister(), "Unregister releases ownership without disposal.");
            var queued = resources.Register(new PlatformDispose(() => { Assert(Thread.CurrentThread.ManagedThreadId == f.MainThread, "Disposal must run on Runtime thread."); order.Add(3); }));
            var disposal = scheduler.Post(queued.Dispose);
            Assert(disposal.Status == DtmWorkStatus.Queued && queued.Status == DtmResourceStatus.Registered && order.Count == 0,
                "Background callers submit disposal through the scheduler without touching the resource.");
            f.Runtime.BeginTick(1); f.Runtime.Drain();
            Assert(order.SequenceEqual(new[] { 3 }) && queued.Status == DtmResourceStatus.Disposed && disposal.Status == DtmWorkStatus.Succeeded,
                "Scheduled disposal runs on the runtime thread.");
            f.Runtime.RemoveOwner("a");
            Assert(order.SequenceEqual(new[] { 3, 2, 1 }) && failed.Status == DtmResourceStatus.Failed, "Owner closes resources in reverse order and isolates disposal failure.");
            AssertThrows(() => context.Snapshot.ToString(), "Held context cannot revive a closed owner.");
            Assert(scheduler.Post(() => { }).Status == DtmWorkStatus.Rejected, "Held scheduler rejects after close.");
            AssertThrows(() => resources.Register(new PlatformDispose(() => { })), "Closed resources cannot accept registration.");
            var newOwner = f.Runtime.GetScheduler("A");
            Assert(!ReferenceEquals(newOwner, scheduler) && scheduler.Post(() => { }).Status == DtmWorkStatus.Rejected, "A new activation cannot reactivate an old facade.");
        }

        private static void OwnedCleanupAuthorExampleUsesActualPlatformResources()
        {
            var f = new PlatformFixture();
            var demo = new Samples.OwnedCleanup.CleanupDemo(f.Service<IDtmOwnedResources>("Example"));
            Assert(demo.Close().Contains("motion=Failed", StringComparison.Ordinal) && !demo.HookAttached && !demo.CallbacksActive,
                "The runnable author example must detach hooks despite a restoration failure and report that failure.");
            Assert(demo.Close().Contains("motion=Disposed", StringComparison.Ordinal) && demo.Rate == 1 && demo.RestoreAttempts == 2 && demo.UnpatchAttempts == 1,
                "Only the failed example restoration retries through the actual platform token.");
            demo.Close();
            Assert(demo.RestoreAttempts == 2 && demo.UnpatchAttempts == 1, "Completed example cleanup is idempotent.");
            var failedOwner = new Samples.OwnedCleanup.CleanupDemo(f.Service<IDtmOwnedResources>("OwnerClose"));
            f.Runtime.RemoveOwner("OwnerClose");
            Assert(!failedOwner.HookAttached, "Disposal detaches the native hook even if restoration fails.");
            var newOwner = new Samples.OwnedCleanup.CleanupDemo(f.Service<IDtmOwnedResources>("OwnerClose"));
            failedOwner.Close();
            Assert(newOwner.Rate == 3 && newOwner.HookAttached, "An old example handle cannot restore the replacement activation.");
            newOwner.Close(); newOwner.Close();
        }

        private static void PlatformCommandsParseDispatchAndIsolateOwners()
        {
            var f = new PlatformFixture();
            var a = f.Service<IDtmCommands>("Owner.A");
            var b = f.Service<IDtmCommands>("Owner.B");
            IReadOnlyList<string>? arguments = null;
            int calls = 0;
            using var registration = a.Register("echo", context =>
            {
                Assert(Thread.CurrentThread.ManagedThreadId == f.MainThread, "Commands must run on Runtime thread.");
                arguments = context.Arguments; calls++;
                Assert(context.WriteLine("ok"), "An active command accepts output.");
            }, alias: "say", description: "Echo arguments");
            AssertThrows(() => b.Register("other", _ => { }, alias: "SAY"), "Alias conflict must reject whole registration.");
            Assert(!b.GetHelp().Any(info => info.Name == "Owner.B/other"), "Rejected alias cannot leak its canonical registration.");
            var execution = a.Execute("say \"two words\" '' escaped\\ space");
            Assert(f.Runtime.PendingWorkCount == 1, "Execute must enqueue command work.");
            Assert(calls == 0, "Execute must not invoke inline before the Runtime drains work.");
            f.Runtime.BeginTick(1); f.Runtime.Drain();
            var result = execution.GetAwaiter().GetResult();
            Assert(result.Work.Status == DtmWorkStatus.Succeeded && result.OwnerId == "Owner.A" && result.Output.SequenceEqual(new[] { "ok" }) && arguments!.SequenceEqual(new[] { "two words", "", "escaped space" }), "Command parser/output/owner result must reflect the real dispatch.");
            Assert(a.Execute("missing").Result.Work.ErrorCode == "unknown-command" && a.Execute("say 'unterminated").Result.Work.ErrorCode == "invalid-command", "Malformed/unknown commands must return actionable results.");
            Assert(a.Execute("help").Result.Output.Any(line => line.Contains("Owner.A/echo")), "Help comes from actual registrations.");
            using var worldCommand = a.Register("world", _ => throw new Exception(), DtmWorkScope.CurrentWorld);
            Assert(a.Execute("Owner.A/world").Result.Work.ErrorCode == "scope-unavailable", "World command is rejected before queueing on title.");
            f.Ready();
            var old = a.Execute("Owner.A/world");
            f.Runtime.BeginWorldTransition();
            var cancelledResult = old.GetAwaiter().GetResult();
            Assert(cancelledResult.Work.Status == DtmWorkStatus.Cancelled && cancelledResult.Output.Count == 0,
                "Queued world command cannot execute or produce output after its captured epoch ends.");
            IDtmCommandContext? failedContext = null;
            using var boom = b.Register("boom", context =>
            {
                failedContext = context;
                context.WriteLine("before failure");
                throw new Exception("B failure");
            });
            var bad = b.Execute("Owner.B/boom"); var good = a.Execute("Owner.A/echo");
            f.Runtime.BeginTick(2); f.Runtime.Drain();
            var failedResult = bad.GetAwaiter().GetResult();
            Assert(failedResult.Work.Status == DtmWorkStatus.Failed && good.GetAwaiter().GetResult().Work.Status == DtmWorkStatus.Succeeded, "Command exception must isolate owners.");
            Assert(failedResult.Output.SequenceEqual(new[] { "before failure" }) && !failedContext!.WriteLine("after completion"),
                "A failed command preserves completed output and closes its context before its result is observed.");
            f.Runtime.RemoveOwner("Owner.A");
            Assert(!b.GetHelp().Any(info => info.OwnerId == "Owner.A") && a.Execute("Owner.B/boom").Result.Work.ErrorCode == "owner-closed", "Owner close clears commands and rejects held caller facade.");
        }

        private sealed class PlatformFixture
        {
            internal readonly int MainThread = Thread.CurrentThread.ManagedThreadId;
            internal double Now;
            internal readonly DiagnosticsService Diagnostics = new DiagnosticsService(new RuntimePaths(".", "."));
            internal readonly PlatformRuntimeServices Runtime;
            internal PlatformFixture() { Runtime = new PlatformRuntimeServices(() => Thread.CurrentThread.ManagedThreadId == MainThread, Diagnostics, () => Now); }
            internal T Service<T>(string owner) where T : class => (T)Runtime.Resolve(owner, typeof(T))!;
            internal void Ready() { Runtime.BeginSaveAttempt(); Runtime.ObserveAfterLoad(); Runtime.CompleteSaveAttempt(true); Runtime.ObserveWorldReady(); }
        }
        private sealed class PlatformDispose : IDisposable
        {
            private readonly Action action;
            internal PlatformDispose(Action action) { this.action = action; }
            public void Dispose() => action();
        }
    }
}
