using System;
using System.Linq;
using UnityEngine;

namespace DTMAPI.DebugConsole
{
    internal enum AnimalState { Child, Adult, Ready }

    internal sealed class CatalogEntry
    {
        internal string Id = "", Name = "", Category = "", Tags = "";
        internal InventoryDebugSourceGroup? Source;
        internal AnimalState? State;
        internal Func<Sprite?>? Badge;
        internal Func<Sprite?> Icon = null!;
        internal Func<bool> Available = () => true;
        internal Func<int, string> Dispatch = null!;

        internal bool Matches(string source, string category, string search) =>
            (source.Length == 0 || (source == "__mods" ? Source?.IsModSource == true : Source?.Id == source)) &&
            (category.Length == 0 || (category == "__mods" ? Source?.IsModSource == true : Category == category)) &&
            (search.Length == 0 || new[] { Id, Name, Category, Tags, Source?.DisplayName, Source?.Id }
                .Any(text => text?.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0));
    }

}
