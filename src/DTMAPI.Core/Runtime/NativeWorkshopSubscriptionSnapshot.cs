using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace DTMAPI.Core.Runtime
{
    internal sealed class NativeWorkshopSubscription
    {
        public NativeWorkshopSubscription(
            ulong workshopId,
            string installPath,
            bool? nativeEnabled = null,
            int nativePriority = -1,
            string nativeOfficialId = "")
        {
            WorkshopId = workshopId;
            InstallPath = NormalizePath(installPath);
            NativeEnabled = nativeEnabled;
            NativePriority = nativePriority;
            NativeOfficialId = nativeOfficialId ?? string.Empty;
        }

        public ulong WorkshopId { get; }
        public string InstallPath { get; }
        public bool? NativeEnabled { get; }
        public int NativePriority { get; }
        public string NativeOfficialId { get; }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return string.Empty;
            try
            {
                return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return string.Empty;
            }
        }
    }

    internal sealed class NativeWorkshopSubscriptionSnapshot
    {
        private readonly Dictionary<ulong, NativeWorkshopSubscription> byId;

        private NativeWorkshopSubscriptionSnapshot(bool available, string source, string failure, DateTimeOffset capturedAtUtc, IEnumerable<NativeWorkshopSubscription> subscriptions)
        {
            Available = available;
            Source = source ?? string.Empty;
            Failure = failure ?? string.Empty;
            CapturedAtUtc = capturedAtUtc;
            byId = (subscriptions ?? Array.Empty<NativeWorkshopSubscription>())
                .Where(row => row.WorkshopId != 0)
                .GroupBy(row => row.WorkshopId)
                .ToDictionary(group => group.Key, group => group.First());
        }

        public bool Available { get; }
        public string Source { get; }
        public string Failure { get; }
        public DateTimeOffset CapturedAtUtc { get; }
        public IReadOnlyList<NativeWorkshopSubscription> Subscriptions => byId.Values.OrderBy(row => row.WorkshopId).ToArray();
        public int Count => byId.Count;

        public bool TryGet(ulong workshopId, out NativeWorkshopSubscription subscription) => byId.TryGetValue(workshopId, out subscription);

        public static NativeWorkshopSubscriptionSnapshot Unavailable(string failure) =>
            new NativeWorkshopSubscriptionSnapshot(false, "DolocTown.Config.ModManager.GetSubscribedMods", failure, DateTimeOffset.UtcNow, Array.Empty<NativeWorkshopSubscription>());

        public static NativeWorkshopSubscriptionSnapshot Captured(string source, string failure, IEnumerable<NativeWorkshopSubscription> subscriptions) =>
            new NativeWorkshopSubscriptionSnapshot(true, source, failure, DateTimeOffset.UtcNow, subscriptions);

    }

}
