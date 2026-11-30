using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using DTMAPI.Abstractions;
using DTMAPI.Core.Diagnostics;

namespace DTMAPI.Core.Services
{
    // One Runtime-owned executor. Facades retain their activation, never just an owner name.
    internal sealed partial class PlatformRuntimeServices
    {
        internal Action<string, Action>? TrackEntryRegistration { get; set; }

        private readonly Func<bool> isMainThread;
        private readonly Func<double> clock;
        private readonly DiagnosticsService diagnostics;
        private readonly Dictionary<string, Owner> owners = new Dictionary<string, Owner>(StringComparer.OrdinalIgnoreCase);
        private DtmRuntimeContextSnapshot snapshot = new DtmRuntimeContextSnapshot(Guid.NewGuid(), 0, DtmRuntimePhase.Starting, null, null);
        private long saveSequence, worldSequence, resourceSequence;
        private bool nativeSaveSucceeded;
        private bool afterLoadObserved;

        internal PlatformRuntimeServices(Func<bool> isMainThread, DiagnosticsService diagnostics, Func<double>? clock = null)
        {
            this.isMainThread = isMainThread;
            this.diagnostics = diagnostics;
            this.clock = clock ?? (() => Stopwatch.GetTimestamp() * 1000d / Stopwatch.Frequency);
        }

        private void RequireMainThread()
        { if (!isMainThread()) throw new InvalidOperationException("This operation requires the Runtime thread."); }

        internal object? Resolve(string ownerId, Type contract)
        {
            if (contract != typeof(IDtmRuntimeContext) &&
                contract != typeof(IDtmOwnedResources) && contract != typeof(IDtmCommands)) return null;
            return GetOwner(ownerId);
        }

        internal IDtmScheduler GetScheduler(string ownerId) => GetOwner(ownerId);

        private Owner GetOwner(string ownerId)
        {
            if (snapshot.Phase == DtmRuntimePhase.ShuttingDown) throw new ObjectDisposedException(nameof(PlatformRuntimeServices));
            if (!owners.TryGetValue(ownerId, out Owner owner)) owners.Add(ownerId, owner = new Owner(this, ownerId));
            owner.RequireActive();
            return owner;
        }

        internal DtmRuntimeContextSnapshot Snapshot => Volatile.Read(ref snapshot);
        internal long BeginSaveAttempt()
        {
            long epoch = ++saveSequence;
            nativeSaveSucceeded = afterLoadObserved = false;
            Publish(DtmRuntimePhase.LoadingSave, epoch, null);
            return epoch;
        }

        internal void ObserveAfterLoad()
        {
            if (!snapshot.SaveSessionEpoch.HasValue || snapshot.Phase == DtmRuntimePhase.ShuttingDown) return;
            afterLoadObserved = true;
            Publish(DtmRuntimePhase.LoadingWorld, Snapshot.SaveSessionEpoch, null);
        }

        internal void CompleteSaveAttempt(bool succeeded)
        {
            nativeSaveSucceeded = succeeded && snapshot.SaveSessionEpoch.HasValue;
            if (!succeeded)
            {
                afterLoadObserved = false;
                // A native false can leave partial loaded data. Do not publish Title or keep a save scope.
                Publish(DtmRuntimePhase.LoadingSave, null, null);
            }
        }

        internal void BeginWorldTransition()
        {
            if (Snapshot.SaveSessionEpoch.HasValue) Publish(DtmRuntimePhase.LoadingWorld, Snapshot.SaveSessionEpoch, null);
        }

        internal void ObserveWorldReady()
        {
            if (!nativeSaveSucceeded || !afterLoadObserved || snapshot.Phase != DtmRuntimePhase.LoadingWorld) return;
            long? save = snapshot.SaveSessionEpoch;
            if (save.HasValue) Publish(DtmRuntimePhase.WorldReady, save, ++worldSequence);
        }

