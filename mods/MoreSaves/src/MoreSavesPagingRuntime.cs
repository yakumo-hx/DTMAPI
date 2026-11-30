using System;
using System.Collections.Generic;
using System.Reflection;
using DTMAPI.Abstractions;
using DolocTown;
using DolocTown.UI;
using HarmonyLib;

namespace DTMAPI.MoreSaves
{
    internal sealed class MoreSavesPagingRuntime
    {
        internal const string HarmonyOwner = "DTMAPI.MoreSavesMod.Native";
        private static MoreSavesPagingRuntime current = null!;
        private readonly Func<string, string, string> translate;
        private readonly IMonitor monitor;
        private readonly Harmony harmony = new Harmony(HarmonyOwner);
        private readonly Dictionary<GameDataUiState, MoreSavesNativePage?> pages = new Dictionary<GameDataUiState, MoreSavesNativePage?>();
        internal MoreSavesPagingRuntime(IMonitor monitor, Func<string, string, string> translate)
        { this.monitor = monitor; this.translate = translate; }

        internal void Install()
        {
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(MoreSavesNativePage).TypeHandle);
            current = this;
            Patch("Show", nameof(Show));
            Patch("Hide", nameof(Close));
            Patch("Unregister", nameof(Close));
            Patch("OnDataSlotSelect", nameof(Select));
            Patch("OnUiUpdate", nameof(Update));
            Patch("OnConfirm", nameof(Confirm));
            Patch("OnDelete", nameof(Delete));
            Patch("OnDuplicate", nameof(Duplicate));
        }

        private void Patch(string method, string callback)
        {
            MethodInfo target = AccessTools.DeclaredMethod(typeof(GameDataUiState), method) ?? throw new MissingMethodException(typeof(GameDataUiState).FullName, method);
            harmony.Patch(target, prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(MoreSavesPagingRuntime), callback)));
        }

        private static MoreSavesNativePage? Find(GameDataUiState state) =>
            current.pages.TryGetValue(state, out var page) ? page : null;

        private static void Report(string callback, Exception ex) =>
            current.monitor.LogOnce(callback, callback + ": " + ex, LogLevel.Error);

        private static bool Show(GameDataUiState __instance)
        {
            MoreSavesNativePage? page = Find(__instance);
            try
            {
                if (page == null)
                {
                    page = new MoreSavesNativePage(__instance, current.translate, current.monitor);
                    current.pages[__instance] = page;
                }
                DolocAPI.gameManager.archiveFileCount = MoreSavesPageSession.PageSize * MoreSavesPageSession.PageCount;
                page.Show();
                return false;
            }
            catch (Exception ex)
            {
                Report(nameof(Show), ex);
                if (page == null) return true;
                current.pages[__instance] = null;
                page.DiscardControls();
                // Show 在 PushState 内执行。等原版完成入栈，再退出这个存档页。
                DolocAPI.DelayFrame(() => DolocAPI.userInput.TryPopState(__instance));
                return false;
            }
        }
        private static void Close(GameDataUiState __instance)
        {
            if (!current.pages.TryGetValue(__instance, out var page)) return;
            if (page == null) { current.pages.Remove(__instance); return; }
            try { page.Close(); }
            catch (Exception ex) { Report(nameof(Close), ex); }
        }
        // 页面建好以后原版的存档页从没显示过，它自己的数据是空的。出错时也不交回原版。
        private static bool Handle(GameDataUiState state, string callback, Action<MoreSavesNativePage> act)
        {
            if (!current.pages.TryGetValue(state, out var page)) return true;
            if (page == null) return false; // 正在退出建到一半的页面。
            try { act(page); }
            catch (Exception ex) { Report(callback, ex); }
            return false;
        }
        private static bool Select(GameDataUiState __instance, int index) =>
            Handle(__instance, nameof(Select), page => page.Session.SelectCell(index));
        private static bool Update(GameDataUiState __instance) =>
            Handle(__instance, nameof(Update), page => page.UpdateInput());
        private static bool Confirm(GameDataUiState __instance) =>
            Handle(__instance, nameof(Confirm), page => page.Session.Confirm());
        private static bool Delete(GameDataUiState __instance) =>
            Handle(__instance, nameof(Delete), page => page.Session.Delete());
        private static bool Duplicate(GameDataUiState __instance) =>
            Handle(__instance, nameof(Duplicate), page => page.Session.Duplicate());
    }
}
