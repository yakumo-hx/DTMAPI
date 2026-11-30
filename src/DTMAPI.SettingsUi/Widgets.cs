using System;
using System.Collections.Generic;
using DolocTown;
using DTMAPI.BepInExBootstrap;
using UnityEngine;
using UnityEngine.UI;

namespace DTMAPI.SettingsUi
{
    // 一个能拿到焦点的控件。X、Y 是它中心在面板里的位置，方向键按位置找下一个；滚动区里的按没滚动时算。
    internal sealed class FocusTarget : FocusPoint
    {
        internal FocusTarget(string name, Selectable control, float x, float y, float height, float laneLeft, float laneRight, Action? action,
            RectTransform anchor, bool isRow, string hint, Image? frame)
            : base(name, x, y, height, laneLeft, laneRight)
        {
            Control = control; Action = action; Anchor = anchor; IsRow = isRow; Hint = hint; Frame = frame;
        }
        internal readonly Selectable Control;
        internal readonly Action? Action;
        // 焦点箭头指着它：设置行（还会垫一条浅色底）或者控件本身。
        internal readonly RectTransform Anchor;
        internal readonly bool IsRow;
        // 选中时底部提示行显示的文字。
        internal readonly string Hint;
        // 开关、色块、输入框没有选中色，选中时显示这个外框。
        internal readonly Image? Frame;
        internal GameObject Go => Control.gameObject;
        internal InputField? Input => Control as InputField;
    }

    // 在一个父节点下面按面板坐标建控件：x 从父节点左边算，y 从顶边往下是负数，单位跟游戏的 1920×1080 画布一样。
    // 建出来的对象和能拿焦点的控件都记下来，重画时整批清掉；滚动位置按滚动区的名字留着。
    internal sealed class Widgets
    {
        internal const float RowBarLeft = 32f;
        private const float ScrollSpeed = 36f;
        private readonly List<GameObject> created = new List<GameObject>();
        private readonly Dictionary<Transform, Vector2> origins = new Dictionary<Transform, Vector2>();
        private readonly Dictionary<string, float> scrollOffsets = new Dictionary<string, float>();
        private readonly List<ScrollRect> scrolls = new List<ScrollRect>();
        private Image? arrow, cursor;

        internal Widgets(RectTransform root)
        {
            Root = root;
        }

        internal RectTransform Root { get; }
        internal List<FocusTarget> Targets { get; } = new List<FocusTarget>();
        internal int Count => created.Count;
        // 能拿焦点的控件里最靠下的位置。底部按钮条排在它下面，方向键从最后一行往下就到按钮。
        internal float LowestY { get; private set; }
        internal Text? HintLine { get; set; }
        internal string DefaultHint { get; set; } = string.Empty;
        // 只有一段长文字的页面：上下键没有下一个控件时滚这一块。
        internal RectTransform? MainScroll { get; set; }
        // 设置行最左边的控件再往左时去的地方：配置页是左边当前那个 Mod 的卡片。
        internal string? LeftExit { get; set; }

        internal void Clear(bool keepScroll = true)
        {
            if (!keepScroll) scrollOffsets.Clear();
            else
            {
                foreach (ScrollRect scroll in scrolls)
                    if (scroll != null) scrollOffsets[scroll.name] = scroll.content.anchoredPosition.y;
            }
            scrolls.Clear();
            if (arrow != null) UnityEngine.Object.Destroy(arrow.gameObject);
            if (cursor != null) UnityEngine.Object.Destroy(cursor.gameObject);
            arrow = cursor = null;
            foreach (GameObject go in created)
                if (go != null) UnityEngine.Object.Destroy(go);
            created.Clear();
            origins.Clear();
            Targets.Clear();
            LowestY = 0f;
            HintLine = null;
            DefaultHint = string.Empty;
            MainScroll = null;
            LeftExit = null;
        }

