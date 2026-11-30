using System;
using System.Collections.Generic;
using System.Linq;

namespace DTMAPI.Core.Runtime
{
    internal enum ModOwnerLifecycleState
    {
        Entering,
        Active,
        InactiveRestartRequired,
    }

    internal sealed class ModOwnerLifecycleCoordinator
    {
        private readonly Dictionary<string, ModOwnerLifecycleState> states =
            new Dictionary<string, ModOwnerLifecycleState>(StringComparer.OrdinalIgnoreCase);

        public ModOwnerLifecycleState BeginEntry(string ownerId)
        {
            if (states.TryGetValue(ownerId, out ModOwnerLifecycleState existing))
                throw new InvalidOperationException("Mod owner '" + ownerId + "' can't enter again in this process (state=" + existing + "). Restart is required.");

            states.Add(ownerId, ModOwnerLifecycleState.Entering);
            return ModOwnerLifecycleState.Entering;
        }

        public void Activate(string ownerId)
        {
            RequireState(ownerId, ModOwnerLifecycleState.Entering);
            states[ownerId] = ModOwnerLifecycleState.Active;
        }

        public void EnsureRegistrationAllowed(string ownerId)
        {
            if (!states.TryGetValue(ownerId, out ModOwnerLifecycleState state) ||
                (state != ModOwnerLifecycleState.Entering && state != ModOwnerLifecycleState.Active))
            {
                throw new InvalidOperationException(
                    "Mod owner '" + ownerId + "' is inactive; registrations require an Entering or Active owner. Restart the game before enabling it again.");
            }
        }

        public bool RequiresRestart(string ownerId)
        {
            return states.TryGetValue(ownerId, out ModOwnerLifecycleState state) && state == ModOwnerLifecycleState.InactiveRestartRequired;
        }

        public void RequireColdStart(string ownerId)
        {
            states[ownerId] = ModOwnerLifecycleState.InactiveRestartRequired;
        }

        public bool TryGetState(string ownerId, out ModOwnerLifecycleState state)
        {
            return states.TryGetValue(ownerId, out state);
        }

        public IReadOnlyCollection<string> GetRestartRequiredOwners()
        {
            return states
                .Where(pair => pair.Value == ModOwnerLifecycleState.InactiveRestartRequired)
                .Select(pair => pair.Key)
                .ToArray();
        }

        private void RequireState(string ownerId, ModOwnerLifecycleState required)
        {
            if (!states.TryGetValue(ownerId, out ModOwnerLifecycleState state) || state != required)
                throw new InvalidOperationException("Mod owner '" + ownerId + "' must be " + required + " (current=" + (states.ContainsKey(ownerId) ? state.ToString() : "Unknown") + ").");
        }
    }
}
