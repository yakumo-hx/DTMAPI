using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using static DTMAPI.DebugConsole.ConsoleSkin;
using Object = UnityEngine.Object;

namespace DTMAPI.DebugConsole
{
    internal sealed partial class DebugConsoleUi
    {
        private string Category(string id) => T(id == "" ? "debug.items.categoryAll" : "debug.category." + id);
        private string Source(string id) => id switch {
            "" => T("debug.items.sourceAll"), "__base" => T("debug.items.sourceBase"), "__mods" => T("debug.items.sourceMods"),
            _ => entries.FirstOrDefault(e => e.Source?.Id == id)?.Source?.DisplayName ?? id
        };
        private string State(AnimalState state) => T("debug.animal.state." + state.ToString().ToLowerInvariant());

        internal void RefreshCatalog()
        {
            if (!IsOpen) return;
            HideTip();
            Clear(filters);
            filters.sizeDelta = new Vector2(catalogWidth, 0);
            Clear(cards);
            var sourceRect = Box(filters, "Source", catalogWidth * .59f + Gutter, -46, catalogWidth * .41f - Gutter, 0);
            var sourceFlow = new ConsoleFlow(skin, sourceRect);
            sourceFlow.Add(T("debug.items.sourceColumn") + " ▾", ToggleSources, true);
            float selectedHeight = 0;
            if (source.Length > 0)
            {
                var selected = Scroll(filters, "Selected source", 0, 0, catalogWidth, 0);
                new ConsoleFlow(skin, selected, Gutter).Add(Source(source), ToggleSources, true);
                selectedHeight = Mathf.Min(selected.sizeDelta.y, height / 5);
                ((RectTransform)selected.parent).sizeDelta = new Vector2(catalogWidth, selectedHeight);
            }
            var matches = entries.Where(e => e.Matches(source, category, query)).ToList();
            bodyTop = 56 + selectedHeight;
            bodyBottom = height - 231;
            float bodyHeight = Mathf.Max(40, bodyBottom - bodyTop);
            var categories = new[] { "", "__mods" }.Concat(ConsoleCatalog.Categories).ToArray();
            string CategoryLabel(string id) => id == "__mods" ? Source(id) : Category(id);
            // 分类整列垫一块底板和物品格分开，行里只有字：当前分类醒目绿，鼠标指着变浅。
            const float captionLeft = 22, captionRight = 8, pad = 6;
            filterWidth = Mathf.Clamp(categories.Max(id => Measure(CategoryLabel(id))) + captionLeft + captionRight, 115, catalogWidth * .31f);
            var column = Box(cards, "Category panel", 0, bodyTop, filterWidth, bodyHeight);
            Paint(column, skin["ui_panel_5px"], DolocUiColor.BACKCOLOR_LEVEL2);
            var cats = Scroll(cards, "Categories", 0, bodyTop + pad, filterWidth, bodyHeight - pad * 2);
            float top = 0;
            foreach (string id in categories)
            {
                bool selected = id == category;
                string name = CategoryLabel(id);
                var row = Box(cats, name, Gutter, top, filterWidth - Gutter, 32);
                Paint(row, null, Color.clear, true);
                var caption = Box(row, "Name", captionLeft - Gutter, 0, filterWidth - captionLeft - captionRight, 32);
                Color normal = selected ? DolocUiColor.EYECATCHCOLOR_CYAN : DolocUiColor.TEXTCOLOR_STD;
                var label = skin.Label(caption, name, 20, normal);
                float rowHeight = Mathf.Max(32, Mathf.Ceil(label.preferredHeight) + 6);
                row.sizeDelta = new Vector2(filterWidth - Gutter, rowHeight);
                caption.sizeDelta = new Vector2(filterWidth - captionLeft - captionRight, rowHeight);
                var pointer = row.gameObject.AddComponent<ConsolePointer>();
                if (selected) currentCategory = pointer;
                pointer.Hover = over => label.color = over ? DolocUiColor.BACKCOLOR_LIGHT : normal;
                pointer.Click = rightClick => {
                    if (rightClick) return;
                    if (id == "__mods") source = "";
                    category = id;
                    page = 0;
                    RefreshCatalog();
                };
                top += rowHeight;
            }
            cats.sizeDelta = new Vector2(filterWidth, top);
            column.sizeDelta = new Vector2(filterWidth, Mathf.Min(top, bodyHeight - pad * 2) + pad * 2);
            float start = filterWidth + 14;
            float gridWidth = catalogWidth - start;
            int columns = Mathf.Max(1, (int)(gridWidth / 72));
            float pitch = gridWidth / columns;
            int lines = Mathf.Max(1, (int)(bodyHeight / pitch));
            int perPage = columns * lines;
            int pages = Mathf.Max(1, (matches.Count + perPage - 1) / perPage);
            page = Mathf.Clamp(page, 0, pages - 1);
            int idx = 0;
            foreach (var entry in matches.Skip(page * perPage).Take(perPage))
            {
                var box = Box(cards, entry.Id, start + idx % columns * pitch, bodyTop + idx / columns * pitch, pitch - 6, pitch - 6);
                bool available = entry.Available();
                var bg = Paint(box, skin["ui_background_item"], DolocUiColor.BACKCOLOR_LEVEL3, true);
                var art = Box(box, "Icon", 6, 6, pitch - 18, pitch - 18);
                var sprite = entry.Icon();
                if (sprite != null) Paint(art, sprite, available ? Color.white : Color.gray).preserveAspect = true;
                else skin.Label(art, "?", 29, DolocUiColor.TEXTCOLOR_SLIENT, TextAnchor.MiddleCenter);
                var badge = entry.Badge?.Invoke();
                if (badge != null)
                {
                    float size = Mathf.Round((pitch - 6) / 3);
                    var corner = Box(box, "Produce", pitch - size - 9, 3, size, size);
                    Paint(corner, badge, available ? Color.white : Color.gray).preserveAspect = true;
                }
                var pointer = box.gameObject.AddComponent<ConsolePointer>();
                pointer.Outline = true;
                pointer.Hover = over => {
                    bg.color = over ? DolocUiColor.SLIENTCOLOR_BLUE : DolocUiColor.BACKCOLOR_LEVEL3;
                    if (!over) { HideTip(); return; }
                    string origin = entry.Source == null ? T("common.none") : Source(entry.Source.Id);
                    ShowTip(box, entry.Name + "\n" + F("debug.items.idLine", entry.Id) + "\n" +
                        F("debug.items.categoryLine", Category(entry.Category)) + "\n" + F("debug.items.sourceLine", origin) +
                        (entry.Tags.Length > 0 ? "\n" + F("debug.items.tagsLine", entry.Tags) : "") +
                        (entry.State.HasValue ? "\n" + State(entry.State.Value) : "") +
                        (!available ? "\n" + T("debug.items.unavailable") : ""));
                };
                if (available) pointer.Click = batch => Perform(() => entry.Dispatch(batch ? config().RightClickCount : 1), entry.Id);
                idx++;
            }
            if (matches.Count == 0) skin.Label(Box(cards, "Empty", start, bodyTop, gridWidth, 70), T("debug.catalog.empty"), 20, DolocUiColor.TEXTCOLOR_SLIENT);
            var pager = Box(cards, "Page", 0, bodyBottom + 5, catalogWidth, 0);
            var pageFlow = new ConsoleFlow(skin, pager);
            pageFlow.Add("◀", () => { page--; RefreshCatalog(); }, enabled: page > 0);
            pageFlow.Add(F("debug.catalog.count", matches.Count, page + 1, pages));
            pageFlow.Add("▶", () => { page++; RefreshCatalog(); }, enabled: page + 1 < pages);
            float y = bodyBottom + 8 + pager.sizeDelta.y;
            Icon(cards, "共享护盾", "♥", T(ConsoleModes.God ? "debug.god.on" : "debug.god.off"), 0, y, 42, ConsoleModes.God,
                () => Perform(() => { ConsoleModes.SetGod(!ConsoleModes.God); RefreshCatalog(); return T(ConsoleModes.God ? "debug.god.on" : "debug.god.off"); }));
            Icon(cards, "垃圾桶", "×", T("debug.delete.button"), 50, y, 42, false, AskDelete);
            skin.Label(Box(cards, "Quantity", 108, y, catalogWidth - 108, 42), F("debug.catalog.leftRightHint", config().RightClickCount),
                18, DolocUiColor.TEXTCOLOR_SLIENT);
        }

