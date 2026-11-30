using System;
using System.Collections.Generic;
using DTMAPI.Abstractions.Internal;

namespace DTMAPI.Core.Runtime
{
    // Fixed Runtime composition supplies modules and contexts. Domain methods are
    // never discovered by reflection; only the component factory is a load boundary.
    internal sealed class RuntimeModuleHost
    {
        private readonly Dictionary<string, IRuntimeModule> modules = new Dictionary<string, IRuntimeModule>(StringComparer.OrdinalIgnoreCase);
        internal void Register(IRuntimeModule module, IRuntimeModuleContext context)
        {
            modules.Add(context.ProviderId, module);
            try { module.Register(context); }
            catch
            {
                // Retain a partially initialized module until its own cleanup succeeds.
                module.BeginClose();
                throw;
            }
        }
        internal void RemoveOwner(string provider)
        {
            if (!modules.TryGetValue(provider, out var module)) return;
            modules.Remove(provider);
            module.BeginClose();
            var result = module.TryClose();
            if (!result.Released) throw new InvalidOperationException(result.Diagnostic);
        }

    }
}
