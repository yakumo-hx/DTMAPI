using System;
using DolocTown.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DTMAPI.ModPage;

// 页面上的控件都用原版 Mod 行（ModSlot）的贴图、配色和字体来画。
internal sealed class PageWidgets
{
    internal static readonly Color Muted = new Color32(185, 195, 211, 255);
    internal readonly Color RowColor, RowHighlight, FrameColor, FrameHighlight;
    private readonly Font font;
    private readonly Image row, frame, lampOff, lampOn, steam;

    internal PageWidgets(ModSlot slot, Font font)
    {
        this.font = font;
        row = slot.GetComponent<Image>();
        frame = slot.transform.Find("icon").GetComponent<Image>();
        lampOff = slot.transform.Find("buttons/switch").GetComponent<Image>();
        lampOn = slot.transform.Find("buttons/enable").GetComponent<Image>();
        steam = slot.transform.Find("workshop").GetComponent<Image>();
        var colors = Traverse.Create(slot);
        RowColor = colors.Field<Color>("normalBgColor").Value;
        RowHighlight = colors.Field<Color>("highlightedBgColor").Value;
        FrameColor = colors.Field<Color>("normalIconColor").Value;
        FrameHighlight = colors.Field<Color>("highlightedIconColor").Value;
    }

    internal static RectTransform Box(string name, Transform parent, float x, float y, float width, float height)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
        return rect;
    }

    private static void Stretch(Graphic graphic, float padding)
    {
        var rect = graphic.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(padding, 0);
        rect.offsetMax = new Vector2(-padding, 0);
    }

    private static Image Copy(Image source, RectTransform rect, Color color)
    {
        var image = rect.gameObject.AddComponent<Image>();
        image.sprite = source.sprite;
        image.type = source.type;
        image.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier;
        image.material = source.material;
        image.color = color;
        return image;
    }

    internal Image Row(RectTransform rect) => Copy(row, rect, RowColor);
    internal Image Frame(RectTransform rect) => Copy(frame, rect, FrameColor);
    internal Image LampOff(RectTransform rect) => Copy(lampOff, rect, lampOff.color);
    internal Image LampOn(RectTransform rect) => Copy(lampOn, rect, lampOn.color);
    internal Image Steam(RectTransform rect) => Copy(steam, rect, steam.color);

    internal Text Label(Transform parent, string value, float x, float y, float width, float height, int size)
    {
        var text = Box("Label", parent, x, y, width, height).gameObject.AddComponent<Text>();
        text.font = font;
        text.fontSize = size;
        text.color = Color.white;
        text.alignment = TextAnchor.MiddleCenter;
        text.supportRichText = false;
        text.raycastTarget = false;
        text.text = value;
        return text;
    }

    // 平时是原版行的底色，鼠标停上去或选中时是原版行的高亮色。
    private void Tint(Selectable control, Image background)
    {
        background.color = RowHighlight;
        control.targetGraphic = background;
        var colors = control.colors;
        colors.normalColor = new Color(RowColor.r / RowHighlight.r, RowColor.g / RowHighlight.g, RowColor.b / RowHighlight.b, RowColor.a / RowHighlight.a);
        colors.highlightedColor = colors.selectedColor = colors.pressedColor = Color.white;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0f;
        control.colors = colors;
    }

    // 一行放不下时缩小字号，不折行。
    internal static void Fit(Text text, string value)
    {
        text.fontSize = 20;
        text.text = value;
        float room = text.rectTransform.rect.width;
        if (text.preferredWidth > room) text.fontSize = Mathf.Max(13, (int)(20 * room / text.preferredWidth));
    }

    internal Button Button(Transform parent, string label, float x, float y, float width, float height, Action click, string callback)
    {
        var rect = Box(label, parent, x, y, width, height);
        var button = rect.gameObject.AddComponent<Button>();
        Tint(button, Row(rect));
        button.onClick.AddListener(() => PageHooks.Run(callback, click));
        var text = Label(rect, "", 6, 0, width - 12, height, 20);
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        Stretch(text, 6);
        Fit(text, label);
        return button;
    }

    internal InputField Input(Transform parent, string hint, float x, float y, float width, float height, TextAnchor anchor)
    {
        var rect = Box("Input", parent, x, y, width, height);
        var input = rect.gameObject.AddComponent<PageInput>();
        input.shouldActivateOnSelect = false;
        input.navigation = new Navigation { mode = Navigation.Mode.Explicit };
        Tint(input, Row(rect));
        var text = Label(rect, "", 10, 0, width - 20, height, 20);
        text.alignment = anchor;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        Stretch(text, 10);
        input.textComponent = text;
        var placeholder = Label(rect, hint, 10, 0, width - 20, height, 18);
        placeholder.alignment = anchor;
        placeholder.color = Muted;
        Stretch(placeholder, 10);
        input.placeholder = placeholder;
        input.lineType = InputField.LineType.SingleLine;
        return input;
    }
}

internal sealed class GridButton : Button
{
    internal Action Focused = null!;
    internal Action Submit = null!;
    internal Action<MoveDirection> Step = null!;
    public override void OnSelect(BaseEventData data) { base.OnSelect(data); Focused(); }
    public override void OnSubmit(BaseEventData data) => Submit();
    public override void OnMove(AxisEventData data) { Step(data.moveDir); data.Use(); }
}

internal sealed class PageInput : InputField
{
    public override void OnMove(AxisEventData data)
    {
        if (isFocused) data.Use();
        else base.OnMove(data);
    }

    public override void OnSubmit(BaseEventData data)
    {
        if (!isFocused) base.OnSubmit(data);
        else if (DolocAPI.UserInput.DeviceType != DolocTown.DolocInputDeviceType.KeyboardMouse) DeactivateInputField();
    }
}
