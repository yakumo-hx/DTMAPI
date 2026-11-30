using System;

namespace DTMAPI.Abstractions
{
    /// <summary>Optional capability of an owner-bound <see cref="IUiHelper"/>. Runtime thread only.</summary>
    public interface IUiModalSessions
    {
        /// <summary>Acquires a modal or returns the same live session for this owner/menu.</summary>
        DtmModalOpenResult OpenModal(string menuId);
    }

    public enum DtmModalOpenStatus
    {
        Opened,
        AlreadyOpen,
        Busy
    }

    public sealed class DtmModalOpenResult
    {
        public DtmModalOpenResult(DtmModalOpenStatus status, IUiModalSession? session)
        {
            if ((status == DtmModalOpenStatus.Opened || status == DtmModalOpenStatus.AlreadyOpen) != (session != null))
                throw new ArgumentException("Only an acquired modal result can carry a session.", nameof(session));
            Status = status;
            Session = session;
        }

        public DtmModalOpenStatus Status { get; }
        public IUiModalSession? Session { get; }
    }

    public interface IUiModalSession : IDisposable
    {
        string OwnerId { get; }
        string MenuId { get; }
        long Sequence { get; }
        /// <summary>Checks the exact session on the runtime thread. Remains safe after owner deactivation.</summary>
        bool IsOpen { get; }
        /// <summary>Releases this exact session. Returns false when stale; never closes a successor.</summary>
        bool Close();
    }
}
