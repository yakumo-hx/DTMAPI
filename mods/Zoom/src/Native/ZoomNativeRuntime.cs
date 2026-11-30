using System;
using System.Collections.Generic;
using DTMAPI.Abstractions;
using UnityEngine;

namespace DTMAPI.Zoom
{
    internal sealed class ZoomNativeRuntime
    {
        private readonly IMonitor monitor;
        private readonly List<ZoomSpriteHold> sprites = new List<ZoomSpriteHold>();
        private readonly List<ZoomSpriteTarget> targets = new List<ZoomSpriteTarget>();
        private ZoomCameraHold? camera;
        private ZoomConfig config = new ZoomConfig();
        private object? background, preset, environment;
        private bool dirty = true;
        private int refreshDepth;
        internal bool CapturingRoom { get; set; }
        internal event Action<bool>? ObservationChanged;
        internal double CurrentViewScale { get; private set; } = 1d;

        internal ZoomNativeRuntime(IMonitor monitor) => this.monitor = monitor;
        internal void Configure(ZoomConfig value)
        {
            config = value;
            if (CurrentViewScale > config.MaxViewScale) SetViewScale(config.MaxViewScale);
        }
        internal void Step(int direction) => SetViewScale(CurrentViewScale + direction * config.Step);
        internal void Report(string callback, Exception ex) => monitor.LogOnce(callback, callback + " 回调失败：" + ex, LogLevel.Error);
        internal void SetViewScale(double value)
        {
            if (CapturingRoom) return;
            double next = Math.Max(1d, Math.Min(config.MaxViewScale, value));
            if (next == 1d) { ResetToVanilla(); return; }
            bool starting = CurrentViewScale == 1d;
            CurrentViewScale = next;
            if (starting) ObservationChanged?.Invoke(true);
            Tick();
        }
        internal void OnEnvironmentReset() { dirty = true; Tick(); }
        internal void OnNativeContentChanged() => dirty = true;
        internal void BeforeBackgroundReload(object holder)
        {
            if (CapturingRoom) return;
            for (int i = sprites.Count - 1; i >= 0; i--)
                if (ReferenceEquals(sprites[i].Holder, holder)) ReleaseSprite(i);
            dirty = true;
        }