        // 空的容器，用来放一行或一组控件。
        internal RectTransform Node(string name, float x, float y, float w, float h, Transform? parent = null)
        {
            GameObject go = NewObject(name, parent);
            Place(go, x, y, w, h);
            origins[go.transform] = OriginOf(parent) + new Vector2(x, y);
            return (RectTransform)go.transform;
        }

        // 按钮条这种要在方向键里排到别处的，单独给位置。
        internal void SetNavOrigin(Transform node, float x, float y) => origins[node] = new Vector2(x, y);

        internal Text Label(string name, string value, int size, Color color, float x, float y, float w, float h,
            TextAnchor anchor = TextAnchor.MiddleLeft, Transform? parent = null)
        {
            GameObject go = NewObject(name, parent);
            Place(go, x, y, w, h);
            return AddText(go, value, size, color, anchor);
        }

        internal Image Box(string name, Sprite? sprite, Color color, float x, float y, float w, float h, Transform? parent = null)
        {
            GameObject go = NewObject(name, parent);
            Place(go, x, y, w, h);
            Image image = Paint(go, sprite, color);
            image.raycastTarget = false;
            return image;
        }

        // 游戏的按钮：5px 切角底，灰色，选中变紫，字是 24 号米白。
        internal Button Button(string name, string label, Action onClick, float x, float y, float w, float h,
            bool enabled = true, Transform? parent = null, RectTransform? row = null, string hint = "")
        {
            GameObject go = NewObject(name, parent, active: false);
            Place(go, x, y, w, h);
            Button button = NewButton(go, Paint(go, Skin.Panel5, Color.white), onClick, Skin.ButtonColors, enabled);
            Text text = AddText(NewObject(name + ".Text", go.transform, track: false), label, Skin.TextSize,
                enabled ? Skin.Text : new Color(Skin.Text.r, Skin.Text.g, Skin.Text.b, 0.5f), TextAnchor.MiddleCenter);
            Stretch(text.gameObject);
            go.SetActive(true);
            if (enabled) Register(name, button, parent, x, y, w, h, onClick, row, hint, null);
            return button;
        }

        // 只有一张图的按钮：左右箭头、关闭、恢复默认。点击范围比图大一圈。
        internal Button Icon(string name, Sprite? sprite, Action onClick, float x, float y, float w, float h, ColorBlock colors,
            bool focusable = true, bool enabled = true, Transform? parent = null, RectTransform? row = null, string hint = "")
        {
            GameObject go = NewObject(name, parent, active: false);
            Place(go, x, y, w, h);
            Image image = Paint(go, sprite, Color.white);
            image.preserveAspect = true;
            Button button = NewButton(go, image, onClick, colors, enabled);
            HitArea(go, w, h);
            go.SetActive(true);
            if (focusable && enabled) Register(name, button, parent, x, y, w, h, onClick, row, hint, null);
            return button;
        }

        // 游戏设置面板上沿的页签：上圆下平，至少 120 宽，字两边各留 24；选中的底色实、字是醒目绿。
        // 宽度要等字体换好才量得准，所以先建好再由调用方排位置。
        internal (RectTransform Tab, float Width) Tab(string name, string label, bool current, Action onClick, float y, float h)
        {
            GameObject go = NewObject(name, null, active: false);
            Button button = NewButton(go, Paint(go, Skin.TabShape, current ? Skin.TabActive : Skin.TabIdle), onClick, Skin.PlainColors, true);
            Text text = AddText(NewObject(name + ".Text", go.transform, track: false), label, Skin.TextSize,
                current ? Skin.Accent : Skin.Text, TextAnchor.MiddleCenter);
            Stretch(text.gameObject);
            go.SetActive(true);
            float width = Math.Max(120f, Mathf.Ceil(text.preferredWidth) + 48f);
            Place(go, 0f, y, width, h);
            return ((RectTransform)button.transform, width);
        }

