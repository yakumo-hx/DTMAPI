using System;
using DolocTown;
using DolocTown.Config;
using DolocTown.UI;
using HarmonyLib;

namespace DTMAPI.ModPage;

[HarmonyPatch(typeof(ModUiState))]
internal static class PageHooks
{
    internal static ModGridPage? Page { get; private set; }

    [HarmonyPrefix, HarmonyPatch("OnMenuIconSelect")]
    private static bool Open(ModUiState __instance, int index)
    {
        if (Page != null)
        {
            Run("SetState", () => Page.SetState(index));
            return false;
        }
        try
        {
            var panel = DolocAPI.uiSystem.GetEntity<ModPanel>(__instance);
            Page = new ModGridPage(panel);
            Page.Open(index);
            return false;
        }
        catch (Exception ex)
        {
            Close();
            Report(nameof(Open), ex);
            return true;
        }
    }

    [HarmonyPrefix, HarmonyPatch("RefreshNavigation")]
    private static bool NativeNavigation() => Page == null;

    [HarmonyPrefix, HarmonyPatch("OnUiUpdate")]
    private static bool Update(ModUiState __instance, float deltaTime)
    {
        if (Page == null) return true;
        try { Page.ReadInput(__instance, deltaTime); }
        catch (Exception ex) { Report(nameof(Update), ex); }
        return false;
    }

    [HarmonyPrefix, HarmonyPatch("RefreshCurrentModViewer")]
    private static bool RefreshAfterUpload()
    {
        if (Page == null) return true;
        Run(nameof(RefreshAfterUpload), Page.Detail);
        return false;
    }

    [HarmonyPrefix, HarmonyPatch("ToggleCurrentMod")]
    private static bool Toggle()
    {
        if (Page == null) return true;
        Run(nameof(Toggle), Page.Toggle);
        return false;
    }

    [HarmonyPrefix, HarmonyPatch("MoveCurrentModUp")]
    private static bool Up()
    {
        if (Page == null) return true;
        Run(nameof(Up), () => Page.Move(-1));
        return false;
    }

    [HarmonyPrefix, HarmonyPatch("MoveCurrentModDown")]
    private static bool Down()
    {
        if (Page == null) return true;
        Run(nameof(Down), () => Page.Move(1));
        return false;
    }

    [HarmonyPrefix, HarmonyPatch("UploadMod")]
    private static void Upload(ref ModInfo ___currentModInfo) => SetTarget(ref ___currentModInfo);

    [HarmonyPrefix, HarmonyPatch("OpenLocalSpace")]
    private static void Folder(ref ModInfo ___currentModInfo) => SetTarget(ref ___currentModInfo);

    private static void SetTarget(ref ModInfo target)
    {
        if (Page != null) target = Page.Selected!;
    }

    [HarmonyPrefix, HarmonyPatch("Hide")]
    internal static void Close()
    {
        var closing = Page;
        Page = null;
        if (closing != null) Run(nameof(Close), closing.Close);
    }

    internal static void Run(string callback, Action action)
    {
        try { action(); }
        catch (Exception ex) { Report(callback, ex); }
    }

    private static void Report(string callback, Exception ex) =>
        ModEntry.Helper.Monitor.LogOnce(callback, callback + " 回调失败：" + ex, DTMAPI.Abstractions.LogLevel.Error);
}
