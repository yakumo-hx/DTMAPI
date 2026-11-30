using System.Collections.Generic;
using System.Reflection;

namespace DTMAPI.Core.Runtime
{
    internal interface IModPatchCleanup
    {
        ModPatchCleanupResult RemovePatches(
            IReadOnlyCollection<Assembly> exclusive,
            IReadOnlyCollection<Assembly> shared,
            string ownerHint);
    }
}
