using System;
using System.Collections.Generic;
using DTMAPI.Core.Services;
using System.Linq;
using System.Text.RegularExpressions;

namespace DTMAPI.BepInExBootstrap
{
    internal sealed class DtmUiText
    {
        private readonly RuntimeLanguageSource languageSource;

        internal DtmUiText(RuntimeLanguageSource languageSource)
        {
            this.languageSource = languageSource;
        }

        public string Get(string key, string fallback)
        {
            string language = TranslationService.NormalizeLanguage(languageSource.GetRequestedLanguage());
            if (Tables.TryGetValue(language, out Dictionary<string, string> table) && table.TryGetValue(key, out string text))
                return text;
            if (language == "tchinese" && SimplifiedChinese.TryGetValue(key, out text))
                return text;
            return English.TryGetValue(key, out text) ? text : fallback;
        }

        public string DisplayLanguageName(string value)
        {
            string normalized = value.Trim().Replace('-', '_').ToLowerInvariant();
            if (normalized == "auto" || normalized.Length == 0)
                return Get("language.auto", "Auto");
            if (normalized == "schinese" || normalized == "zh" || normalized == "zh_cn" || normalized == "chinese")
                return Get("language.schinese", "Chinese");
            if (normalized == "english" || normalized == "en" || normalized == "en_us" || normalized == "en_gb")
                return Get("language.english", "English");
            return value;
        }

        // Core 给的原因是中文整句。中文表里 reason.* 的文字就是 Core 的原句，{0}、{1} 是句中会变的部分，按出现顺序编号。
        // 整句对上就换成当前语言的同一句，会变的部分原样带过去；对不上的原样显示。改 Core 的句子要同时改这里。
        public string TranslateEnablementReason(string reason)
        {
            foreach (KeyValuePair<string, Regex> pattern in ReasonPatterns)
            {
                Match match = pattern.Value.Match(reason);
                if (!match.Success)
                    continue;
                object[] parts = new object[match.Groups.Count - 1];
                for (int i = 1; i < match.Groups.Count; i++)
                    parts[i - 1] = match.Groups[i].Value;
                return string.Format(Get(pattern.Key, reason), parts);
            }
            return reason;
        }

        private static readonly Dictionary<string, string> SimplifiedChinese = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["title.entry"] = "Mod 配置",
            ["tab.config"] = "Mod 配置",
            ["tab.mods"] = "Mod 列表",
            ["tab.logs"] = "日志",
            ["detail.back"] = "返回",
            ["detail.folder"] = "打开文件夹",
            ["detail.copy"] = "复制完整内容",
            ["detail.copied"] = "完整内容已复制。",
            ["dialog.ok"] = "知道了",

            ["language.auto"] = "自动",
            ["language.schinese"] = "中文",
            ["language.english"] = "English",

            ["config.empty"] = "暂无可配置项目。",
            ["config.lockedPrefix"] = "锁定：",
            ["config.save"] = "保存",
            ["config.reset"] = "重置",
            ["config.cancel"] = "取消",
            ["config.saved"] = "已保存",
            ["config.resetPending"] = "已重置，待保存",
            ["config.canceled"] = "已取消",
            ["config.restartTitle"] = "需要重启游戏",
            ["config.restartBody"] = "以下设置将在重启游戏后生效：",
            ["item.locked"] = "锁定",
            ["item.secondary"] = "副开关",
            ["item.noChoices"] = "无选项",
            ["item.pressKey"] = "按下按键...",
            ["item.run"] = "执行",
            ["item.unbound"] = "未设置",
            ["item.appendHint"] = "再录一个按键，按哪个都能触发。",
            ["item.resetKeyHint"] = "恢复默认按键。",
            ["item.clear"] = "清除",
            ["item.actionInvoked"] = "动作已执行",

