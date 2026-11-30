using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using static DTMAPI.DebugConsole.ConsoleSkin;

namespace DTMAPI.DebugConsole
{
    // Y 重画目录和操作行时会替换控件。保留焦点的位置，让连续给物品、翻页和二次确认仍落在原处。
    internal sealed class ConsoleNavigation : MonoBehaviour
    {
        private RectTransform? scope, frame;
        private ConsolePointer? focus;
        private string mainKey = "", key = "";
        private Vector2 held;
        private float repeatAt;
        private bool marked = true;
        private EventSystem? events;
        private bool nativeNavigation;
        private GameObject? previousSelection;
        private ConsoleSkin? skin;

        internal void Begin(ConsoleSkin skin)
        {
            this.skin = skin;
            events = EventSystem.current;
            if (events == null) return;
            nativeNavigation = events.sendNavigationEvents;
            previousSelection = events.currentSelectedGameObject;
            events.sendNavigationEvents = false;
            events.SetSelectedGameObject(null);
        }

        internal void End()
        {
            if (events == null) return;
            events.sendNavigationEvents = nativeNavigation;
            events.SetSelectedGameObject(previousSelection != null && previousSelection.activeInHierarchy ? previousSelection : null);
        }

        private static string Key(ConsolePointer control)
        {
            var t = control.transform;
            return t.parent.parent.name + "/" + t.parent.name + "/" + t.GetSiblingIndex();
        }

        internal void Point(ConsolePointer control)
        {
            Unmark();
            marked = false;
            focus = control;
            key = Key(control);
        }

        private void Unmark()
        {
            if (frame == null) return;
            frame.gameObject.SetActive(false);
            Destroy(frame.gameObject);
            frame = null;
            if (focus != null && focus.Outline && focus.isActiveAndEnabled) focus.Hover?.Invoke(false);
        }

        private void Select(ConsolePointer control)
        {
            Unmark();
            focus = control;
            key = Key(control);
            if (!marked) return;
            var target = (RectTransform)control.transform;
            var scroll = target.GetComponentInParent<ScrollRect>();
            if (scroll != null)
            {
                var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, target);
                var view = scroll.viewport.rect;
                float dy = bounds.max.y > view.yMax ? view.yMax - bounds.max.y :
                    Mathf.Max(0, view.yMin - bounds.min.y);
                scroll.StopMovement();
                var pos = scroll.content.anchoredPosition;
                pos.y = Mathf.Clamp(pos.y + dy, 0, Mathf.Max(0, scroll.content.rect.height - view.height));
                scroll.content.anchoredPosition = pos;
            }
            // 照游戏：文字菜单是左边的醒目绿箭头，背包格选中是米白描边。
            // 文字不变色，醒目绿的字仍表示当前值；格子连带悬停的底色和详情。
            float w = target.rect.width, h = target.rect.height;
            if (!control.Outline)
            {
                frame = Box(target, "Focus", -14, (h - 16) / 2, 10, 16);
                var arrow = skin!["ui_tip_leftarrow"];
                if (arrow != null) Paint(frame, arrow, DolocUiColor.EYECATCHCOLOR_CYAN).preserveAspect = true;
                else skin.Label(frame, "▶", 14, DolocUiColor.EYECATCHCOLOR_CYAN, TextAnchor.MiddleCenter);
                return;
            }
            frame = Box(target, "Focus", -3, -3, w + 6, h + 6);
            void Edge(float x, float y, float width, float height) =>
                Paint(Box(frame, "Edge", x, y, width, height), null, DolocUiColor.TEXTCOLOR_STD);
            Edge(0, 0, w + 6, 2); Edge(0, h + 4, w + 6, 2);
            Edge(0, 0, 2, h + 6); Edge(w + 4, 0, 2, h + 6);
            control.Hover?.Invoke(true);
        }

        private static Vector2 Center(ConsolePointer control)
        {
            var t = (RectTransform)control.transform;
            return t.TransformPoint(t.rect.center);
        }

        private static ConsolePointer[] Controls(RectTransform area) =>
            area.GetComponentsInChildren<ConsolePointer>().Where(c => c.Click != null).ToArray();

        internal void UpdateFocus(RectTransform panel, RectTransform area, ConsolePointer start)
        {
            if (scope != area)
            {
                if (scope == panel) mainKey = key;
                scope = area;
                key = area == panel ? mainKey : "";
                Unmark();
                focus = null;
            }
            if (focus != null && focus.isActiveAndEnabled && focus.transform.IsChildOf(area)) return;
            var controls = Controls(area);
            var next = controls.FirstOrDefault(c => Key(c) == key) ??
                (area == panel ? start : controls.FirstOrDefault());
            if (next != null) Select(next);
        }

        internal void Read(RectTransform area, InputField search, bool endedEditing, System.Action back)
        {
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            bool confirm = kb?.enterKey.wasPressedThisFrame == true || kb?.numpadEnterKey.wasPressedThisFrame == true ||
                pad?.buttonSouth.wasPressedThisFrame == true;
            bool cancel = pad?.buttonEast.wasPressedThisFrame == true;
            if (search.isFocused)
            {
                if (confirm || cancel) search.DeactivateInputField();
                return;
            }
            if (endedEditing) return;
            if (cancel) { back(); return; }
            if (focus == null) return;

            Vector2 axis = pad?.dpad.ReadValue() ?? Vector2.zero;
            if (axis == Vector2.zero) axis = pad?.leftStick.ReadValue() ?? Vector2.zero;
            if (kb?.leftArrowKey.isPressed == true) axis = Vector2.left;
            if (kb?.rightArrowKey.isPressed == true) axis = Vector2.right;
            if (kb?.upArrowKey.isPressed == true) axis = Vector2.up;
            if (kb?.downArrowKey.isPressed == true) axis = Vector2.down;
            Vector2 dir = axis.sqrMagnitude < .25f ? Vector2.zero : Mathf.Abs(axis.x) > Mathf.Abs(axis.y)
                ? new Vector2(Mathf.Sign(axis.x), 0) : new Vector2(0, Mathf.Sign(axis.y));
            bool move = dir != Vector2.zero && (dir != held || Time.unscaledTime >= repeatAt);
            if (move) repeatAt = Time.unscaledTime + (dir == held ? .12f : .38f);
            held = dir;
            bool shift = kb?.shiftKey.isPressed == true;
            int step = kb?.tabKey.wasPressedThisFrame == true ? (shift ? -1 : 1) :
                pad?.leftShoulder.wasPressedThisFrame == true ? -1 : pad?.rightShoulder.wasPressedThisFrame == true ? 1 : 0;
            if (move || step != 0)
            {
                marked = true;
                var controls = Controls(area);
                if (step != 0)
                {
                    int index = System.Array.IndexOf(controls, focus);
                    Select(controls[(index + step + controls.Length) % controls.Length]);
                    return;
                }
                var center = Center(focus);
                var next = focus;
                float best = 0;
                foreach (var candidate in controls)
                {
                    var delta = Center(candidate) - center;
                    float along = Vector2.Dot(delta, dir);
                    float across = Mathf.Abs(delta.x * dir.y - delta.y * dir.x);
                    if (along <= 0 || across > along) continue;
                    float score = along / (delta.sqrMagnitude + 3 * across * across);
                    if (score > best) { best = score; next = candidate; }
                }
                Select(next);
                return;
            }
            bool batch = pad?.buttonWest.wasPressedThisFrame == true || (confirm && shift);
            if (confirm || batch)
            {
                if (!marked) { marked = true; Select(focus); }
                focus.Click?.Invoke(batch);
            }
        }
    }
}