        // 输入框还在编辑时就先点亮保存、取消，不等重画。
        internal void SetEnabled(Button button, Action action, bool enabled)
        {
            button.interactable = enabled;
            Text? text = button.GetComponentInChildren<Text>();
            if (text != null) text.color = enabled ? Skin.Text : new Color(Skin.Text.r, Skin.Text.g, Skin.Text.b, 0.5f);
            FocusTarget? target = Find(button.name);
            if (enabled && target == null)
            {
                RectTransform rect = (RectTransform)button.transform;
                Register(button.name, button, rect.parent, rect.anchoredPosition.x, rect.anchoredPosition.y, rect.rect.width, rect.rect.height,
                    action, null, string.Empty, null);
            }
            else if (!enabled && target != null) Targets.Remove(target);
        }

        // 宽度跟着字走的按钮，右边对齐到 right，宽度在 min 和 max 之间。返回左边的位置。
        internal float FitButton(string name, string label, Action onClick, float right, float y, float minWidth, float maxWidth,
            Transform parent, RectTransform? row, string hint, ColorBlock colors, Color textColor)
        {
            GameObject go = NewObject(name, parent, active: false);
            Button button = NewButton(go, Paint(go, Skin.Panel5, Color.white), onClick, colors, true);
            Text text = AddText(NewObject(name + ".Text", go.transform, track: false), label, Skin.TextSize, textColor, TextAnchor.MiddleCenter);
            Stretch(text.gameObject);
            Place(go, 0f, y, maxWidth, 36f);
            go.SetActive(true);
            float width = Mathf.Clamp(Mathf.Ceil(text.preferredWidth) + 32f, minWidth, maxWidth);
            Place(go, right - width, y, width, 36f);
            Register(name, button, parent, right - width, y, width, 36f, onClick, row, hint, null);
            return right - width;
        }

        // 色块：值的颜色铺满，选中的那个套米白框。
        internal void Swatch(string name, Color color, string label, bool selected, Action onClick, float x, float y, float size,
            Transform parent, RectTransform row, string hint)
        {
            GameObject go = NewObject(name, parent, active: false);
            Place(go, x, y, size, size);
            Button button = NewButton(go, Paint(go, Skin.Panel5, color), onClick, Skin.PlainColors, true);
            if (label.Length > 0)
                Stretch(AddText(NewObject(name + ".Text", go.transform, track: false), label, Skin.SmallSize, Skin.IconBox, TextAnchor.MiddleCenter).gameObject);
            HitArea(go, size, size);
            if (selected) AddFrame(go, size, size, Skin.Frame, visible: true);
            Image frame = AddFrame(go, size + 8f, size + 8f, Skin.Accent);
            ((RectTransform)frame.transform).anchoredPosition = new Vector2(-10f, 10f);
            go.SetActive(true);
            Register(name, button, parent, x, y, size, size, onClick, row, hint, frame);
        }

        // 游戏的开关：64×20 的底，32 宽的滑块，开着靠右。
        internal void Toggle(string name, bool on, Action onClick, float x, float y, Transform parent, RectTransform row, string hint)
        {
            const float w = 64f, h = 20f;
            GameObject go = NewObject(name, parent, active: false);
            Place(go, x, y, w, h);
            Button button = NewButton(go, Paint(go, Skin.Panel5, on ? Skin.ToggleOn : Skin.ToggleOff), onClick, Skin.PlainColors, true);
            Box(name + ".Knob", Skin.Panel5, on ? Skin.KnobOn : Skin.KnobOff, on ? w - 32f : 0f, 0f, 32f, h, go.transform);
            HitArea(go, w, h);
            Image frame = AddFrame(go, w, h, Skin.Accent);
            go.SetActive(true);
            Register(name, button, parent, x, y, w, h, onClick, row, hint, frame);
        }

