using System;
using DolocTown;
using DolocTown.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static DTMAPI.ModPage.ModEntry;

namespace DTMAPI.ModPage;

// 格子上方的一行：搜索框、来源、标签、排序、格子大小。跳页的输入框放在原版翻页条的页码位置。
internal sealed class PageToolbar
{
    internal const float Height = 44;
    private const float Gap = 8;
    private readonly PageWidgets ui;
    private readonly ModGridPage page;
    private RectTransform Root = null!;
    internal InputField Search { get; private set; } = null!;
    private InputField jump = null!;
    private readonly Text nativePageText;
    private Button source = null!, tag = null!, order = null!, size = null!;
    private RectTransform? choices;
    private Button? menuOwner;
    private int endEditFrame = -1;
    private bool jumpFocused;
    internal bool Editing => Search.isFocused || jump.isFocused || endEditFrame == Time.frameCount;
    internal bool MenuOpen => choices != null;
    private string PageText => page.PageCount == 0 ? "" : "- " + (page.PageIndex + 1) + "/" + page.PageCount + " -";

    internal PageToolbar(PageWidgets ui, PageInfo pager, ModGridPage page)
    {
        this.ui = ui;
        this.page = page;
        nativePageText = Traverse.Create(pager).Field<Text>("pageInfo").Value;
    }

    internal void Open(Transform area, PageInfo pager)
    {
        Root = PageWidgets.Box("Mod tools", area, 0, 0, 736, Height);
        Root.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        Search = ui.Input(Root, T("search"), 0, 0, 224, Height, TextAnchor.MiddleLeft);
        Search.onValueChanged.AddListener(_ => PageHooks.Run("Search", () => { CloseMenu(); page.Refresh(); }));
        Search.onEndEdit.AddListener(_ => PageHooks.Run("EndSearch", FinishEdit));
        source = Choice(112, () => page.SourceLabels, () => page.Source, page.SetSource);
        tag = Choice(112, () => page.TagLabels, () => page.TagIndex, page.SetTag);
        order = Choice(124, () => page.OrderLabels, () => (int)page.Order, page.SetOrder);
        size = Choice(150, () => page.SizeLabels, () => Columns - 4, page.SetSize);

        nativePageText.enabled = false;
        float width = ((RectTransform)pager.transform).rect.width;
        jump = ui.Input(pager.transform, "", (width - 180) / 2, 2, 180, 44, TextAnchor.MiddleCenter);
        jump.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        jump.textComponent.fontSize = nativePageText.fontSize;
        jump.textComponent.color = nativePageText.color;
        jump.onEndEdit.AddListener(value => PageHooks.Run("EndPageNumber", () =>
        {
            if (!jump.wasCanceled && !DolocAPI.UserInput.BaseIsCancelPressed && int.TryParse(value.Trim(), out int target)) page.Jump(target);
            jump.SetTextWithoutNotify(PageText);
            FinishEdit();
        }));
    }

    private void FinishEdit()
    {
        endEditFrame = Time.frameCount;
        if (!EventSystem.current.alreadySelecting)
            page.FocusGrid();
    }

