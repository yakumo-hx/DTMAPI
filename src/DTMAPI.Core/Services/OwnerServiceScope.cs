using System;
using System.Collections.Generic;
using System.Linq;
using DTMAPI.Abstractions;
using DTMAPI.Core.Runtime;

namespace DTMAPI.Core.Services
{
    // Internal factory seam: production uses only the fixed platform catalog below.
    // This is never exposed through the public Mod registry or author helper.
    internal sealed class OwnerServiceScope
    {
        private readonly Action ensureOwnerActive;
        private readonly Action ensureRuntimeThread;
        private readonly Func<Type, Action, object?> resolve;
        private readonly Dictionary<Type, object> instances = new Dictionary<Type, object>();
        private readonly HashSet<Type> constructing = new HashSet<Type>();
        private bool closed;

        internal OwnerServiceScope(Action ensureOwnerActive, Action ensureRuntimeThread,
            Func<Type, Action, object?> resolve)
        {
            this.ensureOwnerActive = ensureOwnerActive;
            this.ensureRuntimeThread = ensureRuntimeThread;
            this.resolve = resolve;
        }

        internal void EnsureActive()
        {
            ensureRuntimeThread();
            if (closed) throw new ObjectDisposedException(nameof(OwnerServiceScope), "The Mod owner service scope is closed.");
            ensureOwnerActive();
        }

        internal TService? GetService<TService>() where TService : class
        {
            EnsureActive();
            Type contract = typeof(TService);
            if (instances.TryGetValue(contract, out object value)) return (TService)value;
            if (!constructing.Add(contract)) throw new InvalidOperationException("Recursive platform service construction: " + contract.FullName);
            try
            {
                object? created = resolve(contract, EnsureActive);
                if (created == null) { EnsureActive(); return null; }
                if (closed)
                {
                    (created as IDisposable)?.Dispose();
                    throw new ObjectDisposedException(nameof(OwnerServiceScope));
                }
                instances.Add(contract, created);
                if (!(created is TService)) throw new InvalidOperationException("Platform service factory returned the wrong contract: " + contract.FullName);
                EnsureActive();
                return (TService)created;
            }
            finally { constructing.Remove(contract); }
        }

        internal void Close()
        {
            ensureRuntimeThread();
            if (closed) return;
            closed = true;
            foreach (object service in instances.Values.Reverse())
                (service as IDisposable)?.Dispose();
            instances.Clear();
        }

    }

    internal sealed class OwnerServiceManager
    {
        private readonly PlatformRuntimeServices? platform;
        internal OwnerServiceManager(PlatformRuntimeServices? platform = null)
        { this.platform = platform; }
        private readonly Dictionary<string, OwnerServiceScope> scopes = new Dictionary<string, OwnerServiceScope>(StringComparer.OrdinalIgnoreCase);

        internal OwnerServiceScope Create(string owner, Action ensureOwnerActive, Action ensureRuntimeThread,
            Action? ensureReflectionOwnerAlive = null)
        {
            ensureRuntimeThread();
            ensureOwnerActive();
            if (scopes.ContainsKey(owner)) throw new InvalidOperationException("An optional service scope already exists for " + owner + ".");
            var scope = new OwnerServiceScope(ensureOwnerActive, ensureRuntimeThread,
                (contract, guard) => contract == typeof(IReflectionHelper) && ensureReflectionOwnerAlive != null
                    ? new Reflection.OwnerReflectionService(ensureReflectionOwnerAlive)
                    : platform?.Resolve(owner, contract));
            scopes.Add(owner, scope);
            return scope;
        }

        internal void RemoveOwner(string ownerId)
        {
            if (!scopes.TryGetValue(ownerId, out var scope)) return;
            scopes.Remove(ownerId);
            scope.Close();
        }

    }
}