        // 游戏的选项：左箭头、值、右箭头。值是一段文字。
        internal void Option(string name, string value, Action previous, Action next, float x, float y, float boxWidth,
            Transform parent, RectTransform row, string hint)
        {
            Icon(name + ".Prev", Skin.OptionLeft, previous, x, y - 2f, 16f, 28f, Skin.ArrowColors, parent: parent, row: row, hint: hint);
            Box(name + ".Box", Skin.Panel5, Skin.Field, x + 24f, y, boxWidth, 32f, parent);
            Label(name + ".Value", value, Skin.TextSize, Skin.Text, x + 24f, y, boxWidth, 32f, TextAnchor.MiddleCenter, parent);
            Icon(name + ".Next", Skin.OptionRight, next, x + 32f + boxWidth, y - 2f, 16f, 28f, Skin.ArrowColors, parent: parent, row: row, hint: hint);
        }

        internal InputField Input(string name, string value, Action<string> onEndEdit, float x, float y, float w, float h,
            Action<string>? onChanged = null, Transform? parent = null, RectTransform? row = null, string hint = "",
            TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            GameObject go = NewObject(name, parent, active: false);
            Place(go, x, y, w, h);
            Image image = Paint(go, Skin.Panel5, Color.white);
            GameObject textGo = NewObject(name + ".Text", go.transform, track: false);
            Text text = AddText(textGo, value, Skin.TextSize, Skin.Text, anchor);
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            RectTransform textRect = (RectTransform)textGo.transform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(10f, 0f);
            textRect.offsetMax = new Vector2(-10f, 0f);
            InputField input = go.AddComponent<InputField>();
            input.targetGraphic = image;
            input.colors = Skin.FieldColors;
            input.navigation = new Navigation { mode = Navigation.Mode.None };
            input.textComponent = text;
            input.caretColor = Skin.Text;
            input.selectionColor = new Color(Skin.Accent.r, Skin.Accent.g, Skin.Accent.b, 0.35f);
            input.text = value;
            if (onChanged != null) input.onValueChanged.AddListener(v => onChanged(v));
            input.onEndEdit.AddListener(v => onEndEdit(input.wasCanceled ? value : v));
            Image frame = AddFrame(go, w, h, Skin.Accent);
            go.SetActive(true);
            Register(name, input, parent, x, y, w, h, null, row, hint, frame);
            return input;
        }

        // 官方 Mod 页那种卡片：9px 切角底，选中亮一级。图标和文字由调用方放进去。
        internal Button Card(string name, Action onClick, float x, float y, float w, float h, bool current, Transform parent, string hint = "")
        {
            GameObject go = NewObject(name, parent, active: false);
            Place(go, x, y, w, h);
            Button button = NewButton(go, Paint(go, Skin.Panel9, Color.white), onClick, current ? Skin.CurrentCardColors : Skin.CardColors, true);
            go.SetActive(true);
            Register(name, button, parent, x, y, w, h, onClick, null, hint, null);
            return button;
        }

        // 外框：焦点用醒目绿（FocusTarget.Frame），色块的"已选中"用米白。
        internal Image AddFrame(GameObject owner, float w, float h, Color color, bool visible = false)
        {
            Image frame = Box(owner.name + ".Frame", Skin.FocusFrame, color, -6f, 6f, w + 12f, h + 12f, owner.transform);
            frame.enabled = visible;
            return frame;
        }

        internal static void ScrollBy(RectTransform content, float delta)
        {
            ScrollRect scroll = content.GetComponentInParent<ScrollRect>();
            float max = Mathf.Max(0f, content.rect.height - scroll.viewport.rect.height);
            content.anchoredPosition = new Vector2(0f, Mathf.Clamp(content.anchoredPosition.y + delta, 0f, max));
        }

