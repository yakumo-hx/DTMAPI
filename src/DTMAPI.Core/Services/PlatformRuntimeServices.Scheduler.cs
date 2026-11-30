using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTMAPI.Abstractions;

namespace DTMAPI.Core.Services
{
    internal sealed partial class PlatformRuntimeServices
    {
        private ulong tick;
        private int queuedCount;
        private string lastStartedOwner = string.Empty;
        private ulong lastDrainedTick;
        private bool hasDrained;
        private bool draining;
        internal int PendingWorkCount => queuedCount;

        private void UpdateSchedulerContext(DtmRuntimeContextSnapshot next)
        {
            Volatile.Write(ref snapshot, next);
            foreach (Owner owner in owners.Values)
                foreach (Work work in owner.Works.ToArray())
                    if (!IsScopeValid(work.Scope, work.Save, work.World))
                        Finish(work, DtmWorkStatus.Cancelled, "scope-expired", "Execution scope ended before work started.");
        }

        private int CloseSchedulerOwner(Owner owner)
        {
            owner.Active = false;
            int removed = owner.Works.Count;
            foreach (Work work in owner.Works.ToArray())
                Finish(work, DtmWorkStatus.Cancelled, "owner-closed", "Mod owner closed before work started.");
            return removed;
        }

        // Called at the start of Core Update, before request/queue callbacks can submit NextTick.
        internal void BeginTick(ulong currentTick)
        {
            if (currentTick < tick) throw new InvalidOperationException("Runtime scheduler ticks cannot move backward.");
            tick = currentTick;
        }

        internal void Drain()
        {
            if (draining || (hasDrained && lastDrainedTick == tick)) return;
            hasDrained = true; lastDrainedTick = tick;
            if (queuedCount == 0) return;

            // Snapshot each owner's FIFO once. Callbacks can cancel work or enqueue for the next frame.
            Owner[] active = owners.Values.Where(owner => owner.Works.Count != 0).ToArray();
            int previous = Array.FindIndex(active, owner => owner.Id == lastStartedOwner);
            var turns = new Queue<Queue<Work>>();
            for (int offset = 1; offset <= active.Length; offset++)
                turns.Enqueue(new Queue<Work>(active[(previous + offset) % active.Length].Works));

            draining = true;
            try
            {
                while (turns.Count != 0)
                {
                    Queue<Work> pending = turns.Dequeue();
                    while (pending.Count != 0)
                    {
                        Work work = pending.Dequeue();
                        if (work.State != DtmWorkStatus.Queued) continue;
                        double now = clock();
                        if (work.Token.IsCancellationRequested)
                            Finish(work, DtmWorkStatus.Cancelled, "cancelled", "Cancellation requested before execution began.");
                        else if (work.Deadline.HasValue && now >= work.Deadline.Value)
                            Finish(work, DtmWorkStatus.Expired, "queue-expired", "Queue deadline elapsed before work started.");
                        else if (work.Due <= now && work.EarliestTick <= tick)
                        {
                            Run(work);
                            break;
                        }
                    }
                    if (pending.Count != 0) turns.Enqueue(pending);
                }
            }
            finally
            {
                draining = false;
            }
        }

        private void Run(Work work)
        {
            Owner owner = work.Owner!;
            owner.Works.Remove(work.Node!);
            queuedCount--;
            work.State = DtmWorkStatus.Running;
            lastStartedOwner = owner.Id;
            try
            {
                work.Callback!();
            }
            catch (Exception ex)
            {
                ReportCallback(owner, "计划", work.Callback!, ex);
                Finish(work, DtmWorkStatus.Failed, "callback-failed", ex.GetType().Name + ": " + ex.Message);
                return;
            }
            Finish(work, DtmWorkStatus.Succeeded, "", "");
        }

