using System;
using System.Collections.Generic;
using System.Linq;
using DTMAPI.Abstractions;
using DTMAPI.Core.Diagnostics;

namespace DTMAPI.Core.Services
{
    internal sealed class EventManager
    {
        private readonly DiagnosticsService diagnostics;
        private readonly Action<string, Action>? trackRegistration;

        private readonly EventSlot<GameLaunchedEventArgs> gameLaunched;
        private readonly EventSlot<UpdateTickedEventArgs> updateTicked;
        private readonly EventSlot<OneSecondUpdateTickedEventArgs> oneSecondUpdateTicked;
        private readonly EventSlot<ReturnedToTitleEventArgs> returnedToTitle;
        private readonly EventSlot<KeybindPressedEventArgs> keybindPressed;
        private readonly EventSlot<SaveLoadedEventArgs> saveLoaded;
        private readonly EventSlot<SaveSavingEventArgs> saveSaving;
        private readonly EventSlot<SaveSavedEventArgs> saveSaved;
        private readonly EventSlot<WorkshopModListChangedEventArgs> workshopModListChanged;

        public EventManager(DiagnosticsService diagnostics, Action<string, Action>? trackRegistration = null)
        {
            this.diagnostics = diagnostics;
            this.trackRegistration = trackRegistration;
            gameLaunched = CreateSlot<GameLaunchedEventArgs>("GameLoop.GameLaunched");
            updateTicked = CreateSlot<UpdateTickedEventArgs>("GameLoop.UpdateTicked");
            oneSecondUpdateTicked = CreateSlot<OneSecondUpdateTickedEventArgs>("GameLoop.OneSecondUpdateTicked");
            returnedToTitle = CreateSlot<ReturnedToTitleEventArgs>("GameLoop.ReturnedToTitle");
            keybindPressed = CreateSlot<KeybindPressedEventArgs>("Input.KeybindPressed");
            saveLoaded = CreateSlot<SaveLoadedEventArgs>("Save.SaveLoaded");
            saveSaving = CreateSlot<SaveSavingEventArgs>("Save.SaveSaving");
            saveSaved = CreateSlot<SaveSavedEventArgs>("Save.SaveSaved");
            workshopModListChanged = CreateSlot<WorkshopModListChangedEventArgs>("Workshop.ModListChanged");
        }

        public IEventsHelper CreateOwnerBoundProxy(string owner, Action ensureOwnerActive) => new EventsProxy(this, owner, ensureOwnerActive);

        private EventSlot<TArgs> CreateSlot<TArgs>(string eventName) where TArgs : EventArgs =>
            new EventSlot<TArgs>(diagnostics, eventName, trackRegistration);

        public int RemoveOwner(string owner)
        {
            int removed = 0;
            removed += gameLaunched.RemoveOwner(owner);
            removed += updateTicked.RemoveOwner(owner);
            removed += oneSecondUpdateTicked.RemoveOwner(owner);
            removed += returnedToTitle.RemoveOwner(owner);
            removed += keybindPressed.RemoveOwner(owner);
            removed += saveLoaded.RemoveOwner(owner);
            removed += saveSaving.RemoveOwner(owner);
            removed += saveSaved.RemoveOwner(owner);
            removed += workshopModListChanged.RemoveOwner(owner);
            return removed;
        }

        public int CountOwnerResources(string owner) =>
            gameLaunched.CountOwnerResources(owner) +
            updateTicked.CountOwnerResources(owner) +
            oneSecondUpdateTicked.CountOwnerResources(owner) +
            returnedToTitle.CountOwnerResources(owner) +
            keybindPressed.CountOwnerResources(owner) +
            saveLoaded.CountOwnerResources(owner) +
            saveSaving.CountOwnerResources(owner) +
            saveSaved.CountOwnerResources(owner) +
            workshopModListChanged.CountOwnerResources(owner);

        public void DispatchGameLaunched()
        {
            if (gameLaunched.HasHandlers)
                gameLaunched.Dispatch(this, new GameLaunchedEventArgs());
        }

        internal void DispatchGameLaunched(string ownerId) =>
            gameLaunched.DispatchOwner(this, new GameLaunchedEventArgs(), ownerId);

        public void DispatchUpdateTicked(ulong tick)
        {
            if (updateTicked.HasHandlers)
                updateTicked.Dispatch(this, new UpdateTickedEventArgs(tick));
        }