        internal void Tick()
        {
            if (CurrentViewScale == 1d || CapturingRoom) return;
            var live = DolocAPI.mainCamera;
            if (camera != null && (!camera.Camera || !ReferenceEquals(camera.Camera, live))) ReleaseCamera();
            if (!live) return;
            if (camera == null)
            {
                float size = live.orthographicSize;
                if (!(size > 0) || float.IsInfinity(size)) return;
                camera = new ZoomCameraHold(live, size);
                dirty = true;
            }
            if (camera.Camera.orthographicSize != camera.LastWrite) { ResetToVanilla(); return; }
            if (refreshDepth != 0) return;
            WriteCamera(camera, (float)(camera.Baseline * CurrentViewScale));
            var bg = DolocAPI.envBackgroundEx;
            object? nextPreset = bg ? bg.CurrentPreset : null;
            var env = DolocAPI.EnvCovariantController;
            float aspect = live.aspect > 0 ? live.aspect : 1f;
            if (dirty || !ReferenceEquals(background, bg) || !ReferenceEquals(preset, nextPreset) || !ReferenceEquals(environment, env))
            {
                ZoomNativeAccess.Discover(targets);
                for (int i = sprites.Count - 1; i >= 0; i--)
                {
                    var hold = sprites[i];
                    if (!targets.Exists(t => ReferenceEquals(t.Renderer, hold.Renderer) && ReferenceEquals(t.Holder, hold.Holder))) ReleaseSprite(i);
                }
                foreach (var target in targets)
                    if (!sprites.Exists(s => ReferenceEquals(s.Renderer, target.Renderer))) sprites.Add(new ZoomSpriteHold(target, aspect));
                background = bg; preset = nextPreset; environment = env; dirty = false;
            }
            for (int i = sprites.Count - 1; i >= 0; i--)
            {
                var hold = sprites[i];
                if (!hold.Renderer) { sprites.RemoveAt(i); continue; }
                if (!ReferenceEquals(hold.Sprite, hold.Renderer.sprite))
                {
                    RestoreSprite(hold);
                    if (!hold.Renderer.sprite) { sprites.RemoveAt(i); continue; }
                    hold = sprites[i] = new ZoomSpriteHold(new ZoomSpriteTarget(hold.Renderer, hold.Holder), aspect);
                }
                if (hold.Yielded) continue;
                Vector3 scale = hold.Renderer.transform.localScale;
                if (scale.x != hold.LastX || scale.y != hold.LastY) { hold.Yielded = true; continue; }
                float x = (float)(hold.Baseline.x * CurrentViewScale * Math.Max(1f, aspect / hold.Aspect));
                float y = (float)(hold.Baseline.y * CurrentViewScale);
                if (scale.x == x && scale.y == y) continue;
                hold.Renderer.transform.localScale = new Vector3(x, y, scale.z);
                hold.LastX = x; hold.LastY = y;
            }
        }
        internal void ResetToVanilla()
        {
            ReleaseCamera();
            for (int i = sprites.Count - 1; i >= 0; i--) ReleaseSprite(i);
            targets.Clear(); background = null; preset = null; environment = null; dirty = true;
            if (CurrentViewScale != 1d)
            {
                CurrentViewScale = 1d;
                ObservationChanged?.Invoke(false);
            }
        }
        internal ZoomCameraHold? BeforeNativeRefreshResolution(object controller)
        {
            if (CapturingRoom || camera == null || !ReferenceEquals(controller, DolocAPI.cameraController) || !ReferenceEquals(camera.Camera, DolocAPI.mainCamera)) return null;
            if (camera.Camera.orthographicSize != camera.LastWrite) { ResetToVanilla(); return null; }
            if (refreshDepth++ == 0) WriteCamera(camera, camera.Baseline);
            return camera;
        }
        internal void AfterNativeRefreshResolution(object controller, ZoomCameraHold? held)
        {
            if (held == null || !ReferenceEquals(held, camera) || --refreshDepth != 0) return;
            if (!ReferenceEquals(controller, DolocAPI.cameraController) || !ReferenceEquals(held.Camera, DolocAPI.mainCamera)) { ReleaseCamera(); return; }
            if (held.Camera.orthographicSize != held.LastWrite) { ResetToVanilla(); return; }
            WriteCamera(held, (float)(held.Baseline * CurrentViewScale));
            dirty = true;
        }
        private void ReleaseCamera()
        {
            if (camera != null && camera.Camera && camera.Camera.orthographicSize == camera.LastWrite) WriteCamera(camera, camera.Baseline);
            camera = null;
            refreshDepth = 0;
        }
        private void ReleaseSprite(int index)
        {
            RestoreSprite(sprites[index]);
            sprites.RemoveAt(index);
        }
        private static void RestoreSprite(ZoomSpriteHold hold)
        {
            if (!hold.Renderer || hold.Yielded) return;
            Vector3 value = hold.Renderer.transform.localScale;
            if (value.x == hold.LastX && value.y == hold.LastY && (value.x != hold.Baseline.x || value.y != hold.Baseline.y))
                hold.Renderer.transform.localScale = new Vector3(hold.Baseline.x, hold.Baseline.y, value.z);
        }
        private static void WriteCamera(ZoomCameraHold hold, float size)
        {
            if (hold.Camera.orthographicSize == size) return;
            hold.Camera.orthographicSize = size;
            hold.LastWrite = size;
        }
    }
    internal sealed class ZoomCameraHold
    {
        internal ZoomCameraHold(Camera camera, float baseline) { Camera = camera; Baseline = LastWrite = baseline; }
        internal readonly Camera Camera;
        internal readonly float Baseline;
        internal float LastWrite;
    }
    internal sealed class ZoomSpriteHold
    {
        internal ZoomSpriteHold(ZoomSpriteTarget target, float aspect)
        {
            Renderer = target.Renderer; Holder = target.Holder; Sprite = Renderer.sprite;
            Baseline = Renderer.transform.localScale; LastX = Baseline.x; LastY = Baseline.y; Aspect = aspect;
        }
        internal readonly SpriteRenderer Renderer;
        internal readonly object Holder;
        internal readonly Sprite Sprite;
        internal readonly Vector3 Baseline;
        internal readonly float Aspect;
        internal float LastX, LastY;
        internal bool Yielded;
    }
}
