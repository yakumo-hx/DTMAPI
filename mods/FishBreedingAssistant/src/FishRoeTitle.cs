using System;
using global::DTMAPI.Abstractions;

namespace Yuuka.DTMAPI.FishBreedingAssistant
{
    internal static class FishRoeTitle
    {
        internal static string WithFishName(string title, string fishId, IItemDisplayNameApi names)
        {
            if (string.IsNullOrWhiteSpace(fishId) || !names.TryGetDisplayName(fishId, out string fishName)
                || string.IsNullOrWhiteSpace(fishName))
                return title;
            string suffix = " (" + fishName + ")";
            return title.EndsWith(suffix, StringComparison.Ordinal) ? title : title + suffix;
        }
    }
}