        public void DispatchOneSecondUpdateTicked(uint second)
        {
            if (oneSecondUpdateTicked.HasHandlers)
                oneSecondUpdateTicked.Dispatch(this, new OneSecondUpdateTickedEventArgs(second));
        }

        public void DispatchReturnedToTitle()
        {
            if (returnedToTitle.HasHandlers)
                returnedToTitle.Dispatch(this, new ReturnedToTitleEventArgs());
        }

        internal void DispatchKeybindPressed(InputKeybindDispatch keybind, string targetOwner)
        {
            if (!keybindPressed.HasHandlers)
                return;
            var args = new KeybindPressedEventArgs(keybind.OwnerId, keybind.KeybindId, keybind.Keybinds, keybind.TriggerButton);
            if (targetOwner.Length == 0)
                keybindPressed.Dispatch(this, args);
            else
                keybindPressed.DispatchOwner(this, args, targetOwner);
        }

        public void DispatchSaveLoaded(int? saveSlot, bool isNewGame)
        {
            if (saveLoaded.HasHandlers)
                saveLoaded.Dispatch(this, new SaveLoadedEventArgs(saveSlot, isNewGame));
        }

        public bool TryDispatchSaveSaving(int? saveSlot) =>
            !saveSaving.HasHandlers || saveSaving.Dispatch(this, new SaveSavingEventArgs(saveSlot), owner =>
                diagnostics.RecordError(owner, (saveSlot.HasValue ? $"第 {saveSlot + 1} 槽的存档" : "本次存档") + "已取消。",
                    owner + " 的存档回调失败。"));

        public void DispatchSaveSaved(int? saveSlot)
        {
            if (saveSaved.HasHandlers)
                saveSaved.Dispatch(this, new SaveSavedEventArgs(saveSlot));
        }

        public void DispatchWorkshopModListChanged(int count)
        {
            if (workshopModListChanged.HasHandlers)
                workshopModListChanged.Dispatch(this, new WorkshopModListChangedEventArgs(count));
        }

        private sealed class EventSlot<TArgs> where TArgs : EventArgs
        {
            private readonly DiagnosticsService diagnostics;
        private readonly Action<string, Action>? trackRegistration;
            private readonly string eventName;
            private readonly List<OwnedHandler<TArgs>> handlers = new List<OwnedHandler<TArgs>>();

            public EventSlot(DiagnosticsService diagnostics, string eventName, Action<string, Action>? trackRegistration)
            {
                this.diagnostics = diagnostics;
                this.eventName = eventName;
                this.trackRegistration = trackRegistration;
            }

            public bool HasHandlers => handlers.Count > 0;

            public void Add(string owner, EventHandler<TArgs>? handler, Action ensureOwnerActive)
            {
                if (handler == null)
                    return;
                ensureOwnerActive();
                var entry = new OwnedHandler<TArgs>(owner, handler);
                handlers.Add(entry);
                trackRegistration?.Invoke(owner, () => handlers.Remove(entry));
            }

            public void Remove(string owner, EventHandler<TArgs>? handler)
            {
                if (handler == null)
                    return;
                for (int index = handlers.Count - 1; index >= 0; index--)
                {
                    OwnedHandler<TArgs> entry = handlers[index];
                    if (!entry.Owner.Equals(owner, StringComparison.OrdinalIgnoreCase) || entry.Handler != handler)
                        continue;
                    handlers.RemoveAt(index);
                    break;
                }
            }

            public int RemoveOwner(string owner) =>
                handlers.RemoveAll(entry => entry.Owner.Equals(owner, StringComparison.OrdinalIgnoreCase));

            public int CountOwnerResources(string owner) =>
                handlers.Count(entry => entry.Owner.Equals(owner, StringComparison.OrdinalIgnoreCase));

            public bool Dispatch(object sender, TArgs args, Action<string>? failed = null) => DispatchCore(sender, args, null, failed);

            public void DispatchOwner(object sender, TArgs args, string ownerId) => DispatchCore(sender, args, ownerId);