        private IDtmScheduledWork Enqueue(Owner owner, Action action, DtmWorkScope scope, CancellationToken token,
            TimeSpan delay, bool nextTick, TimeSpan? queueTimeout)
        {
            RequireMainThread();
            ValidateScope(scope);
            if (delay < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(delay));
            if (queueTimeout < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(queueTimeout));
            string rejection = !owner.Active || snapshot.Phase == DtmRuntimePhase.ShuttingDown ? "owner-closed" :
                !IsScopeValid(scope, snapshot.SaveSessionEpoch, snapshot.WorldEpoch) ? "scope-unavailable" : "";
            if (rejection.Length != 0) return Work.Terminal(DtmWorkStatus.Rejected, rejection, "Work was not queued: " + rejection + ".");
            if (token.IsCancellationRequested) return Work.Terminal(DtmWorkStatus.Cancelled, "cancelled", "Cancellation requested before submission.");
            double now = clock();
            var work = new Work(this, owner, action, scope, snapshot.SaveSessionEpoch, snapshot.WorldEpoch,
                now + delay.TotalMilliseconds, nextTick ? checked(tick + 1) : tick,
                queueTimeout.HasValue ? now + queueTimeout.Value.TotalMilliseconds : (double?)null);
            work.Token = token;
            work.Node = owner.Works.AddLast(work);
            queuedCount++;
            return work;
        }

        private bool Cancel(Work work)
        {
            RequireMainThread();
            bool cancelled = work.State == DtmWorkStatus.Queued;
            if (cancelled) Finish(work, DtmWorkStatus.Cancelled, "cancelled", "Cancelled before execution began.");
            return cancelled;
        }

        private void Finish(Work work, DtmWorkStatus status, string code, string message)
        {
            if (work.State != DtmWorkStatus.Queued && work.State != DtmWorkStatus.Running) return;
            if (work.State == DtmWorkStatus.Queued) { work.Owner!.Works.Remove(work.Node!); queuedCount--; }
            work.Node = null;
            work.State = status;
            work.Token = default;
            work.Callback = null;
            work.Owner = null;
            work.Runtime = null;
            work.Source.TrySetResult(new DtmWorkResult(status, code, message));
        }


        private sealed class Work : IDtmScheduledWork
        {
            internal PlatformRuntimeServices? Runtime;
            internal Owner? Owner;
            internal Action? Callback;
            internal readonly DtmWorkScope Scope;
            internal readonly long? Save, World;
            internal readonly double Due;
            internal readonly double? Deadline;
            internal readonly ulong EarliestTick;
            internal CancellationToken Token;
            internal LinkedListNode<Work>? Node;
            internal readonly TaskCompletionSource<DtmWorkResult> Source = new TaskCompletionSource<DtmWorkResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal DtmWorkStatus State;
            public DtmWorkStatus Status => State;
            public Task<DtmWorkResult> Completion => Source.Task;
            public bool TryCancel() => Runtime?.Cancel(this) ?? false;
            private Work() { }
            internal Work(PlatformRuntimeServices runtime, Owner owner, Action callback, DtmWorkScope scope,
                long? save, long? world, double due, ulong earliestTick, double? deadline)
            {
                Runtime = runtime; Owner = owner; Callback = callback; Scope = scope; Save = save; World = world;
                Due = due; EarliestTick = earliestTick; Deadline = deadline;
            }
            internal static Work Terminal(DtmWorkStatus status, string code, string message)
            {
                var work = new Work { State = status };
                work.Source.SetResult(new DtmWorkResult(status, code, message));
                return work;
            }
        }

        private sealed partial class Owner
        {
            public IDtmScheduledWork Post(Action action, DtmWorkScope scope = DtmWorkScope.ModOwner, CancellationToken cancellationToken = default, TimeSpan? queueTimeout = null)
                => Runtime.Enqueue(this, action, scope, cancellationToken, TimeSpan.Zero, false, queueTimeout);
            public IDtmScheduledWork NextTick(Action action, DtmWorkScope scope = DtmWorkScope.ModOwner, CancellationToken cancellationToken = default, TimeSpan? queueTimeout = null)
                => Runtime.Enqueue(this, action, scope, cancellationToken, TimeSpan.Zero, true, queueTimeout);
            public IDtmScheduledWork Delay(Action action, TimeSpan delay, DtmWorkScope scope = DtmWorkScope.ModOwner, CancellationToken cancellationToken = default, TimeSpan? queueTimeout = null)
                => Runtime.Enqueue(this, action, scope, cancellationToken, delay, false, queueTimeout);
        }
    }
}