            ["controller.title"] = "DTMAPI 设置",
            ["controller.entry"] = "打开 Mod 配置",
            ["controller.help"] = "在标题页或游戏中自由行动时打开。点按键框再按新键，按住 Ctrl、Shift、Alt 可以组合；+ 再加一个替代键。",
            ["controller.unknown"] = "未识别的按键已保留，请重新录入或恢复默认；轴与扳机尚不支持。",
            ["controller.nativeEntry"] = "在主菜单显示 Mod 配置入口",
            ["controller.nativeEntryHelp"] = "保存后重启游戏生效。左上角图标和快捷键也能打开配置。",
            ["controller.bgmAppend"] = "BGM 曲库追加",
            ["controller.bgmAppendHelp"] = "按官方顺序追加并去重；关闭后逐组覆盖。保存后重启生效。",

            ["mods.notice"] = "DTMAPI 只显示状态；启用、禁用和排序仍由 Doloc Town 官方 Mod 界面或 Steam 创意工坊管理。",
            ["mods.empty"] = "当前没有发现 DTMAPI Mod。",
            ["mods.state.loaded"] = "运行中",
            ["mods.state.pendingDisable"] = "重启后停用",
            ["mods.state.pendingActivation"] = "重启后生效",
            ["mods.state.loadFailed"] = "加载失败",
            ["mods.state.unreadable"] = "读取失败",
            ["mods.state.notEnabled"] = "未启用",
            ["mods.stateLabel"] = "状态",
            ["mods.detail.reason"] = "原因",
            ["mods.sourceLabel"] = "来源",
            ["mods.detail.folder"] = "所在文件夹",
            ["mods.source.local"] = "本地 DTMAPI 文件",
            ["mods.source.official"] = "官方/Steam 管理",
            ["commands.label"] = "模组命令（help 查看名称；完整输出见日志）",
            ["commands.run"] = "运行",
            ["commands.queued"] = "命令已排队。",
            ["commands.succeeded"] = "命令已执行。",
            ["commands.failed"] = "命令没有执行成功，详情见日志：",

            ["logs.exportHint"] = "导出会把日志打包成一个 ZIP。反馈问题时发这个文件。",
            ["logs.export"] = "导出日志",
            ["logs.openFolder"] = "打开日志目录",
            ["logs.folder"] = "日志目录：",
            ["logs.exported"] = "日志已导出：",
            ["logs.copyPath"] = "复制路径",
            ["logs.pathCopied"] = "路径已复制。",
            ["logs.complete"] = "本次日志已导出",
            ["logs.exportFailedShort"] = "导出失败，原因见日志。",

            ["reason.officialDisabled"] = "此 Mod 已在 Doloc Town 官方 Mod 界面或 Steam 创意工坊路径中禁用。",
            ["reason.officialMissingEntry"] = "未找到 {0} 的官方启用状态。请在 Doloc Town 官方 Mod 界面中启用这个本地 Mod。",
            ["reason.officialMissingFile"] = "未找到官方启用状态文件：{0}。请先打开一次 Doloc Town 官方 Mod 界面，再由 DTMAPI 加载这个官方路径管理的 Mod。",
            ["reason.officialReadFailed"] = "无法读取官方启用状态：{0}",
            ["reason.workshopIdInvalid"] = "工坊目录名不是有效的订阅编号。",
            ["reason.workshopSubscriptionsUnavailable"] = "无法读取当前的创意工坊订阅列表。",
            ["reason.workshopNotSubscribed"] = "你没有订阅这个创意工坊项目。",
            ["reason.workshopNoInstallFolder"] = "游戏找不到这个订阅项目的安装目录。",
            ["reason.workshopFolderMismatch"] = "这个目录和游戏记录的安装位置不同。",
            ["reason.workshopNotInGameList"] = "游戏的 Mod 列表里没有这个订阅项目。",
            ["reason.workshopDisabled"] = "这个工坊 Mod 已在游戏中禁用。",
            ["reason.notLoadedYet"] = "尚未加载。",
            ["reason.alreadyInitialized"] = "此 Mod 本次已结束初始化，不能再次加载。",
            ["reason.stillRunning"] = "本次仍在运行。本次版本：{0}；本次来源：{1}。",
            ["reason.oldCopyRunning"] = "本次仍使用已加载的来源和版本。本次版本：{0}；本次来源：{1}。",
            ["reason.restartAuthor"] = "重启后生效：作者要求在游戏启动时加载。",
            ["reason.restartDependencyChanged"] = "重启后生效：必需依赖 {0} 的新来源或版本尚未加载。",
            ["reason.restartDependency"] = "重启后生效：必需依赖 {0} 需要重启。",
            ["reason.notLoaded"] = "此 Mod 本次未加载；请重启游戏或先检查依赖错误，再编辑配置。",
        };

