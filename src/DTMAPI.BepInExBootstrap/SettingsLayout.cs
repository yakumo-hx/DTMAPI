using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DTMAPI.Abstractions;
using DTMAPI.Core.Services;

namespace DTMAPI.BepInExBootstrap
{
    // 设置页的尺寸和缩放、配置页的排序、弹窗文字的折行。绘制代码在 DTMAPI.SettingsUi。
    internal static class SettingsLayout
    {
        // 面板按游戏的 1920×1080 画布设计。比游戏的设置面板（1020×960）宽，左边放 Mod 列表。
        internal const float PanelWidth = 1400f;
        internal const float PanelHeight = 960f;

        // 跟游戏的画布一样按 1920×1080 缩放，宽高各占一半；面板连同上面的页签放不下时再缩小。
        internal static float CalculateViewportScale(int width, int height) =>
            width <= 0 || height <= 0 ? 1f : Math.Min((float)Math.Sqrt(width / 1920f * (height / 1080f)),
                Math.Min(width / (PanelWidth + 80f), height / (PanelHeight + 120f)));

        internal static IConfigMenuPage[] OrderConfigPages(IEnumerable<IConfigMenuPage> pages) => pages
            .OrderBy(page => page.Manifest.UniqueID.Equals(TitleSettingsController.OwnerId, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(page => page.Manifest.UniqueID, StringComparer.OrdinalIgnoreCase).ToArray();

        // 新打开一次、换了页、或者有人点名要看某个 Mod 的配置时，左边列表滚到选中的那个；平常重画不动玩家滚到的位置。
        internal static bool ShouldFollowConfigListSelection(
            DtmOverlayPage renderedPage,
            long renderedSession,
            string? renderedConfigUniqueId,
            DtmOverlayPage currentPage,
            long currentSession,
            string? requestedConfigUniqueId)
        {
            return currentPage == DtmOverlayPage.Config &&
                (renderedPage != currentPage ||
                 renderedSession != currentSession ||
                 !string.Equals(renderedConfigUniqueId, requestedConfigUniqueId, StringComparison.OrdinalIgnoreCase));
        }

        // 每行不超过 lineWidth 个半角宽度；不丢长路径的尾巴，不拆开一个 Unicode 字符。
        internal static IReadOnlyList<string> WrapDetailText(string body, int lineWidth = 100)
        {
            var lines = new List<string>();
            foreach (string paragraph in body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                var line = new StringBuilder();
                int width = 0;
                TextElementEnumerator elements = StringInfo.GetTextElementEnumerator(paragraph.Replace("\t", "    "));
                while (elements.MoveNext())
                {
                    string element = elements.GetTextElement();
                    int size = element[0] > 0x7f || char.IsUpper(element[0]) || "wm@%#".IndexOf(element[0]) >= 0 ? 2 : 1;
                    if (width + size > lineWidth) { lines.Add(line.ToString()); line.Clear(); width = 0; }
                    line.Append(element);
                    width += size;
                }
                lines.Add(line.ToString());
            }
            return lines;
        }
    }
}
