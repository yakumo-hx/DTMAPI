using System;

namespace DTMAPI.Abstractions
{
    public interface IEventsHelper
    {
        IGameLoopEvents GameLoop { get; }
        IInputEvents Input { get; }
        ISaveEvents Save { get; }
        IWorkshopEvents Workshop { get; }
    }

    public interface IGameLoopEvents
    {
        event EventHandler<GameLaunchedEventArgs>? GameLaunched;
        event EventHandler<UpdateTickedEventArgs>? UpdateTicked;
        event EventHandler<OneSecondUpdateTickedEventArgs>? OneSecondUpdateTicked;
        event EventHandler<ReturnedToTitleEventArgs>? ReturnedToTitle;
    }

    public interface IInputEvents
    {
        event EventHandler<KeybindPressedEventArgs>? KeybindPressed;
    }

    public interface ISaveEvents
    {
        event EventHandler<SaveLoadedEventArgs>? SaveLoaded;
        event EventHandler<SaveSavingEventArgs>? SaveSaving;
        event EventHandler<SaveSavedEventArgs>? SaveSaved;
    }

    public interface IWorkshopEvents
    {
        /// <summary>官方 Mod 列表提交成功后的通知。ModCount 是发现的 DTMAPI 包数。
        /// 新勾选的包在这之前已经当场加载（声明 RequiresRestart 的等重启）；已经在运行的包保持原样。
        /// 取消勾选、换版本或换来源，重启后生效。
        /// 原生内容表仍由游戏刷新，查询应读取原生当前结果。</summary>
        event EventHandler<WorkshopModListChangedEventArgs>? ModListChanged;
    }

    public sealed class GameLaunchedEventArgs : EventArgs { }
    public sealed class ReturnedToTitleEventArgs : EventArgs { }
    public sealed class UpdateTickedEventArgs : EventArgs
    {
        public UpdateTickedEventArgs(ulong tick) => Tick = tick;
        public ulong Tick { get; }
    }

    public sealed class OneSecondUpdateTickedEventArgs : EventArgs
    {
        public OneSecondUpdateTickedEventArgs(uint second) => Second = second;
        public uint Second { get; }
    }

    public sealed class KeybindPressedEventArgs : EventArgs
    {
        public KeybindPressedEventArgs(string ownerId, string keybindId, DtmKeybindList keybinds, string triggerButton)
        {
            OwnerId = ownerId ?? string.Empty;
            KeybindId = keybindId ?? string.Empty;
            Keybinds = keybinds ?? DtmKeybindList.None;
            TriggerButton = DtmButton.Parse(triggerButton).ToString();
        }

        public string OwnerId { get; }
        public string KeybindId { get; }
        public DtmKeybindList Keybinds { get; }
        public string TriggerButton { get; }
    }

    public sealed class SaveLoadedEventArgs : EventArgs
    {
        public SaveLoadedEventArgs(int? saveSlot, bool isNewGame)
        {
            SaveSlot = saveSlot;
            IsNewGame = isNewGame;
        }

        public int? SaveSlot { get; }
        public bool IsNewGame { get; }
    }

    public sealed class SaveSavingEventArgs : EventArgs
    {
        public SaveSavingEventArgs(int? saveSlot) => SaveSlot = saveSlot;
        public int? SaveSlot { get; }
    }

    public sealed class SaveSavedEventArgs : EventArgs
    {
        public SaveSavedEventArgs(int? saveSlot) => SaveSlot = saveSlot;
        public int? SaveSlot { get; }
    }

    public sealed class WorkshopModListChangedEventArgs : EventArgs
    {
        public WorkshopModListChangedEventArgs(int modCount) => ModCount = modCount;
        public int ModCount { get; }
    }

}