        private static readonly Dictionary<string, string> English = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["title.entry"] = "Mod Settings",
            ["tab.config"] = "Mod Config",
            ["tab.mods"] = "Mods",
            ["tab.logs"] = "Logs",
            ["detail.back"] = "Back",
            ["detail.folder"] = "Open folder",
            ["detail.copy"] = "Copy full text",
            ["detail.copied"] = "Full text copied.",
            ["dialog.ok"] = "Got it",

            ["language.auto"] = "Auto",
            ["language.schinese"] = "Chinese",
            ["language.english"] = "English",

            ["config.empty"] = "No configurable items.",
            ["config.lockedPrefix"] = "Locked: ",
            ["config.save"] = "Save",
            ["config.reset"] = "Reset",
            ["config.cancel"] = "Cancel",
            ["config.saved"] = "Saved",
            ["config.resetPending"] = "Reset pending",
            ["config.canceled"] = "Canceled",
            ["config.restartTitle"] = "Restart required",
            ["config.restartBody"] = "Restart the game to apply:",
            ["item.locked"] = "Locked",
            ["item.secondary"] = "Secondary",
            ["item.noChoices"] = "No choices",
            ["item.pressKey"] = "Press key...",
            ["item.run"] = "Run",
            ["item.unbound"] = "Not set",
            ["item.appendHint"] = "Record another key; either one works.",
            ["item.resetKeyHint"] = "Restore the default key.",
            ["item.clear"] = "Clear",
            ["item.actionInvoked"] = "Action invoked",

            ["controller.title"] = "DTMAPI Settings",
            ["controller.entry"] = "Open Mod config",
            ["controller.help"] = "Open on the title screen or while moving freely in-game. Click the key box, then press a key; hold Ctrl, Shift, or Alt for a combination. + adds an alternative key.",
            ["controller.unknown"] = "Unrecognized button retained; record it again or restore the default. Axes/triggers unsupported.",
            ["controller.nativeEntry"] = "Show Mod config in the main menu",
            ["controller.nativeEntryHelp"] = "Save and restart the game to apply. The top-left icon and shortcut also open Mod settings.",
            ["controller.bgmAppend"] = "Append BGM tracks",
            ["controller.bgmAppendHelp"] = "Append and deduplicate tracks in official order; when off, replace each group. Restart to apply.",

            ["mods.notice"] = "DTMAPI shows status only. Enable, disable, and ordering stay with Doloc Town or Steam Workshop.",
            ["mods.empty"] = "No DTMAPI mods are currently discovered.",
            ["mods.state.loaded"] = "Running",
            ["mods.state.pendingDisable"] = "Stops after restart",
            ["mods.state.pendingActivation"] = "Applies after restart",
            ["mods.state.loadFailed"] = "Load failed",
            ["mods.state.unreadable"] = "Unreadable",
            ["mods.state.notEnabled"] = "Not enabled",
            ["mods.stateLabel"] = "State",
            ["mods.detail.reason"] = "Reason",
            ["mods.sourceLabel"] = "Source",
            ["mods.detail.folder"] = "Folder",
            ["mods.source.local"] = "local DTMAPI file",
            ["mods.source.official"] = "official/Steam managed",
            ["commands.label"] = "Mod commands (help lists names; full output is in the log)",
            ["commands.run"] = "Run",
            ["commands.queued"] = "Command queued.",
            ["commands.succeeded"] = "Command finished.",
            ["commands.failed"] = "The command did not finish. See the log: ",

