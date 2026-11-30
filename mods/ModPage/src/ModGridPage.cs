using System;
using System.Collections.Generic;
using System.Linq;
using DolocTown;
using DolocTown.Config;
using DolocTown.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using static DTMAPI.ModPage.ModEntry;
using Object = UnityEngine.Object;

namespace DTMAPI.ModPage;

internal sealed class ModGridPage
{
    // 工具条占格子区最上面一行，下面是格子。
    private const float GridTop = PageToolbar.Height + 8, GridHeight = 768 - GridTop;
    private static readonly Func<ModUiState, float, Action, bool> HoldLast = Hold("ContinuouslyPressLast");
    private static readonly Func<ModUiState, float, Action, bool> HoldNext = Hold("ContinuouslyPressNext");
    private readonly ModPanel panel;
    private readonly ModViewer viewer;
    private readonly PageInfo pager;
    private readonly UnityEvent<int> previousPageClick, nextPageClick;
    private readonly Transform slots;
    private readonly List<GridCell> cells = new List<GridCell>();
    private readonly PageWidgets ui;
    private RectTransform grid = null!;
    private PageToolbar toolbar = null!;
    private List<ModInfo> results = new List<ModInfo>();
    private int selected;
    private static BrowseOrder order = BrowseOrder.Priority;
    // state 是原版顶部页签的序号：0 已启用，1 未启用，2 全部。
    private static int state = 2, source;
    private static string tag = "";
    private readonly WorkshopTags tags;
    private string[] tagKeys = Array.Empty<string>();
    private string[] tagLabels = Array.Empty<string>();
    internal int TagIndex => Array.IndexOf(tagKeys, tag) + 1;
    internal string[] TagLabels => new[] { T("allTags") }.Concat(tagLabels).ToArray();
    internal bool HasTags => tagKeys.Length > 0;
    internal BrowseOrder Order => order;
    internal int Source => source;
    internal int PageCount => (results.Count + Capacity - 1) / Capacity;
    internal int PageIndex => selected / Capacity;
    private int Capacity => Columns * Columns;
    internal ModInfo? Selected => results.Count == 0 ? null : results[selected];
    private string Query => toolbar.Search.text.Trim();
    private bool CanMove => Order == BrowseOrder.Priority && Query.Length == 0 && Source == 0 && TagIndex == 0;
    internal string[] SourceLabels => new[] { T("allSources"), T("local"), T("workshop") };
    internal string[] OrderLabels => new[] { T("ascending"), T("descending"), T("priority") };
    internal string[] SizeLabels => new[] { T("large"), T("medium"), T("small") };

    internal ModGridPage(ModPanel panel)
    {
        this.panel = panel;
        tags = new WorkshopTags(() => PageHooks.Run("WorkshopTags", TagsChanged));
        viewer = panel.modViewer;
        slots = panel.slots[0].transform.parent;
        var list = slots.parent;
        list.Find("ui_element_empty_info").GetComponent<Text>().raycastTarget = false;
        pager = list.Find("ui_element_page_info").GetComponent<PageInfo>();
        previousPageClick = pager.leftButton.onClick;
        nextPageClick = pager.rightButton.onClick;
        ui = new PageWidgets(panel.slots[0], list.Find("title").GetComponent<Text>().font);
    }

    private static Func<ModUiState, float, Action, bool> Hold(string method) =>
        AccessTools.MethodDelegate<Func<ModUiState, float, Action, bool>>(AccessTools.Method(typeof(ModUiState), method));

    // tab 是原版刚选中的页签。跟这次运行里记住的不一样时，下一帧切过去。
    internal void Open(int tab)
    {
        grid = PageWidgets.Box("Mod grid", slots, 0, GridTop, 736, GridHeight);
        grid.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        toolbar = new PageToolbar(ui, pager, this);
        toolbar.Open(slots, pager);
        pager.leftButton.onClick = new UnityEvent<int>();
        pager.rightButton.onClick = new UnityEvent<int>();
        pager.BindChangePageAction(() => PageHooks.Run("PreviousPage", () => Turn(-1)), () => PageHooks.Run("NextPage", () => Turn(1)));
        CreateCells();
        TagsChanged();
        FocusGrid();
        tags.Open();
        if (tab != state) DolocAPI.DelayFrame(() =>
        {
            if (PageHooks.Page == this) panel.subMenu.FireClick(state, true);
        });
    }

    internal void SetState(int tab)
    {
        state = tab;
        toolbar.CloseMenu();
        Refresh();
        // 原版在选中页签的回调里还持有 EventSystem 的选择锁。
        DolocAPI.DelayFrame(() =>
        {
            if (PageHooks.Page == this) PageHooks.Run("FocusAfterTab", FocusGrid);
        });
    }

