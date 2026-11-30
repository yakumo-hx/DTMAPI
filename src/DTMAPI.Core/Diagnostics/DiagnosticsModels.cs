using System;

namespace DTMAPI.Core.Diagnostics
{
    public sealed class DtmErrorInfo
    {
        public DtmErrorInfo(string owner, string message, string details)
        {
            Time = DateTimeOffset.Now;
            Owner = owner;
            Message = message;
            Details = details;
        }

        public DateTimeOffset Time { get; }
        public string Owner { get; }
        public string Message { get; }
        public string Details { get; }
    }

}
