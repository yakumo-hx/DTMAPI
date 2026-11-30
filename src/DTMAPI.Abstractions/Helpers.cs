using System;
using System.Collections.Generic;

namespace DTMAPI.Abstractions
{
    public interface IDtmHelper
    {
        IManifest ModManifest { get; }
        IMonitor Monitor { get; }
        IEventsHelper Events { get; }
        IConfigHelper Config { get; }
        IModRegistry ModRegistry { get; }
        IWorkshopHelper Workshop { get; }
        IUiHelper UI { get; }
        IContentQueryHelper Content { get; }
        IInputHelper Input { get; }
        ITranslationHelper Translation { get; }
        TConfig ReadConfig<TConfig>() where TConfig : new();
        void WriteConfig<TConfig>(TConfig config);
    }

    public interface ITranslationHelper
    {
        string Language { get; }
        string Get(string key, string fallback = "");
    }

    public interface IConfigHelper
    {
        TConfig ReadConfig<TConfig>(IManifest manifest) where TConfig : new();
        void WriteConfig<TConfig>(IManifest manifest, TConfig config);
        string GetConfigPath(IManifest manifest);
    }

    public interface IModRegistry
    {
        bool IsLoaded(string uniqueId);
        IManifest? Get(string uniqueId);
        IReadOnlyList<IManifest> GetAll();
        TApi? GetApi<TApi>(string uniqueId) where TApi : class;
        void RegisterApi<TApi>(TApi api) where TApi : class;
    }

    public interface IWorkshopHelper
    {
        IReadOnlyList<IWorkshopModInfo> GetDtmApiMods();
    }

    public interface IWorkshopModInfo
    {
        string UniqueID { get; }
        string Name { get; }
        string Source { get; }
        string RootPath { get; }
        ulong? WorkshopId { get; }
    }

    public interface IUiHelper
    {
        void OpenConfigPage(string? uniqueId = null);
    }

    public interface IContentQueryHelper
    {
        /// <summary>查询本进程已接纳的 Mod 包资源；首次查询才枚举文件，不解析官方物品表。</summary>
        IReadOnlyList<IContentAssetInfo> FindAssets(string contentType);
    }

    public interface IContentAssetInfo
    {
        string RelativePath { get; }
        string SourceModId { get; }
        string SourcePath { get; }
    }

    public interface IInputHelper
    {
        IInputRegistration RegisterKeybind(string id, string keybindText, DtmInputScope scope = DtmInputScope.Gameplay);
        IInputRegistration RegisterKeybind(string id, DtmKeybindList keybinds, DtmInputScope scope = DtmInputScope.Gameplay);
        bool IsDown(string button);
        bool IsDown(DtmButton button);
        bool WasPressed(string button);
        bool WasPressed(DtmButton button);
        bool WasReleased(string button);
        bool WasReleased(DtmButton button);
        bool IsKeybindDown(string id);
        bool WasKeybindPressed(string id);
        void Suppress(string button);
    }
}
