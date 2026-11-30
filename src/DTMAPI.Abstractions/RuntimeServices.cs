using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace DTMAPI.Abstractions
{
    public enum DtmRuntimePhase { Starting, Title, LoadingSave, LoadingWorld, WorldReady, ReturningToTitle, ShuttingDown }

    public enum DtmWorkScope { ModOwner, CurrentSaveSession, CurrentWorld }

    public sealed class DtmRuntimeContextSnapshot
    {
        public DtmRuntimeContextSnapshot(Guid runtimeInstanceId, long revision, DtmRuntimePhase phase,
            long? saveSessionEpoch, long? worldEpoch)
        {
            if ((phase == DtmRuntimePhase.WorldReady) != worldEpoch.HasValue || (worldEpoch.HasValue && !saveSessionEpoch.HasValue))
                throw new ArgumentException("WorldReady requires a save and world epoch; other phases cannot expose a world epoch.");
            RuntimeInstanceId = runtimeInstanceId; Revision = revision; Phase = phase;
            SaveSessionEpoch = saveSessionEpoch; WorldEpoch = worldEpoch;
        }
        public Guid RuntimeInstanceId { get; }
        public long Revision { get; }
        public DtmRuntimePhase Phase { get; }
        public long? SaveSessionEpoch { get; }
        public long? WorldEpoch { get; }
        public bool IsWorldReady => Phase == DtmRuntimePhase.WorldReady;
    }

    public interface IDtmRuntimeContext
    {
        DtmRuntimeContextSnapshot Snapshot { get; }
        bool IsMainThread { get; }
        IDisposable Subscribe(Action<DtmRuntimeContextSnapshot> changed);
    }

    public enum DtmWorkStatus { Queued, Running, Succeeded, Failed, Cancelled, Rejected, Expired }

    public sealed class DtmWorkResult
    {
        public DtmWorkResult(DtmWorkStatus status, string errorCode = "", string message = "")
        { Status = status; ErrorCode = errorCode; Message = message; }
        public DtmWorkStatus Status { get; }
        public string ErrorCode { get; }
        public string Message { get; }
    }

    internal interface IDtmScheduledWork
    {
        DtmWorkStatus Status { get; }
        bool TryCancel();
        Task<DtmWorkResult> Completion { get; }
    }

    internal interface IDtmScheduler
    {
        IDtmScheduledWork Post(Action action, DtmWorkScope scope = DtmWorkScope.ModOwner,
            CancellationToken cancellationToken = default, TimeSpan? queueTimeout = null);
        IDtmScheduledWork NextTick(Action action, DtmWorkScope scope = DtmWorkScope.ModOwner,
            CancellationToken cancellationToken = default, TimeSpan? queueTimeout = null);
        IDtmScheduledWork Delay(Action action, TimeSpan delay, DtmWorkScope scope = DtmWorkScope.ModOwner,
            CancellationToken cancellationToken = default, TimeSpan? queueTimeout = null);
    }

    public enum DtmResourceStatus { Registered, DisposeQueued, Disposing, Disposed, Unregistered, Failed }

    public interface IDtmOwnedResource : IDisposable
    {
        DtmResourceStatus Status { get; }
        bool Unregister();
    }

    public interface IDtmOwnedResources
    {
        IDtmOwnedResource Register(IDisposable resource, DtmWorkScope scope = DtmWorkScope.ModOwner);
    }

    public sealed class DtmCommandInfo
    {
        public DtmCommandInfo(string name, string ownerId, string description, string parameters, DtmWorkScope scope)
        { Name = name; OwnerId = ownerId; Description = description; Parameters = parameters; Scope = scope; }
        public string Name { get; }
        public string OwnerId { get; }
        public string Description { get; }
        public string Parameters { get; }
        public DtmWorkScope Scope { get; }
    }

    public interface IDtmCommandContext
    {
        string RequestId { get; }
        string OwnerId { get; }
        IReadOnlyList<string> Arguments { get; }
        bool WriteLine(string text);
    }

    public sealed class DtmCommandResult
    {
        public DtmCommandResult(string requestId, string ownerId, DtmWorkResult work, IEnumerable<string> output)
        { RequestId = requestId; OwnerId = ownerId; Work = work; Output = new List<string>(output).AsReadOnly(); }
        public string RequestId { get; }
        public string OwnerId { get; }
        public DtmWorkResult Work { get; }
        public IReadOnlyList<string> Output { get; }
    }

    public interface IDtmCommands
    {
        IDisposable Register(string name, Action<IDtmCommandContext> handler, DtmWorkScope scope = DtmWorkScope.ModOwner,
            string description = "", string parameters = "", string? alias = null);
        IReadOnlyList<DtmCommandInfo> GetHelp();
        Task<DtmCommandResult> Execute(string commandLine, CancellationToken cancellationToken = default);
    }
}