    private Button Choice(float width, Func<string[]> labels, Func<int> index, Action<int> choose)
    {
        Button control = null!;
        control = ui.Button(Root, "", 0, 0, width, Height, () =>
        {
            bool wasOpen = choices != null && menuOwner == control;
            CloseMenu();
            if (wasOpen) return;
            string[] items = labels();
            int rows = Math.Min(10, items.Length);
            int cols = (items.Length + rows - 1) / rows;
            float menuWidth = Mathf.Min(Root.rect.width / cols, Mathf.Max(190, width));
            float x = ((RectTransform)control.transform).anchoredPosition.x;
            choices = PageWidgets.Box("Choices", Root, Mathf.Min(x, Root.rect.width - cols * menuWidth), Height + 4, cols * menuWidth, rows * Height);
            ui.Row(choices).color = new Color(ui.RowColor.r, ui.RowColor.g, ui.RowColor.b, 1);
            menuOwner = control;
            var options = new Button[items.Length];
            for (int i = 0; i < items.Length; i++)
            {
                int item = i;
                options[i] = ui.Button(choices, items[i], i / rows * menuWidth, i % rows * Height, menuWidth, Height, () =>
                {
                    CloseMenu();
                    choose(item);
                    control.Select();
                }, "ChooseOption");
            }
            for (int i = 0; i < options.Length; i++)
            {
                options[i].navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnUp = i % rows > 0 ? options[i - 1] : null,
                    selectOnDown = i % rows < rows - 1 && i + 1 < options.Length ? options[i + 1] : null,
                    selectOnLeft = i >= rows ? options[i - rows] : null,
                    selectOnRight = i + rows < options.Length ? options[i + rows] : null
                };
            }
            options[index()].Select();
        }, "OpenChoices");
        return control;
    }

    internal void CloseTagMenu()
    {
        if (menuOwner == tag) CloseMenu();
    }

    internal void CloseMenu(bool focusOwner = true)
    {
        if (choices == null) return;
        choices.gameObject.SetActive(false);
        UnityEngine.Object.Destroy(choices.gameObject);
        choices = null;
        if (focusOwner) menuOwner!.Select();
    }

    private static void Caption(Button button, string caption) => PageWidgets.Fit(button.GetComponentInChildren<Text>(), caption + " ▾");

    // 从右往左排，剩下的宽度都给搜索框。没有标签可选时不显示标签一项。
    internal void Refresh()
    {
        Caption(source, page.SourceLabels[page.Source]);
        tag.gameObject.SetActive(page.HasTags);
        if (page.HasTags) Caption(tag, page.TagLabels[page.TagIndex]);
        Caption(order, page.OrderLabels[(int)page.Order]);
        Caption(size, page.SizeLabels[Columns - 4]);
        float right = Root.rect.width;
        foreach (var control in new[] { size, order, tag, source })
        {
            if (!control.gameObject.activeSelf) continue;
            var rect = (RectTransform)control.transform;
            rect.anchoredPosition = new Vector2(right - rect.sizeDelta.x, 0);
            right -= rect.sizeDelta.x + Gap;
        }
        ((RectTransform)Search.transform).sizeDelta = new Vector2(right, Height);
        if (!jump.isFocused) jump.SetTextWithoutNotify(PageText);
    }

    // 点进页码框时清空，方便直接输入页码。
    internal void Tick()
    {
        if (choices != null)
        {
            var focus = EventSystem.current.currentSelectedGameObject;
            if (focus != menuOwner!.gameObject && (focus == null || !focus.transform.IsChildOf(choices)))
                CloseMenu(focusOwner: false);
        }
        if (DolocAPI.UserInput.DeviceType != DolocInputDeviceType.KeyboardMouse && DolocAPI.UserInput.BaseIsCancelPressed)
        {
            if (Search.isFocused) Search.DeactivateInputField();
            else if (jump.isFocused) jump.DeactivateInputField();
        }
        if (jump.isFocused && !jumpFocused) jump.SetTextWithoutNotify("");
        jumpFocused = jump.isFocused;
    }

    internal void LinkToGrid(Selectable? cell)
    {
        Link(Search, null, source);
        Link(source, Search, page.HasTags ? tag : order);
        if (page.HasTags) Link(tag, source, order);
        Link(order, page.HasTags ? tag : source, size);
        Link(size, order, null);

        void Link(Selectable control, Selectable? left, Selectable? right)
        {
            control.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit, selectOnLeft = left, selectOnRight = right, selectOnDown = cell
            };
        }
    }

    internal void Focus() => source.Select();

    internal void Close()
    {
        nativePageText.enabled = true;
        if (jump != null)
        {
            jump.onEndEdit.RemoveAllListeners();
            UnityEngine.Object.Destroy(jump.gameObject);
        }
        if (Search != null) Search.onEndEdit.RemoveAllListeners();
        if (Root != null) UnityEngine.Object.Destroy(Root.gameObject);
    }
}