        // 能上下滚的一块：返回放内容的节点，内容加完后调 EndScroll 给出总高。滚动条照游戏的，4 宽，贴在右边。
        internal RectTransform Scroll(string name, float x, float y, float w, float h, Transform? parent = null)
        {
            RectTransform area = Node(name, x, y, w, h, parent);
            ScrollRect scroll = area.gameObject.AddComponent<ScrollRect>();

            GameObject viewportGo = NewObject(name + ".Viewport", area, track: false);
            Stretch(viewportGo);
            viewportGo.AddComponent<RectMask2D>();
            // 空白处也要接住滚轮。
            Paint(viewportGo, null, new Color(0f, 0f, 0f, 0f));
            RectTransform viewport = (RectTransform)viewportGo.transform;
            viewport.pivot = new Vector2(0f, 1f);

            GameObject contentGo = NewObject(name + ".Content", viewport, track: false);
            RectTransform content = (RectTransform)contentGo.transform;
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;
            origins[content] = origins[area];

            GameObject barGo = NewObject(name + ".Bar", area, track: false);
            Place(barGo, w + 8f, 0f, 4f, h);
            Paint(barGo, null, Skin.Line).raycastTarget = false;
            Scrollbar bar = barGo.AddComponent<Scrollbar>();
            GameObject slide = NewObject(name + ".Slide", barGo.transform, track: false);
            Stretch(slide);
            GameObject handleGo = NewObject(name + ".Handle", slide.transform, track: false);
            Stretch(handleGo);
            Image handle = Paint(handleGo, null, Skin.ScrollHandle);
            bar.handleRect = (RectTransform)handleGo.transform;
            bar.targetGraphic = handle;
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.transition = Selectable.Transition.None;
            bar.navigation = new Navigation { mode = Navigation.Mode.None };

            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = false;
            scroll.scrollSensitivity = ScrollSpeed;
            scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            scrolls.Add(scroll);
            return content;
        }

        internal void EndScroll(RectTransform content, float height)
        {
            content.sizeDelta = new Vector2(0f, height);
            ScrollRect scroll = content.GetComponentInParent<ScrollRect>();
            float max = Mathf.Max(0f, height - scroll.viewport.rect.height);
            float offset = scrollOffsets.TryGetValue(scroll.name, out float saved) ? Mathf.Clamp(saved, 0f, max) : 0f;
            content.anchoredPosition = new Vector2(0f, offset);
        }

        // 滚到让这个东西整个露出来，上下各留一点边。
        internal static void Reveal(RectTransform item)
        {
            ScrollRect? scroll = item.GetComponentInParent<ScrollRect>();
            if (scroll == null) return;
            const float margin = 12f;
            RectTransform content = scroll.content;
            float viewHeight = scroll.viewport.rect.height;
            Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, item);
            float shift = bounds.max.y > -margin ? bounds.max.y + margin
                : bounds.min.y < margin - viewHeight ? bounds.min.y + viewHeight - margin : 0f;
            if (shift == 0f) return;
            float max = Mathf.Max(0f, content.rect.height - viewHeight);
            content.anchoredPosition = new Vector2(0f, Mathf.Clamp(content.anchoredPosition.y - shift, 0f, max));
        }

        // 游戏的焦点标记：设置行垫一条跟行一样高的浅色底，左边一个醒目绿的小箭头；其他控件只在左边放箭头。
        internal void Mark(FocusTarget? target)
        {
            if (target == null)
            {
                if (arrow != null) arrow.gameObject.SetActive(false);
                if (cursor != null) cursor.gameObject.SetActive(false);
                return;
            }
            RectTransform anchor = target.Anchor;
            Rect rect = anchor.rect;
            arrow ??= MarkerImage("DTMAPI.FocusArrow", Skin.FocusArrow, Skin.Accent);
            if (target.IsRow)
            {
                cursor ??= MarkerImage("DTMAPI.FocusRow", Skin.Panel5, Skin.Cursor);
                cursor.transform.SetParent(anchor, false);
                cursor.transform.SetAsFirstSibling();
                PlaceMarker(cursor, RowBarLeft, 0f, rect.width - RowBarLeft, rect.height);
                cursor.gameObject.SetActive(true);
                arrow.transform.SetParent(anchor, false);
                PlaceMarker(arrow, RowBarLeft - 20f, -(rect.height - 20f) / 2f, 12f, 20f);
            }
            else
            {
                if (cursor != null) cursor.gameObject.SetActive(false);
                arrow.transform.SetParent(anchor, false);
                PlaceMarker(arrow, -20f, -(rect.height - 20f) / 2f, 12f, 20f);
            }
            arrow.transform.SetAsLastSibling();
            arrow.gameObject.SetActive(true);
        }