        private void ToggleSources()
        {
            if (picker != null) { RemovePicker(); return; }
            HideTip();
            picker = Box(left, "Sources", 0, 47, catalogWidth, height - 210);
            Paint(picker, skin["ui_panel_5px"], DolocUiColor.BACKCOLOR_LEVEL2, true);
            var list = Scroll(picker, "List", 12, 10, catalogWidth - 24, picker.sizeDelta.y - 20);
            var flow = new ConsoleFlow(skin, list, Gutter);
            var ids =entries.Where(e => e.Source != null).Select(e => e.Source!.Id).Where(id => !id.StartsWith("__"))
                .Distinct().OrderBy(Source, StringComparer.CurrentCultureIgnoreCase);
            string nextCategory = category == "__mods" ? "" : category;
            void Choice(ConsoleFlow row, string id)
            {
                int count = entries.Count(e => e.Matches(id, nextCategory, query));
                row.Add(Source(id) + "   " + count, () => {
                    source = id; category = nextCategory; page = 0; RemovePicker(); RefreshCatalog();
                }, source == id);
            }
            foreach (string id in new[] { "", "__base", "__mods" }) Choice(flow, id);
            flow.Break(12);
            var names = Box(list, "Mods", Gutter + 16, list.sizeDelta.y, list.sizeDelta.x - Gutter - 16, 0);
            var mods = new ConsoleFlow(skin, names);
            foreach (string id in ids)
            {
                Choice(mods, id);
                mods.Break(0);
            }
            list.sizeDelta += Vector2.up * names.sizeDelta.y;
        }
        private void RemovePicker()
        {
            if (picker == null) return;
            picker.gameObject.SetActive(false); Object.Destroy(picker.gameObject); picker = null;
        }
    }
}