    private void TagsChanged()
    {
        var keys = tags.Keys;
        if (!keys.SequenceEqual(tagKeys)) toolbar.CloseTagMenu();
        tagKeys = keys;
        var names = tagKeys.Select(tags.Name).ToArray();
        var duplicates = new HashSet<string>(names.GroupBy(name => name).Where(group => group.Count() > 1).Select(group => group.Key));
        tagLabels = names.Select((name, i) => duplicates.Contains(name) ? name + " (" + tagKeys[i] + ")" : name).ToArray();
        if (TagIndex == 0) tag = "";
        Refresh(Selected);
    }

    internal void SetTag(int value)
    {
        tag = value == 0 ? "" : tagKeys[value - 1];
        Refresh();
    }

    private void CreateCells()
    {
        foreach (var cell in cells)
        {
            cell.Button.gameObject.SetActive(false);
            Object.Destroy(cell.Button.gameObject);
        }
        cells.Clear();
        for (int i = 0; i < Capacity; i++) cells.Add(new GridCell(ui, grid, i, Columns, GridHeight, this));
    }

    internal void Refresh(ModInfo? keep = null)
    {
        IEnumerable<ModInfo> mods = DolocAPI.modManager.SortedModInfos;
        if (state != 2) mods = mods.Where(mod => mod.enabled == (state == 0));
        if (Source != 0) mods = mods.Where(mod => (mod.source == ModSourceType.Local) == (Source == 1));
        if (TagIndex > 0) mods = mods.Where(mod => tags.Matches(mod.workshopId, tag));
        results = ModSearch.Order(mods, Query, Order, m => m.title, m => m.author, m => m.id,
            m => m.workshopId == 0 ? "" : m.workshopId.ToString());
        int index = keep == null ? 0 : results.IndexOf(keep);
        selected = index >= 0 ? index : Mathf.Clamp(selected, 0, Math.Max(0, results.Count - 1));
        Draw();
    }

    private void Draw()
    {
        int start = PageIndex * Capacity;
        for (int i = 0; i < cells.Count; i++)
        {
            bool visible = start + i < results.Count;
            cells[i].Button.gameObject.SetActive(visible);
            if (visible) cells[i].Render(results[start + i]);
        }
        panel.SetTitle(DolocConfig.Tables.TbModMenu.DataList[state].Title + "  ·  " + results.Count);
        panel.SetEmpty(results.Count == 0);
        pager.SetPage(PageIndex, PageCount);
        toolbar.Refresh();
        Detail();
    }

    internal void Detail()
    {
        for (int i = 0; i < cells.Count; i++) cells[i].Highlight(i == selected % Capacity);
        var mod = Selected;
        toolbar.LinkToGrid(mod == null ? null : cells[selected % Capacity].Button);
        if (mod == null) return;
        DolocAPI.modManager.TryGetResolvedLocalModUploadPlan(mod, out var plan);
        Render(mod, plan);
        if (mod.source == ModSourceType.Local && plan == null)
            DolocAPI.modManager.ResolveLocalModUploadPlan(mod, updated =>
            {
                if (PageHooks.Page == this && Selected == mod) PageHooks.Run("UploadPlan", () => Render(mod, updated));
            });
    }

    private void Render(ModInfo mod, WorkshopUploadPlan? plan)
    {
        var data = new ModData(mod, plan);
        data.canMoveUp &= CanMove;
        data.canMoveDown &= CanMove;
        viewer.Render(data);
        // 空列表本来就有并排的「打开目录」和「工坊」两个原版按钮。
        bool workshop = mod.source == ModSourceType.Workshop;
        viewer.openLocalRootButton.transform.parent.GetComponent<ModFunctionButtonGroup>().SetVisibleAndInteractable(workshop);
        if (workshop)
            viewer.workshopButton.transform.parent.GetComponent<ModFunctionButtonGroup>().SetVisibleAndInteractable(false);
        viewer.RebuildLayout();
        viewer.scrollRect.verticalNormalizedPosition = 1;
        viewer.RefreshNavigation();
        // 在右栏按左，回到左边选中的那一格。
        var cell = cells[selected % Capacity].Button;
        foreach (var button in new[] { viewer.switchButton, viewer.openLocalButton, viewer.workshopButton, viewer.workshopHomepageButton })
        {
            var navigation = button.button.navigation;
            navigation.selectOnLeft = cell;
            button.button.navigation = navigation;
        }
    }

    internal void SelectSlot(int slot)
    {
        int index = PageIndex * Capacity + slot;
        if (selected == index || index >= results.Count) return;
        selected = index;
        Detail();
    }

    internal void FocusSlot(int slot)
    {
        SelectSlot(slot);
        cells[slot].Button.Select();
    }

    internal void FocusSwitch() => viewer.switchButton.Select();

    internal void FocusGrid()
    {
        if (Selected != null) FocusSlot(selected % Capacity);
        else toolbar.Focus();
    }