        internal FocusTarget? Find(string? name) => name == null ? null : Targets.Find(target => target.Name == name);

        // 游戏的箭头用的浮动材质在我们这块画布上画不出来，这里用静止的箭头。
        private Image MarkerImage(string name, Sprite? sprite, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(Root, false);
            Image image = Paint(go, sprite, color);
            image.raycastTarget = false;
            return image;
        }

        private static void PlaceMarker(Image marker, float x, float y, float w, float h) => Place(marker.gameObject, x, y, w, h);

        private FocusTarget Register(string name, Selectable control, Transform? parent, float x, float y, float w, float h,
            Action? action, RectTransform? row, string hint, Image? frame)
        {
            Vector2 origin = OriginOf(parent);
            // 设置行里的控件，上下移动按整行的横向范围算。
            float laneLeft = row != null ? OriginOf(row).x : origin.x + x;
            float laneRight = row != null ? laneLeft + row.rect.width : origin.x + x + w;
            var target = new FocusTarget(name, control, origin.x + x + w / 2f, origin.y + y - h / 2f, h, laneLeft, laneRight, action,
                row ?? (RectTransform)control.transform, row != null, hint, frame);
            LowestY = Math.Min(LowestY, target.Y);
            Targets.Add(target);
            return target;
        }

        private Vector2 OriginOf(Transform? parent) =>
            parent == null || parent == Root ? Vector2.zero : origins.TryGetValue(parent, out Vector2 origin) ? origin : Vector2.zero;

        private static Button NewButton(GameObject go, Image graphic, Action onClick, ColorBlock colors, bool enabled)
        {
            Button button = go.AddComponent<Button>();
            button.targetGraphic = graphic;
            button.transition = Selectable.Transition.ColorTint;
            button.colors = colors;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.interactable = enabled;
            button.onClick.AddListener(() => onClick());
            return button;
        }

        // 小控件的点击范围放大到至少 40×40，透明，不挡别的。
        private static void HitArea(GameObject owner, float w, float h)
        {
            if (w >= 40f && h >= 40f) return;
            var go = new GameObject(owner.name + ".Hit", typeof(RectTransform));
            go.transform.SetParent(owner.transform, false);
            float hw = Math.Max(w, 40f), hh = Math.Max(h, 40f);
            Place(go, (w - hw) / 2f, (hh - h) / 2f, hw, hh);
            go.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0f);
        }

        private GameObject NewObject(string name, Transform? parent, bool track = true, bool active = true)
        {
            var go = new GameObject(name, typeof(RectTransform));
            if (!active) go.SetActive(false);
            go.transform.SetParent(parent != null ? parent : Root, false);
            // 只登记最外层：销毁父节点时子节点跟着销毁。
            if (track && (parent == null || parent == Root)) created.Add(go);
            return go;
        }

        private static Image Paint(GameObject go, Sprite? sprite, Color color)
        {
            Image image = go.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            // 游戏的贴图是 8 像素一单位的小图，切片时乘 0.125，跟画布的每单位 4 像素配合。
            image.pixelsPerUnitMultiplier = 0.125f;
            if (sprite != null && sprite.border != Vector4.zero) image.type = Image.Type.Sliced;
            return image;
        }

        // 字先设成游戏的像素字体，再挂 FontHandle：游戏按语言和"使用像素字体"换字，跟它自己的文字一样。
        private static Text AddText(GameObject go, string value, int size, Color color, TextAnchor anchor)
        {
            Text text = go.AddComponent<Text>();
            text.font = Skin.Font;
            text.fontSize = size;
            text.color = color;
            text.alignment = anchor;
            text.raycastTarget = false;
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.text = value;
            go.AddComponent<FontHandle>();
            return text;
        }

        private static void Place(GameObject go, float x, float y, float w, float h)
        {
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(w, h);
        }

        internal static void Stretch(GameObject go)
        {
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }
}
