using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using DTMAPI.BepInExBootstrap;
using DTMAPI.GameBridge.DolocTown.Native;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DTMAPI.SettingsUi
{
    // 标题页自己的按钮要有 EventSystem 才能点。场景里有就用场景的；没有就自己建一个，原生的一出现就让位。
    internal sealed class SceneEventSystem
    {
        private GameObject? owned;
        private EventSystem? borrowed;
        private float nextAttemptTime;

        internal bool OwnsOne => owned != null;

        internal void Ensure()
        {
            if (borrowed != null && borrowed.gameObject.activeInHierarchy) return;
            borrowed = null;
            if (owned != null)
            {
                foreach (EventSystem candidate in UnityEngine.Object.FindObjectsOfType<EventSystem>())
                {
                    if (candidate.gameObject == owned) continue;
                    borrowed = candidate;
                    UnityEngine.Object.Destroy(owned);
                    owned = null;
                    break;
                }
                return;
            }

            borrowed = UnityEngine.Object.FindObjectOfType<EventSystem>();
            if (borrowed != null || Time.unscaledTime < nextAttemptTime) return;
            // 建不出来就抛给每帧更新的出错边界；两秒后再试，不留半成品。
            nextAttemptTime = Time.unscaledTime + 2f;
            var candidateRoot = new GameObject("DTMAPI.TitleSettings.EventSystem");
            try
            {
                candidateRoot.AddComponent<EventSystem>();
                candidateRoot.AddComponent(SelectInputModule());
                owned = candidateRoot;
            }
            finally
            {
                if (owned != candidateRoot) UnityEngine.Object.Destroy(candidateRoot);
            }
        }

        internal void Release()
        {
            if (owned != null) UnityEngine.Object.Destroy(owned);
            owned = null;
            borrowed = null;
        }

        // 游戏用 Input System。它还没初始化时先用旧的输入模块，免得 EventSystem 建不起来。
        private static Type SelectInputModule()
        {
            Type? inputSystemModule = Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
            return inputSystemModule != null && IsInputSystemReady() ? inputSystemModule : typeof(StandaloneInputModule);
        }

        private static bool IsInputSystemReady()
        {
            PropertyInfo? settings = Type.GetType("UnityEngine.InputSystem.InputSystem, Unity.InputSystem")
                ?.GetProperty("settings", BindingFlags.Public | BindingFlags.Static);
            if (settings == null) return false;
            try { return settings.GetValue(null, null) != null; }
            catch (TargetInvocationException) { return false; }
        }
    }

    // 手柄和键盘在设置页里走焦点。菜单输入来自游戏的输入系统，焦点由这里自己管，
    // 所以打开期间关掉 EventSystem 自带的方向键导航，关闭时原样还回去。
    internal sealed class FocusNavigator
    {
        private readonly TitleSettingsController controller;
        private readonly MenuNavigationCycle cycle = new MenuNavigationCycle();
        private EventSystem? leased;
        private bool priorNavigationEvents;
        private GameObject? priorSelection;
        private FocusTarget? editing;
        private string editingOriginal = string.Empty;

        internal FocusNavigator(TitleSettingsController controller)
        {
            this.controller = controller;
            Input = new NativeMenuInputAdapter(controller.Runtime);
        }

        internal NativeMenuInputAdapter Input { get; }
        internal string? FocusedName { get; set; }
        internal bool HasLease => leased != null;

        internal void Tick(Widgets widgets)
        {
            bool open = controller.IsMenuOpen;
            Input.SetModal(open);
            MenuInput sample = Input.Read();
            if (!open)
            {
                cycle.Reset();
                if (!Input.Draining) ReleaseLease();
                return;
            }
            if (!Input.Ready) return;
            AcquireLease();
            if (controller.WasCapturingKeyAtFrameStart || controller.IsCapturingKey)
            {
                cycle.Reset();
                return;
            }

            List<FocusTarget> targets = widgets.Targets;
            // 重画会销毁正在编辑的输入框；销毁后的组件只能用 == null 判断，取 gameObject 会抛异常。
            if (editing != null && editing.Control == null) editing = null;
            FocusTarget? selected = widgets.Find(FocusedName);
            // 鼠标点到别的控件时，焦点跟过去。
            GameObject? nativeSelected = leased != null ? leased.currentSelectedGameObject : null;
            if (nativeSelected != null)
                foreach (FocusTarget target in targets)
                    if (target.Go == nativeSelected && target.Name != FocusedName)
                    {
                        SetFocus(widgets, target, selectNative: false);
                        selected = target;
                        break;
                    }
            if (selected?.Input != null && selected.Input.isFocused && editing == null)
            {
                editing = selected;
                editingOriginal = selected.Input.text;
                cycle.Reset();
            }

            int move = cycle.Advance(sample, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency, out bool confirm, out bool cancel);
            if (editing != null)
            {
                // 游戏把空格也算作确认。打字时它只是一个空格。
                if (ReflectedUnityInput.GetKey("Space")) confirm = false;
                if (cancel || confirm)
                {
                    InputField field = editing.Input!;
                    editing = null;
                    if (cancel) field.text = editingOriginal;
                    field.DeactivateInputField();
                    SetNativeSelection(null);
                    cycle.Reset();
                }
                return;
            }
            if (cancel)
            {
                if (!CloseDetail()) controller.Close();
                Input.SetModal(controller.IsMenuOpen);
                cycle.Reset();
                return;
            }
            // Q/E 或手柄肩键切页签，跟游戏的设置面板一样。
            if (cycle.Tab != 0)
            {
                controller.NavigateTab(cycle.Tab);
                return;
            }
            if (targets.Count == 0)
            {
                if (widgets.MainScroll != null && (move == 3 || move == 4)) Widgets.ScrollBy(widgets.MainScroll, move == 3 ? -96f : 96f);
                return;
            }
            if (selected == null)
            {
                SetFocus(widgets, targets[0]);
                return;
            }
            if (confirm)
            {
                if (selected.Input != null)
                {
                    editing = selected;
                    editingOriginal = selected.Input.text;
                    SetNativeSelection(selected.Go);
                    selected.Input.ActivateInputField();
                    cycle.Reset();
                }
                else selected.Action?.Invoke();
                return;
            }
            int next = Step(targets, targets.IndexOf(selected), move);
            // 同一行左边没有控件了，就回到左边的列表，不斜着跳到上一行。
            if (move == 1 && selected.IsRow && widgets.LeftExit != null && (next < 0 || targets[next].Anchor != selected.Anchor))
            {
                FocusTarget? exit = widgets.Find(widgets.LeftExit);
                if (exit != null) next = targets.IndexOf(exit);
            }
            if (next >= 0)
            {
                // 换了焦点，底部提示行就改回显示这一项的说明。
                controller.DismissStatus();
                SetFocus(widgets, targets[next]);
            }
            // 只有一段长文字的页面，上下键滚文字。
            else if (widgets.MainScroll != null && (move == 3 || move == 4)) Widgets.ScrollBy(widgets.MainScroll, move == 3 ? -96f : 96f);
        }

        // 关掉详情，焦点回到列表里点进来的那一行。取消键和「返回」按钮都走这里。
        internal bool CloseDetail()
        {
            if (!controller.TryCloseDetail()) return false;
            FocusedName = controller.DetailReturnFocus;
            return true;
        }

        // Tab 和 Shift+Tab 按建控件的顺序走，方向键按位置走。
        internal static int Step(List<FocusTarget> targets, int current, int move)
        {
            // 只用一个输入后端读 Tab：几个后端的边沿或在一起，会把同一下按键重放一次。
            if (ReflectedUnityInput.SampleButtonCached("Tab").PressedEdge)
            {
                int delta = ReflectedUnityInput.GetKey("LeftShift") || ReflectedUnityInput.GetKey("RightShift") ? -1 : 1;
                return (current + delta + targets.Count) % targets.Count;
            }
            return move == 0 ? -1 : MenuFocus.FindDirectionalTarget(targets, current, move);
        }

        // 普通重画保留滚轮位置。从详情返回时，把拿到焦点的 Mod 行滚进视野。
        internal void RestoreFocus(Widgets widgets, bool reveal)
        {
            if (!controller.IsMenuOpen || widgets.Targets.Count == 0) return;
            SetFocus(widgets, widgets.Find(FocusedName) ?? widgets.Targets[0], reveal: reveal);
        }

        // 焦点的样子照游戏：设置行垫浅色底、左边醒目绿箭头；按钮变紫（原生的选中状态）；开关和输入框套外框。
        internal void SetFocus(Widgets widgets, FocusTarget target, bool selectNative = true, bool reveal = true)
        {
            FocusTarget? previous = widgets.Find(FocusedName);
            if (previous?.Frame != null) previous.Frame.enabled = false;
            FocusedName = target.Name;
            if (target.Frame != null) target.Frame.enabled = true;
            widgets.Mark(target);
            if (reveal) Widgets.Reveal(target.Anchor);
            ShowHint(widgets);
            if (selectNative) SetNativeSelection(target.Input != null ? null : target.Go);
        }

        // 底部提示行：刚做完的操作结果优先，否则是选中这一项的说明，再没有就是这一页的说明。
        internal void ShowHint(Widgets widgets)
        {
            if (widgets.HintLine == null) return;
            string status = controller.StatusMessage;
            string hint = widgets.Find(FocusedName)?.Hint ?? string.Empty;
            widgets.HintLine.text = status.Length > 0 ? status : hint.Length > 0 ? hint : widgets.DefaultHint;
            widgets.HintLine.color = status.Length > 0 ? Skin.Text : Skin.TextMuted;
        }

        internal void AcquireLease()
        {
            EventSystem current = EventSystem.current;
            if (current == null || current == leased) return;
            ReleaseLease();
            leased = current;
            priorSelection = current.currentSelectedGameObject;
            priorNavigationEvents = current.sendNavigationEvents;
            current.sendNavigationEvents = false;
        }

        internal void SetNativeSelection(GameObject? go)
        {
            if (leased != null) leased.SetSelectedGameObject(go);
        }

        internal void ReleaseLease()
        {
            // 场景可能已经把它的 EventSystem 销毁了。
            if (leased != null)
            {
                GameObject selected = leased.currentSelectedGameObject;
                if (selected == null || selected.name.StartsWith("DTMAPI.", StringComparison.Ordinal))
                    leased.SetSelectedGameObject(priorSelection != null ? priorSelection : null);
                if (!leased.sendNavigationEvents) leased.sendNavigationEvents = priorNavigationEvents;
            }
            leased = null;
            priorSelection = null;
        }

        internal void Reset()
        {
            editing = null;
            cycle.Reset();
            Input.SetModal(false);
            ReleaseLease();
        }
    }
}
