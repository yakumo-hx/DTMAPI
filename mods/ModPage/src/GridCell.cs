using DolocTown.Config;
using UnityEngine;
using UnityEngine.UI;

namespace DTMAPI.ModPage;

// 一格：原版的行底色和图标框，左上角是原版的启用灯，右上角是原版的 Steam 角标。
internal sealed class GridCell
{
    internal readonly GridButton Button;
    private readonly PageWidgets ui;
    private readonly Image background, frame, icon, lit;
    private readonly GameObject steam;
    private readonly Text name, initial;

    internal GridCell(PageWidgets ui, Transform parent, int slot, int columns, float gridHeight, ModGridPage page)
    {
        this.ui = ui;
        float pitchX = 736f / columns, pitchY = gridHeight / columns;
        float width = pitchX - 8, height = pitchY - 8;
        var rect = PageWidgets.Box("Mod", parent, slot % columns * pitchX + 4, slot / columns * pitchY + 4, width, height);
        background = ui.Row(rect);
        Button = rect.gameObject.AddComponent<GridButton>();
        Button.targetGraphic = background;
        Button.transition = Selectable.Transition.None;
        Button.Focused = () => PageHooks.Run("SelectSlot", () => page.SelectSlot(slot));
        Button.onClick.AddListener(() => PageHooks.Run("ClickSlot", () => page.FocusSlot(slot)));
        Button.Submit = () => PageHooks.Run("SubmitSlot", page.FocusSwitch);
        Button.Step = dir => PageHooks.Run("Navigate", () => page.Navigate(dir));

        float side = columns == 4 ? 112 : columns == 5 ? 88 : 68;
        var frameRect = PageWidgets.Box("Icon", rect, (width - side) / 2, 6, side, side);
        frame = ui.Frame(frameRect);
        frame.raycastTarget = false;
        icon = PageWidgets.Box("Image", frameRect, 0, 0, side, side).gameObject.AddComponent<Image>();
        icon.raycastTarget = false;
        icon.preserveAspect = true;
        initial = ui.Label(frameRect, "", 0, 0, side, side, (int)(side * .48f));
        name = ui.Label(rect, "", 4, side + 8, width - 8, height - side - 10, columns == 4 ? 18 : columns == 5 ? 16 : 15);

        float lamp = columns == 4 ? 40 : columns == 5 ? 36 : 30;
        var lampRect = PageWidgets.Box("Enabled", rect, 2, 2, lamp, lamp);
        var toggle = lampRect.gameObject.AddComponent<Button>();
        toggle.targetGraphic = ui.LampOff(lampRect);
        toggle.navigation = new Navigation { mode = Navigation.Mode.None };
        toggle.onClick.AddListener(() => PageHooks.Run("ToggleSlot", () => { page.FocusSlot(slot); page.Toggle(); }));
        lit = ui.LampOn(PageWidgets.Box("On", lampRect, 0, 0, lamp, lamp));
        lit.raycastTarget = false;

        float badge = columns == 4 ? 32 : columns == 5 ? 28 : 24;
        var steamImage = ui.Steam(PageWidgets.Box("Workshop", rect, width - badge - 2, 2, badge, badge));
        steamImage.raycastTarget = false;
        steam = steamImage.gameObject;
    }

    internal void Render(ModInfo mod)
    {
        icon.sprite = mod.icon;
        icon.enabled = mod.icon != null;
        initial.text = mod.icon == null && mod.title.Length > 0 ? mod.title.Substring(0, 1) : "";
        name.text = mod.title;
        name.color = mod.enabled ? Color.white : PageWidgets.Muted;
        lit.enabled = mod.enabled;
        steam.SetActive(mod.source == ModSourceType.Workshop);
    }

    internal void Highlight(bool selected)
    {
        background.color = selected ? ui.RowHighlight : ui.RowColor;
        frame.color = selected ? ui.FrameHighlight : ui.FrameColor;
    }
}