    private void SelectIndex(int index, bool focus = true)
    {
        int oldPage = PageIndex;
        selected = index;
        if (oldPage != PageIndex) Draw();
        else Detail();
        if (focus) FocusGrid();
    }

    // 最右一列再往右进右栏，最上一行再往上进工具条，最下一行再往下翻到下一页。
    internal void Navigate(MoveDirection dir)
    {
        if (results.Count == 0) return;
        int slot = selected % Capacity, last = results.Count - 1;
        if (dir == MoveDirection.Left && slot % Columns > 0) SelectIndex(selected - 1);
        else if (dir == MoveDirection.Right && slot % Columns < Columns - 1 && selected < last) SelectIndex(selected + 1);
        else if (dir == MoveDirection.Right) FocusSwitch();
        else if (dir == MoveDirection.Up && slot >= Columns) SelectIndex(selected - Columns);
        else if (dir == MoveDirection.Up) toolbar.Focus();
        else if (dir == MoveDirection.Down && selected + Columns <= last) SelectIndex(selected + Columns);
        else if (dir == MoveDirection.Down && selected / Columns < last / Columns) SelectIndex(last);
    }

    internal void Turn(int direction)
    {
        if (PageCount == 0) return;
        int target = (PageIndex + direction + PageCount) % PageCount;
        SelectIndex(Math.Min(target * Capacity + selected % Capacity, results.Count - 1));
    }

    internal void Jump(int page)
    {
        if (PageCount > 0) SelectIndex((Mathf.Clamp(page, 1, PageCount) - 1) * Capacity, focus: false);
    }

    internal void SetSource(int value) { source = value; Refresh(); }
    internal void SetOrder(int value) { order = (BrowseOrder)value; Refresh(); }
    internal void SetSize(int value)
    {
        var keep = Selected;
        SaveSize(Sizes[value]);
        CreateCells();
        Refresh(keep);
    }

    internal void Toggle()
    {
        var mod = Selected;
        if (mod == null) return;
        bool fromSwitch = viewer.switchButton.IsSelected;
        DolocAPI.modManager.ToggleModEnabled(mod);
        Refresh(mod);
        if (!fromSwitch || Selected == null) FocusGrid();
    }

    internal void Move(int direction)
    {
        var mod = Selected;
        if (mod == null || !CanMove || !mod.enabled) return;
        if (direction < 0) DolocAPI.modManager.MovePrev(mod);
        else DolocAPI.modManager.MoveNext(mod);
        Refresh(mod);
    }

    internal void ReadInput(ModUiState owner, float deltaTime)
    {
        // 游戏窗口失去焦点时，原版会停用 EventSystem（GameManager.OnApplicationFocus）。
        if (EventSystem.current == null) return;
        var input = DolocAPI.UserInput;
        toolbar.Tick();
        if (toolbar.Editing) return;
        if (EventSystem.current.currentSelectedGameObject == null && input.BaseMove != Vector2.zero)
        {
            DolocAPI.DelayFrame(() => PageHooks.Run("RecoverFocus", () =>
            {
                if (PageHooks.Page != this || EventSystem.current.currentSelectedGameObject != null) return;
                toolbar.CloseMenu();
                FocusGrid();
            }));
            return;
        }
        // 跟原版一样：按住 Q 或 E 连续翻页，Z 和 X 切换顶部页签。
        if (!toolbar.MenuOpen && (HoldLast(owner, deltaTime, () => Turn(-1)) || HoldNext(owner, deltaTime, () => Turn(1)))) return;
        if (input.BaseIsCancelPressed)
        {
            if (toolbar.MenuOpen) toolbar.CloseMenu();
            else if (Selected != null && cells[selected % Capacity].Button.gameObject != EventSystem.current.currentSelectedGameObject) FocusGrid();
            else panel.FireClickCloseButton();
        }
        else if (input.BasePageUpPressed) panel.subMenu.FireClickLeft();
        else if (input.BasePageDownPressed) panel.subMenu.FireClickRight();
        else if (Gamepad.current?.buttonWest.wasPressedThisFrame == true && Selected != null &&
            EventSystem.current.currentSelectedGameObject == cells[selected % Capacity].Button.gameObject)
            Toggle();
        if (input.BaseScrollDir.y != 0) viewer.scrollRect.verticalNormalizedPosition =
            Mathf.Clamp01(viewer.scrollRect.verticalNormalizedPosition + input.BaseScrollDir.y * viewer.moveDelta);
    }

    internal void Close()
    {
        tags.Dispose();
        pager.leftButton.onClick = previousPageClick;
        pager.rightButton.onClick = nextPageClick;
        pager.SetPage(panel.currentPageIndex, panel.totalPageCount);
        panel.SetEmpty(panel.totalCapacity == 0);
        if (toolbar != null) toolbar.Close();
        if (grid != null) Object.Destroy(grid.gameObject);
    }
}
