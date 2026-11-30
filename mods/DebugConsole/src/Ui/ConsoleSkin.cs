using System;
using System.Collections.Generic;
using System.Linq;
using DolocTown;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DTMAPI.DebugConsole
{
    internal sealed class ConsoleSkin
    {
        internal readonly Font Font;
        private readonly Dictionary<string, Sprite?> sprites = new Dictionary<string, Sprite?>();
        internal ConsoleSkin(Action<string> missing)
        {
            Font = Resources.FindObjectsOfTypeAll<Font>().FirstOrDefault(f => f.name == "zpix") ??
                Resources.GetBuiltinResource<Font>("Arial.ttf");
            foreach (var name in new[] { "ui_panel_9px", "ui_panel_5px", "ui_background_item", "ui_tip_leftarrow", "close_padding", "共享护盾", "垃圾桶" })
                sprites[name] = DolocAPI.TryGetAsset(name, out Sprite sprite) ? sprite : null;
            var absent = sprites.Where(pair => pair.Value == null).Select(pair => pair.Key).ToList();
            if (Font.name != "zpix") absent.Add("zpix");
            if (absent.Count > 0) missing(string.Join("、", absent));
        }
        internal Sprite? this[string name] => sprites[name];

        internal static RectTransform Box(Transform parent, string name, float x, float y, float w, float h)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            Place(rect, x, y, w, h);
            return rect;
        }

        internal static void Place(RectTransform rect, float x, float y, float w, float h)
        {
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(w, h);
        }

        internal static Image Paint(RectTransform rect, Sprite? sprite, Color color, bool hit = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.pixelsPerUnitMultiplier = 0.125f;
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = hit;
            if (sprite != null && sprite.border != Vector4.zero) image.type = Image.Type.Sliced;
            return image;
        }

        internal Text Label(RectTransform parent, string value, int size, Color color, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var label = parent.gameObject.AddComponent<Text>();
            label.font = Font;
            label.fontSize = size;
            label.color = color;
            label.alignment = align;
            label.supportRichText = false;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            label.text = value;
            parent.gameObject.AddComponent<FontHandle>();
            return label;
        }

        internal static void Clear(RectTransform rect)
        {
            for (int i = rect.childCount - 1; i >= 0; i--)
            {
                var obj = rect.GetChild(i).gameObject;
                obj.SetActive(false);
                obj.transform.SetParent(null, false);
                UnityEngine.Object.Destroy(obj);
            }
        }

        internal static RectTransform Scroll(RectTransform parent, string name, float x, float y, float w, float h)
        {
            var view = Box(parent, name, x, y, w, h);
            Paint(view, null, Color.clear, true);
            view.gameObject.AddComponent<RectMask2D>();
            var scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = view;
            scroll.content = Box(view, "Content", 0, 0, w, 0);
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 38;
            return scroll.content;
        }
    }

    internal sealed class ConsolePointer : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
    {
        internal Action<bool>? Hover;
        internal Action<bool>? Click;
        // 格子和输入框选中时描边，文字选项在左边放箭头。
        internal bool Outline;
        public void OnPointerEnter(PointerEventData e) => Hover?.Invoke(true);
        public void OnPointerExit(PointerEventData e) => Hover?.Invoke(false);
        public void OnPointerClick(PointerEventData e)
        {
            if (!DolocAPI.IsNormalState) return;
            if (e.button == PointerEventData.InputButton.Left || e.button == PointerEventData.InputButton.Right)
            {
                if (Click != null) GetComponentInParent<ConsoleNavigation>()?.Point(this);
                Click?.Invoke(e.button == PointerEventData.InputButton.Right);
            }
        }
    }

    // 每行按游戏字体量宽度。单个选项比整行还宽时，让 UGUI 折行，再取实际高度。
    // inset 给行首选项左边的焦点箭头留位置，滚动区会裁掉区域外的部分。
    internal sealed class ConsoleFlow
    {
        private readonly ConsoleSkin skin;
        private readonly RectTransform parent;
        private readonly float width, inset;
        private float x, y, line;
        internal ConsoleFlow(ConsoleSkin skin, RectTransform parent, float inset = 0)
        {
            this.skin = skin; this.parent = parent; this.inset = x = inset; width = parent.sizeDelta.x;
        }
        internal void Break(float space = 4)
        {
            y += line + space;
            x = inset;
            line = 0;
            parent.sizeDelta = new Vector2(width, y);
        }
        internal Text Add(string value, Action? click = null, bool selected = false, bool enabled = true, bool heading = false)
        {
            const int size = 20;
            var rect = ConsoleSkin.Box(parent, "Label", 0, 0, width, 32);
            Color normal = !enabled ? Color.gray : selected ? DolocUiColor.EYECATCHCOLOR_CYAN :
                heading ? DolocUiColor.TEXTCOLOR_SLIENT : DolocUiColor.TEXTCOLOR_STD;
            var label = skin.Label(rect, value, size, normal);
            float w = Mathf.Min(width - inset, Mathf.Ceil(label.preferredWidth) + 5);
            if (x > inset && x + w > width) Break(1);
            rect.sizeDelta = new Vector2(w, 32);
            float h = Mathf.Max(32, Mathf.Ceil(label.preferredHeight) + 6);
            ConsoleSkin.Place(rect, x, y, w, h);
            if (click != null && enabled)
            {
                label.raycastTarget = true;
                var pointer = rect.gameObject.AddComponent<ConsolePointer>();
                pointer.Click = right => { if (!right) click(); };
                pointer.Hover = over => label.color = over ? DolocUiColor.BACKCOLOR_LIGHT : normal;
            }
            x += w + 12;
            line = Mathf.Max(line, h);
            parent.sizeDelta = new Vector2(width, y + line);
            return label;
        }
    }
}
