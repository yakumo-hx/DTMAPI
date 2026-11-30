using System;
using DolocTown;
using DolocTown.GameData;
using HarmonyLib;
using UnityEngine;

namespace DTMAPI.Zoom
{
    internal static class ZoomCallbacks
    {
        private static ZoomNativeRuntime runtime = null!;
        internal static void Install(ZoomNativeRuntime value)
        {
            runtime = value;
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(ZoomNativeAccess).TypeHandle);
            var harmony = new Harmony("DTMAPI.ZoomMod.Native");
            harmony.Patch(AccessTools.Method(typeof(CaptureScreenHelper), nameof(CaptureScreenHelper.CaptureFullRoomScaleCamera)),
                prefix: Hook(nameof(BeginRoomCapture)), finalizer: Hook(nameof(CaptureReturned)));
            harmony.Patch(AccessTools.Method(typeof(CaptureScreenHelper), "RestoreWaterUVInfos"), prefix: Hook(nameof(EndRoomCapture)));
            harmony.Patch(AccessTools.Method(typeof(DolocAPI), "SetEnvCamera", new[] { typeof(Vector2), typeof(Vector2), typeof(bool), typeof(bool), typeof(bool) }),
                postfix: Hook(nameof(EnvironmentChanged)));
            harmony.Patch(AccessTools.Method(typeof(CameraController), "RefreshResolution", Type.EmptyTypes),
                prefix: Hook(nameof(BeforeResolution)), finalizer: Hook(nameof(AfterResolution)));
            harmony.Patch(AccessTools.Method(typeof(BackgroundRenderer), "LoadPreset", new[] { typeof(EnvBackgroundSO) }),
                prefix: Hook(nameof(BeforeBackground)), finalizer: Hook(nameof(ContentChanged)));
            harmony.Patch(AccessTools.Method(typeof(DepthFogController), "__Init"), postfix: Hook(nameof(ContentChanged)));
            harmony.Patch(AccessTools.Method(typeof(DepthFogControllerBuilding), "__Init"), postfix: Hook(nameof(ContentChanged)));
        }

        private static void BeginRoomCapture() => runtime.CapturingRoom = true;
        // 游戏先归还相机和背景，再还原水面。截图文件可能要更晚才写完。
        private static void EndRoomCapture() => runtime.CapturingRoom = false;
        private static void CaptureReturned(Exception? __exception)
        {
            if (__exception != null) EndRoomCapture();
        }

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(ZoomCallbacks), name);
        private static void EnvironmentChanged()
        {
            try { runtime.OnEnvironmentReset(); }
            catch (Exception ex) { runtime.Report(nameof(EnvironmentChanged), ex); }
        }
        private static void ContentChanged() => runtime.OnNativeContentChanged();
        private static void BeforeBackground(object __instance)
        {
            try { runtime.BeforeBackgroundReload(__instance); }
            catch (Exception ex) { runtime.Report(nameof(BeforeBackground), ex); }
        }
        private static void BeforeResolution(object __instance, out ZoomCameraHold? __state)
        {
            __state = null;
            try { __state = runtime.BeforeNativeRefreshResolution(__instance); }
            catch (Exception ex) { runtime.Report(nameof(BeforeResolution), ex); }
        }
        private static void AfterResolution(object __instance, ZoomCameraHold? __state)
        {
            try { runtime.AfterNativeRefreshResolution(__instance, __state); }
            catch (Exception ex) { runtime.Report(nameof(AfterResolution), ex); }
        }
    }
}
