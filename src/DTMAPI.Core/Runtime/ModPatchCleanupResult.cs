using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DTMAPI.Core.Runtime
{
    internal readonly struct ModPatchCleanupResult
    {
        public ModPatchCleanupResult(int removedResources, string details)
            : this(removedResources, 0, 0, details)
        {
        }

        public ModPatchCleanupResult(int removedResources, int remainingResources, string details)
            : this(removedResources, remainingResources, 0, details)
        {
        }

        public ModPatchCleanupResult(int removedResources, int remainingResources, int failureCount, string details)
        {
            RemovedResources = Math.Max(0, removedResources);
            RemainingResources = Math.Max(0, remainingResources);
            FailureCount = Math.Max(0, failureCount);
            Details = details ?? string.Empty;
        }

        public int RemovedResources { get; }

        public int RemainingResources { get; }

        public int FailureCount { get; }

        public string Details { get; }

        public static ModPatchCleanupResult None(string details = "") => new ModPatchCleanupResult(0, details);
    }


}