            private bool DispatchCore(object sender, TArgs args, string? ownerId, Action<string>? failed = null)
            {
                bool succeeded = true;
                foreach (OwnedHandler<TArgs> entry in handlers.ToArray())
                {
                    if (ownerId != null && !entry.Owner.Equals(ownerId, StringComparison.OrdinalIgnoreCase))
                        continue;
                    try
                    {
                        entry.Handler(sender, args);
                    }
                    catch (Exception ex)
                    {
                        diagnostics.RecordErrorOnce(entry.Owner, eventName + " 回调失败：" + entry.Handler.Method.DeclaringType?.FullName + "." + entry.Handler.Method.Name, ex.ToString());
                        if (succeeded) failed?.Invoke(entry.Owner);
                        succeeded = false;
                    }
                }
                return succeeded;
            }
        }

        private sealed class OwnedHandler<TArgs> where TArgs : EventArgs
        {
            public OwnedHandler(string owner, EventHandler<TArgs> handler)
            {
                Owner = owner;
                Handler = handler;
            }

            public string Owner { get; }
            public EventHandler<TArgs> Handler { get; }
        }

        private sealed class EventsProxy : IEventsHelper
        {
            public EventsProxy(EventManager events, string owner, Action ensureOwnerActive)
            {
                GameLoop = new GameLoopProxy(events, owner, ensureOwnerActive);
                Input = new InputProxy(events, owner, ensureOwnerActive);
                Save = new SaveProxy(events, owner, ensureOwnerActive);
                Workshop = new WorkshopProxy(events, owner, ensureOwnerActive);
            }

            public IGameLoopEvents GameLoop { get; }
            public IInputEvents Input { get; }
            public ISaveEvents Save { get; }
            public IWorkshopEvents Workshop { get; }
        }

        private sealed class GameLoopProxy : IGameLoopEvents
        {
            private readonly EventManager events;
            private readonly string owner;
            private readonly Action ensure;
            public GameLoopProxy(EventManager events, string owner, Action ensure) { this.events = events; this.owner = owner; this.ensure = ensure; }
            public event EventHandler<GameLaunchedEventArgs>? GameLaunched { add => events.gameLaunched.Add(owner, value, ensure); remove => events.gameLaunched.Remove(owner, value); }
            public event EventHandler<UpdateTickedEventArgs>? UpdateTicked { add => events.updateTicked.Add(owner, value, ensure); remove => events.updateTicked.Remove(owner, value); }
            public event EventHandler<OneSecondUpdateTickedEventArgs>? OneSecondUpdateTicked { add => events.oneSecondUpdateTicked.Add(owner, value, ensure); remove => events.oneSecondUpdateTicked.Remove(owner, value); }
            public event EventHandler<ReturnedToTitleEventArgs>? ReturnedToTitle { add => events.returnedToTitle.Add(owner, value, ensure); remove => events.returnedToTitle.Remove(owner, value); }
        }

        private sealed class InputProxy : IInputEvents
        {
            private readonly EventManager events;
            private readonly string owner;
            private readonly Action ensure;
            public InputProxy(EventManager events, string owner, Action ensure) { this.events = events; this.owner = owner; this.ensure = ensure; }
            public event EventHandler<KeybindPressedEventArgs>? KeybindPressed { add => events.keybindPressed.Add(owner, value, ensure); remove => events.keybindPressed.Remove(owner, value); }
        }

        private sealed class SaveProxy : ISaveEvents
        {
            private readonly EventManager events;
            private readonly string owner;
            private readonly Action ensure;
            public SaveProxy(EventManager events, string owner, Action ensure) { this.events = events; this.owner = owner; this.ensure = ensure; }
            public event EventHandler<SaveLoadedEventArgs>? SaveLoaded { add => events.saveLoaded.Add(owner, value, ensure); remove => events.saveLoaded.Remove(owner, value); }
            public event EventHandler<SaveSavingEventArgs>? SaveSaving { add => events.saveSaving.Add(owner, value, ensure); remove => events.saveSaving.Remove(owner, value); }
            public event EventHandler<SaveSavedEventArgs>? SaveSaved { add => events.saveSaved.Add(owner, value, ensure); remove => events.saveSaved.Remove(owner, value); }
        }

        private sealed class WorkshopProxy : IWorkshopEvents
        {
            private readonly EventManager events;
            private readonly string owner;
            private readonly Action ensure;
            public WorkshopProxy(EventManager events, string owner, Action ensure) { this.events = events; this.owner = owner; this.ensure = ensure; }
            public event EventHandler<WorkshopModListChangedEventArgs>? ModListChanged { add => events.workshopModListChanged.Add(owner, value, ensure); remove => events.workshopModListChanged.Remove(owner, value); }
        }

    }
}