            ["logs.exportHint"] = "Export packs the logs into one ZIP. Send that file when reporting a problem.",
            ["logs.export"] = "Export logs",
            ["logs.openFolder"] = "Open log folder",
            ["logs.folder"] = "Log folder: ",
            ["logs.exported"] = "Exported logs: ",
            ["logs.copyPath"] = "Copy path",
            ["logs.pathCopied"] = "Path copied.",
            ["logs.complete"] = "Export completed",
            ["logs.exportFailedShort"] = "Export failed. See the log.",

            ["reason.officialDisabled"] = "This Mod is disabled in Doloc Town's official Mod menu or on Steam Workshop.",
            ["reason.officialMissingEntry"] = "Doloc Town has no enabled state for {0}. Enable this local Mod in Doloc Town's official Mod menu.",
            ["reason.officialMissingFile"] = "Doloc Town's Mod enabled-state file was not found: {0}. Open Doloc Town's official Mod menu once.",
            ["reason.officialReadFailed"] = "Could not read Doloc Town's Mod enabled state: {0}",
            ["reason.workshopIdInvalid"] = "This Workshop folder name is not a subscribed item ID, so DTMAPI does not load it.",
            ["reason.workshopSubscriptionsUnavailable"] = "Could not get the current Workshop subscriptions, so Workshop folders are not loaded.",
            ["reason.workshopNotSubscribed"] = "This Workshop folder is not in your current subscriptions.",
            ["reason.workshopNoInstallFolder"] = "The game did not report an install folder for this Workshop subscription, so DTMAPI does not load it.",
            ["reason.workshopFolderMismatch"] = "This Workshop folder is not where the game says this item is installed.",
            ["reason.workshopNotInGameList"] = "This Workshop subscription is not in the game's current Mod list.",
            ["reason.workshopDisabled"] = "This Workshop Mod is disabled in the game's Mod menu.",
            ["reason.notLoadedYet"] = "Not loaded yet.",
            ["reason.alreadyInitialized"] = "This Mod already finished starting this session and cannot load again.",
            ["reason.stillRunning"] = "Still running this session. Running version: {0}; source: {1}.",
            ["reason.oldCopyRunning"] = "This session still uses the source and version that were loaded. Running version: {0}; source: {1}.",
            ["reason.restartAuthor"] = "Applies after restart: the author requires loading at game start.",
            ["reason.restartDependencyChanged"] = "Applies after restart: the new source or version of required dependency {0} is not loaded yet.",
            ["reason.restartDependency"] = "Applies after restart: required dependency {0} needs a restart.",
            ["reason.notLoaded"] = "This Mod is not loaded this session. Restart the game or check dependency errors before editing its config.",
        };

        // 语言名是 TranslationService.NormalizeLanguage 给的。简体中文和英文是全的；
        // 其余语言只有标题菜单入口这一条，别的文字按 Get 里的顺序落到简体中文或英文。
        private static readonly Dictionary<string, Dictionary<string, string>> Tables = new Dictionary<string, Dictionary<string, string>>
        {
            ["schinese"] = SimplifiedChinese,
            ["english"] = English,
            ["tchinese"] = new Dictionary<string, string> { ["title.entry"] = "Mod 設定" },
            ["japanese"] = new Dictionary<string, string> { ["title.entry"] = "Mod設定" },
            ["koreana"] = new Dictionary<string, string> { ["title.entry"] = "Mod 설정" },
            ["brazilian"] = new Dictionary<string, string> { ["title.entry"] = "Ajustes de Mods" },
            ["french"] = new Dictionary<string, string> { ["title.entry"] = "Options des mods" },
            ["german"] = new Dictionary<string, string> { ["title.entry"] = "Mod-Optionen" },
            ["russian"] = new Dictionary<string, string> { ["title.entry"] = "Настройки модов" },
        };

        // 放在表后面：静态字段按书写顺序初始化。
        private static readonly KeyValuePair<string, Regex>[] ReasonPatterns = SimplifiedChinese
            .Where(entry => entry.Key.StartsWith("reason.", StringComparison.Ordinal))
            .Select(entry => new KeyValuePair<string, Regex>(entry.Key,
                new Regex("^" + Regex.Replace(Regex.Escape(entry.Value), @"\\\{\d\}", "(.*?)") + "$", RegexOptions.Singleline)))
            .ToArray();
    }
}