        internal void ReturnToTitle(bool completed)
        {
            nativeSaveSucceeded = afterLoadObserved = false;
            Publish(completed ? DtmRuntimePhase.Title : DtmRuntimePhase.ReturningToTitle, null, null);
        }

        internal void Shutdown()
        {
            Publish(DtmRuntimePhase.ShuttingDown, null, null);
        }

        private void Publish(DtmRuntimePhase phase, long? save, long? world)
        {
            if (snapshot.Phase == DtmRuntimePhase.ShuttingDown ||
                (snapshot.Phase == phase && snapshot.SaveSessionEpoch == save && snapshot.WorldEpoch == world)) return;
            var next = new DtmRuntimeContextSnapshot(snapshot.RuntimeInstanceId, snapshot.Revision + 1, phase, save, world);
            UpdateSchedulerContext(next);
            Resource[] cleanup = owners.Values.SelectMany(o => o.Resources)
                .Where(r => r.Scope != DtmWorkScope.ModOwner && !IsScopeValid(r.Scope, r.Save, r.World))
                .OrderByDescending(r => r.Sequence).ToArray();
            foreach (Resource resource in cleanup) resource.RequestDispose();
            Subscription[] listeners = owners.Values.SelectMany(o => o.Subscriptions).ToArray();
            foreach (Resource resource in cleanup) DisposeResource(resource);
            foreach (Subscription listener in listeners)
            {
                if (snapshot.Revision != next.Revision) break; // A handler may cause a newer native transition.
                Action<DtmRuntimeContextSnapshot>? callback = listener.Owner.Active ? listener.Callback : null;
                if (callback == null) continue;
                try { callback(next); } catch (Exception ex) { ReportCallback(listener.Owner, "游戏状态变更", callback, ex); }
            }
        }

        private bool IsScopeValid(DtmWorkScope scope, long? save, long? world)
        {
            if (snapshot.Phase == DtmRuntimePhase.ShuttingDown) return false;
            switch (scope)
            {
                case DtmWorkScope.ModOwner: return true;
                case DtmWorkScope.CurrentSaveSession: return save.HasValue && save == snapshot.SaveSessionEpoch;
                case DtmWorkScope.CurrentWorld: return save.HasValue && save == snapshot.SaveSessionEpoch && world.HasValue && world == snapshot.WorldEpoch && snapshot.IsWorldReady;
                default: return false;
            }
        }

        private static void ValidateScope(DtmWorkScope scope)
        { if (scope < DtmWorkScope.ModOwner || scope > DtmWorkScope.CurrentWorld) throw new ArgumentOutOfRangeException(nameof(scope)); }

        private void ReportCallback(Owner owner, string operation, Delegate callback, Exception error)
        {
            string message = operation + " 回调失败：" + callback.Method.DeclaringType?.FullName + "." + callback.Method.Name;
            diagnostics.RecordErrorOnce(owner.Id, message, error.ToString());
        }

        internal void RemoveOwner(string ownerId)
        {
            if (!owners.TryGetValue(ownerId, out Owner owner)) return;
            owners.Remove(ownerId);
            CloseSchedulerOwner(owner);
            foreach (Subscription subscription in owner.Subscriptions) subscription.Callback = null;
            owner.Subscriptions.Clear();
            foreach (Command command in owner.Commands.ToArray()) RemoveCommand(command);
            Resource[] resources = owner.Resources.OrderByDescending(r => r.Sequence).ToArray();
            foreach (Resource resource in resources.Where(r => r.State == DtmResourceStatus.Registered)) resource.RequestDispose();
            foreach (Resource resource in resources) DisposeResource(resource);
        }

