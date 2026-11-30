using System;
using DTMAPI.Abstractions;
using HarmonyLib;

namespace DTMAPI.ModPage;

public sealed class GridSettings
{
    public string Size { get; set; } = "5 × 5";
}

public sealed class ModEntry : DtmMod, IDisposable
{
    internal static IDtmHelper Helper = null!;
    internal static GridSettings Settings = null!;
    internal static readonly string[] Sizes = { "4 × 4", "5 × 5", "6 × 6" };
    internal static int Columns => Settings.Size == Sizes[0] ? 4 : Settings.Size == Sizes[2] ? 6 : 5;
    internal static string T(string key) => Helper.Translation.Get(key, key);
    internal static void SaveSize(string size)
    {
        Settings.Size = size;
        Helper.WriteConfig(Settings);
    }

    public override void Entry(IDtmHelper helper)
    {
        Helper = helper;
        Settings = helper.ReadConfig<GridSettings>();
        var menu = helper.ModRegistry.GetApi<IDtmConfigMenuApi>("DTMAPI.ModConfigMenu")!;
        menu.Register(helper.ModManifest, () => Settings = new GridSettings(), () => helper.WriteConfig(Settings));
        menu.SetDisplayName(helper.ModManifest, () => T("name"));
        menu.AddChoiceOption(helper.ModManifest, () => T("size"), () => T("sizeHint"),
            () => Sizes[Columns - 4], value => Settings.Size = value, Sizes);
        new Harmony("DTMAPI.ModPage.Native").PatchAll(typeof(ModEntry).Assembly);
    }

    public void Dispose() => PageHooks.Close();
}
