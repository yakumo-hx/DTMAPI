using System.Collections.Generic;
using DolocTown;
using DolocTown.Config;
using DolocTown.Config.UI;
using UnityEngine;
using UnityEngine.UI;

namespace DTMAPI.SettingsUi
{
    // 设置页照游戏自己的界面画。颜色、字号和尺寸取自游戏的预制体：设置面板 SettingPanel 和 ui_element_setting_*、
    // 官方 Mod 页的 ModSlot、确认框 ConfirmBox。贴图和字体运行时按名字从游戏里拿，不随 DTMAPI 分发。
    internal static class Skin
    {
        internal static readonly Color Panel = Hex(0x1A1C2C, 0.95f);
        internal static readonly Color Shade = Hex(0x1A1C2C, 0.78f);
        internal static readonly Color DialogShade = Hex(0x1A1C2C, 0.46f);
        internal static readonly Color TabIdle = Hex(0x1A1C2C, 0.46f);
        internal static readonly Color TabActive = Hex(0x1A1C2C);
        internal static readonly Color Card = Hex(0x282941);
        internal static readonly Color CardLit = Hex(0x525D7D);
        internal static readonly Color IconBox = Hex(0x1C1E2D);
        internal static readonly Color Field = Hex(0x525D7D);
        internal static readonly Color ToggleOn = Hex(0x6592B4);
        internal static readonly Color ToggleOff = Hex(0x333C57);
        internal static readonly Color KnobOn = Hex(0xFFFDE3);
        internal static readonly Color KnobOff = Hex(0x6F6F6F);
        internal static readonly Color Cursor = Hex(0x9C9C9C, 0.2f);
        internal static readonly Color Line = Hex(0x9C9C9C, 0.5f);
        internal static readonly Color ScrollHandle = Hex(0xE5E1BF);
        internal static readonly Color Frame = Hex(0xFFFDE3, 0.8f);

        internal static readonly Color Text = Hex(0xFFFDE3);
        internal static readonly Color TextMuted = Hex(0xB0AC80);
        internal static readonly Color Accent = Hex(0x00FFA5);
        internal static readonly Color DialogTitle = Hex(0x6592B4);
        internal static readonly Color Warning = Hex(0xFFBE00);
        internal static readonly Color Danger = Hex(0xFF003C);

        // 按钮：平时灰，选中和鼠标指着时紫，不可用时半透明。
        internal static readonly ColorBlock ButtonColors = Colors(Hex(0x909090), Hex(0x5655A6), Hex(0x6F6F6F, 0.5f));
        // 列表卡片：平时深蓝，选中和鼠标指着时亮一级。当前选中的那张一直是亮的。
        internal static readonly ColorBlock CardColors = Colors(Card, CardLit, Card);
        internal static readonly ColorBlock CurrentCardColors = Colors(CardLit, CardLit, CardLit);
        // 左右箭头：选中时变成游戏的醒目绿。
        internal static readonly ColorBlock ArrowColors = Colors(Color.white, Accent, Hex(0x6F6F6F, 0.5f));
        // 输入框：平时同选项框，编辑和鼠标指着时紫。
        internal static readonly ColorBlock FieldColors = Colors(Field, Hex(0x5655A6), Field);
        // 开关、色块这类自己有颜色的：不染色，焦点用外框表示。
        internal static readonly ColorBlock PlainColors = Colors(Color.white, Color.white, Color.white);
        // 关闭叉：鼠标指着时变紫，同游戏的关闭按钮。
        internal static readonly ColorBlock CloseColors = Colors(Color.white, Hex(0x8767D9), Color.white);
        // 标题页左上角的小按钮：底色同面板，指着时变紫。
        internal static readonly ColorBlock TitleButtonColors = Colors(Panel, Hex(0x5655A6), Panel);

        internal const int TextSize = 24;
        internal const int TitleSize = 32;
        internal const int SmallSize = 20;

        internal static Font Font { get; private set; } = null!;
        internal static Sprite? Panel9 { get; private set; }
        internal static Sprite? Panel5 { get; private set; }
        internal static Sprite? TabShape { get; private set; }
        internal static Sprite? TabLeft { get; private set; }
        internal static Sprite? TabRight { get; private set; }
        internal static Sprite? OptionLeft { get; private set; }
        internal static Sprite? OptionRight { get; private set; }
        internal static Sprite? FocusArrow { get; private set; }
        internal static Sprite? FocusFrame { get; private set; }
        internal static Sprite? Close { get; private set; }
        internal static Sprite? Revert { get; private set; }
        internal static Sprite? Lock { get; private set; }
        internal static bool Loaded { get; private set; }

        // 游戏在标题页之前就把界面图集读进了缓存，这里按名字取。返回取不到的名字，取不到的画成纯色方块。
        internal static string Load()
        {
            Loaded = true;
            var missing = new List<string>();
            Sprite? Get(string name)
            {
                if (DolocAPI.TryGetAsset(name, out Sprite sprite)) return sprite;
                missing.Add(name);
                return null;
            }
            Panel9 = Get("ui_panel_9px");
            Panel5 = Get("ui_panel_5px");
            TabShape = Get("ui_panel_5px_top_half");
            TabLeft = Get("ui_pointer_left_padding");
            TabRight = Get("ui_pointer_right_padding");
            OptionLeft = Get("ui_pointer_left");
            OptionRight = Get("ui_pointer_right");
            FocusArrow = Get("ui_tip_leftarrow");
            FocusFrame = Get("ui_border_default12");
            Close = Get("close_padding");
            Revert = Get("恢复默认");
            Lock = Get("ui_icon_lock_small");

            // 底下的字是游戏的像素字体；文字上挂游戏的 FontHandle，按玩家选的语言和"使用像素字体"换成对应字体。
            Font? pixel = null;
            foreach (Font font in Resources.FindObjectsOfTypeAll<Font>())
                if (font.name == "zpix") { pixel = font; break; }
            if (pixel == null) missing.Add("zpix");
            Font = pixel ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
            return string.Join("、", missing);
        }

        // 页签旁边的按键图标跟游戏一样随键盘、手柄变。
        internal static Sprite? ActionIcon(string action)
        {
            GameKeyActionInfo? info = DolocConfig.Tables.TbGameKeyAction.GetOrDefault(action);
            return info != null && info.GetIconGroup(DolocAPI.UserInput.DeviceType, out ActionIconGroup group) ? group.smallIcon : null;
        }

        private static ColorBlock Colors(Color normal, Color lit, Color disabled)
        {
            ColorBlock colors = ColorBlock.defaultColorBlock;
            colors.normalColor = normal;
            colors.highlightedColor = lit;
            colors.pressedColor = lit;
            colors.selectedColor = lit;
            colors.disabledColor = disabled;
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.1f;
            return colors;
        }

        private static Color Hex(int rgb, float alpha = 1f) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);
    }
}
