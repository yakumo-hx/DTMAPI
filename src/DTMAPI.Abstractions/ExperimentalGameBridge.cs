
namespace DTMAPI.Abstractions
{
    /// <summary>
    /// On the DTMAPI Runtime/main thread, performs a read-only lookup from an item id to its current localized display name.
    /// Each call reads the current native title using the exact item id. Missing or unavailable items return false.
    /// This contract does not expose item DTOs,
    /// enumeration, mutation, hooks, formatting, or UI behavior.
    /// </summary>
    public interface IItemDisplayNameApi
    {
        bool TryGetDisplayName(string itemId, out string displayName);
    }
}