        private sealed partial class Owner : IDtmRuntimeContext, IDtmScheduler, IDtmOwnedResources, IDtmCommands
        {
            internal readonly PlatformRuntimeServices Runtime;
            internal readonly string Id;
            internal volatile bool Active = true;
            internal readonly LinkedList<Work> Works = new LinkedList<Work>();
            internal readonly List<Resource> Resources = new List<Resource>();
            internal readonly List<Subscription> Subscriptions = new List<Subscription>();
            internal readonly List<Command> Commands = new List<Command>();
            internal Owner(PlatformRuntimeServices runtime, string id) { Runtime = runtime; Id = id; }
            internal void RequireActive() { if (!Active) throw new ObjectDisposedException("Mod owner " + Id); }
            public DtmRuntimeContextSnapshot Snapshot { get { RequireActive(); return Runtime.Snapshot; } }
            public bool IsMainThread => Runtime.isMainThread();
            public IDisposable Subscribe(Action<DtmRuntimeContextSnapshot> changed)
            {
                if (changed == null) throw new ArgumentNullException(nameof(changed));
                Runtime.RequireMainThread();
                RequireActive();
                if (Runtime.snapshot.Phase == DtmRuntimePhase.ShuttingDown) throw new ObjectDisposedException(nameof(PlatformRuntimeServices));
                var result = new Subscription(this, changed);
                Subscriptions.Add(result);
                Runtime.TrackEntryRegistration?.Invoke(Id, result.Dispose);
                return result;
            }
            public IDtmOwnedResource Register(IDisposable resource, DtmWorkScope scope = DtmWorkScope.ModOwner)
            {
                if (resource == null) throw new ArgumentNullException(nameof(resource));
                ValidateScope(scope);
                Runtime.RequireMainThread();
                RequireActive();
                if (!Runtime.IsScopeValid(scope, Runtime.snapshot.SaveSessionEpoch, Runtime.snapshot.WorldEpoch)) throw new InvalidOperationException("Resource scope is unavailable.");
                var result = new Resource(this, resource, scope, ++Runtime.resourceSequence);
                Resources.Add(result);
                Runtime.TrackEntryRegistration?.Invoke(Id, result.Dispose);
                return result;
            }
        }

        private sealed class Subscription : IDisposable
        {
            internal readonly Owner Owner;
            internal Action<DtmRuntimeContextSnapshot>? Callback;
            internal Subscription(Owner owner, Action<DtmRuntimeContextSnapshot> callback) { Owner = owner; Callback = callback; }
            public void Dispose() { Callback = null; Owner.Subscriptions.Remove(this); }
        }

        private sealed class Resource : IDtmOwnedResource
        {
            internal readonly Owner Owner;
            internal readonly long Sequence;
            internal readonly DtmWorkScope Scope;
            internal readonly long? Save, World;
            internal IDisposable? Value;
            internal DtmResourceStatus State;
            internal Resource(Owner owner, IDisposable value, DtmWorkScope scope, long sequence)
            {
                Owner = owner; Value = value; Scope = scope; Sequence = sequence;
                Save = owner.Runtime.snapshot.SaveSessionEpoch; World = owner.Runtime.snapshot.WorldEpoch;
            }
            public DtmResourceStatus Status => State;
            internal void RequestDispose()
            {
                if (State == DtmResourceStatus.Registered || State == DtmResourceStatus.Failed) State = DtmResourceStatus.DisposeQueued;
            }
            public bool Unregister()
            {
                if (State != DtmResourceStatus.Registered) return false;
                State = DtmResourceStatus.Unregistered; Value = null; Owner.Resources.Remove(this); return true;
            }
            public void Dispose()
            {
                RequestDispose();
                Owner.Runtime.DisposeResource(this);
            }
        }

        private void DisposeResource(Resource resource)
        {
            if (resource.State != DtmResourceStatus.DisposeQueued) return;
            resource.State = DtmResourceStatus.Disposing;
            IDisposable? value = resource.Value;
            try
            {
                value?.Dispose();
                resource.State = DtmResourceStatus.Disposed; resource.Value = null; resource.Owner.Resources.Remove(resource);
            }
            catch (Exception ex)
            {
                resource.State = DtmResourceStatus.Failed;
                diagnostics.RecordError(resource.Owner.Id, "释放 Mod 注册的资源失败。", ex.ToString());
            }
        }
    }
}
