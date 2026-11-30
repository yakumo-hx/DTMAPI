using System;
using System.IO;

namespace DTMAPI.MultiPlatformInstaller;

// 安装器给玩家看的全部文字。每句只说发生了什么、下一步做什么。
// 标了“强调”的那一行用颜色显示：成功绿色，要玩家动手的黄色，失败红色。
internal static class InstallerText
{
    internal static bool Chinese;

    private static string Pick(string chinese, string english) => Chinese ? chinese : english;

    // 主菜单

    internal static string Title(string packageVersion) =>
        Pick($"DTMAPI 安装器  {packageVersion}", $"DTMAPI Installer  {packageVersion}");

    internal static string GameLocation => Pick("游戏位置", "Game folder");
    internal static string CurrentState => Pick("当前状态", "Status");
    internal static string NotInstalled => Pick("未安装", "Not installed");
    internal static string InstalledVersion(string version) => Pick($"已安装 {version}", $"{version} installed");
    internal static string InstalledUnknownVersion => Pick("已安装，版本读不出来", "Installed, version unknown");

    internal static string MenuInstall(string version) => Pick($"安装 {version}", $"Install {version}");
    internal static string MenuUpdate(string version) => Pick($"更新到 {version}", $"Update to {version}");
    internal static string MenuReinstall(string version) => Pick($"重新安装 {version}", $"Reinstall {version}");
    internal static string MenuUninstall => Pick("卸载", "Uninstall");
    internal static string MenuExportLogs => Pick("导出日志", "Export logs");
    // 这一项两种文字都写，语言选错了也找得到。
    internal const string MenuLanguage = "Language / 语言";
    internal static string MenuExit => Pick("退出", "Exit");
    internal static string MenuPrompt => Pick("输入数字后按回车：", "Type a number and press Enter: ");
    internal static string MenuInvalid => Pick("请输入菜单里的数字。", "Please type one of the numbers above.");
    internal static string BackToMenu => Pick("按回车回到菜单。", "Press Enter to go back to the menu.");
    internal static string PressEnterToClose => Pick("按回车关闭。", "Press Enter to close.");

    // 找游戏

    // 强调（黄）
    internal static string GameNotFound => Pick("没有找到《多洛可小镇》。", "Doloc Town was not found.");
    internal static string GameNotFoundHow => Pick(
        "把游戏文件夹拖进这个窗口，或者粘贴它的路径，然后按回车。\n" +
        "游戏文件夹里有 DolocTown.exe。在 Steam 库里右键游戏 → 管理 → 浏览本地文件，就能打开它。",
        "Drag the game folder into this window, or paste its path, then press Enter.\n" +
        "The game folder contains DolocTown.exe. In your Steam library, right-click the game → Manage → Browse local files to open it.");
    // 强调（红）
    internal static string NotAGameFolder(string path) => Pick(
        $"这个文件夹里没有 DolocTown.exe：{path}",
        $"There is no DolocTown.exe in this folder: {path}");

    // 游戏在运行

    // 强调（黄）
    internal static string GameRunning => Pick("游戏还开着。", "The game is still running.");
    internal static string GameRunningHow => Pick(
        "先完全退出游戏，再回到这里按回车。",
        "Quit the game completely, then come back here and press Enter.");

    // 安装

    // 进度：每一步开始时立刻打一行，别让窗口停着没动静。复制文件那一行原地刷新数字。
    internal static string LinkedPath(string path) => Pick($"这个路径指向别处：{path}", $"This path links to another location: {path}");
    internal static string ExportFailed => Pick("日志没有导出。", "Logs could not be exported.");
    internal static string CheckingGame => Pick("检查游戏是否已退出", "Checking that the game is closed");
    internal static string LookingForGame => Pick("正在查找游戏……", "Looking for the game...");
    internal static string Installing(string version) => Pick($"正在安装 DTMAPI {version}，不要关闭窗口。", $"Installing DTMAPI {version}. Keep this window open.");
    internal static string StepRemoveOld => Pick("清理旧版本的文件", "Removing files from the previous version");
    internal static string BepInExPresent => Pick("已安装 BepInEx", "BepInEx is already installed");
    internal static string StepBepInEx => Pick("安装 BepInEx", "Installing BepInEx");
    internal static string StepCopy(int done, int total) => Pick($"复制文件 {done} / {total}", $"Copying files {done} / {total}");
    internal static string StepRecord => Pick("写入安装记录", "Saving the install record");
    internal static string Uninstalling => Pick("正在卸载……", "Uninstalling...");
    internal static string ExportingLogs => Pick("正在导出日志……", "Exporting logs...");
    // 强调（绿）
    internal static string InstallDone(string version) => Pick($"安装完成：DTMAPI {version}", $"Installed: DTMAPI {version}");
    internal static string NextStep => Pick("下一步", "Next");
    internal static string HowToConfirm => Pick(
        "从 Steam 启动游戏。标题页左上角出现 DTMAPI 小图标，就是装好了。",
        "Start the game from Steam. A small DTMAPI icon in the top-left corner of the title screen means it worked.");

    // Linux 和 Steam Deck：文件装好以后还要填启动选项。
    // 强调（黄）
    internal static string LinuxOneStepLeft(string version) => Pick(
        $"DTMAPI {version} 的文件已经装好，还差一步。",
        $"DTMAPI {version} files are in place. One step left.");
    internal static string LinuxOpenLaunchOptions => Pick(
        "打开 Steam → 多洛可小镇 → 属性 → 通用 → 启动选项，填入下面这一行。以前填过就不用再填。",
        "Open Steam → Doloc Town → Properties → General → Launch Options and paste the line below. Skip this if you already did it.");
    internal static string LinuxWithoutIt => Pick(
        "不填这一行，游戏能正常打开，但 DTMAPI 不会加载。",
        "Without this line the game still starts, but DTMAPI will not load.");

    // CrossOver：安装完成后还要设一次 winhttp。
    internal static string CrossOverSetWinhttp => Pick(
        "在 CrossOver 里选中运行游戏的容器，打开 Wine 配置 → 函数库，把 winhttp 设为“原装先于内建”（Native, then Builtin）。以前设过就不用再设。",
        "In CrossOver, select the bottle that runs the game, open Wine Configuration → Libraries, and set winhttp to “Native, then Builtin”. Skip this if you already did it.");
    internal static string CrossOverStart => Pick(
        "从这个容器启动 Steam 和游戏。标题页左上角出现 DTMAPI 小图标，就是装好了。",
        "Start Steam and the game from that bottle. A small DTMAPI icon in the top-left corner of the title screen means it worked.");

    // 安装失败

    // 强调（红）
    internal static string InstallFailed => Pick("安装没有完成。", "Installation did not finish.");
    internal static string CannotWrite(string path) => Pick($"写不进这个文件：{path}", $"Could not write this file: {path}");
    internal static string Reason(string systemMessage) => Pick($"原因：{systemMessage}", $"Reason: {systemMessage}");
    internal static string SystemMessage(Exception error)
    {
        if (error is UnauthorizedAccessException)
            return Pick("访问被拒绝。", "Access is denied.");
        if (OperatingSystem.IsWindows() && error is IOException && (error.HResult & 0xffff) is 32 or 33)
            return Pick("另一个程序正在使用这个文件。", "Another program is using the file.");
        return error.Message;
    }
    internal static string DamagedPackageFile(string path) =>
        Pick($"安装包里的文件损坏：{path}", $"This file in the download is damaged: {path}");
    internal static string InstallRetry => Pick(
        "关掉游戏和正在使用这个文件夹的程序（压缩软件、杀毒软件的扫描），再选一次安装。重复安装不会弄坏什么。",
        "Close the game and anything using that folder (archive tools, antivirus scans), then choose install again. Installing twice is harmless.");
    // 强调（红）
    internal static string PackageIncomplete(string missingFile) => Pick(
        $"安装包不完整，缺少：{missingFile}",
        $"The download is incomplete. Missing: {missingFile}");
    internal static string PackageIncompleteHow => Pick(
        "在 Steam 创意工坊取消订阅 DTMAPI，再重新订阅，等下载完成后重新运行安装器。",
        "Unsubscribe from DTMAPI in the Steam Workshop, subscribe again, wait for the download to finish, then run the installer again.");

    // 卸载

    internal static string UninstallConfirm => Pick(
        "卸载会删除 DTMAPI 的程序文件。Mod 的设置、存档和订阅的 Mod 都留着。\n输入 y 后按回车确认，直接按回车取消：",
        "Uninstalling removes DTMAPI's program files. Mod settings, saves and subscribed mods are kept.\nType y and press Enter to confirm, or just press Enter to cancel: ");
    internal static string UninstallCancelled => Pick("没有卸载。", "Nothing was removed.");
    // 强调（绿）
    internal static string UninstallDone => Pick("卸载完成。", "Uninstalled.");
    internal static string SavesUntouched => Pick("存档和订阅的 Mod 没有动。", "Saves and subscribed mods were not touched.");
    internal static string NothingToUninstall => Pick("这个游戏里没有装 DTMAPI。", "DTMAPI is not installed in this game.");
    internal static string KeptConfig(string path) => Pick(
        $"Mod 的设置留在这里，重新安装后还能用：{path}",
        $"Mod settings were kept here and will be used again after a reinstall: {path}");
    internal static string KeptBepInEx => Pick(
        "BepInEx 留着，下面这些插件还要用它：",
        "BepInEx was kept because these plugins still need it:");
    // 强调（红）
    internal static string UninstallIncomplete => Pick("还有文件没删掉：", "Some files could not be removed:");
    internal static string UninstallRetry => Pick(
        "关掉游戏和正在使用这些文件的程序，再选一次卸载。",
        "Close the game and anything using these files, then choose uninstall again.");

    // 导出日志

    // 强调（绿）。路径单独一行。
    internal static string LogsExported => Pick("日志已导出到：", "Logs exported to:");
    internal static string LogsHowToSend => Pick(
        "反馈问题时把这个文件发给作者。里面有你的系统用户名和本机路径，介意的话先打开看一眼。",
        "Send this file when you report a problem. It contains your user name and local paths, so check it first if that matters to you.");
    internal static string LogSkipped(string path) => Pick($"这个文件读不了，没有放进去：{path}", $"Could not read this file, so it was left out: {path}");
    internal static string LogsNothing => Pick(
        "还没有日志。装好 DTMAPI 并从 Steam 启动过一次游戏后才会有。",
        "There are no logs yet. They appear after DTMAPI is installed and the game has been started from Steam once.");

    // 没预料到的错误

    // 强调（红）
    internal static string Unexpected => Pick("出了没预料到的错误。", "Something unexpected went wrong.");
    internal static string UnexpectedHow => Pick(
        "把上面这段文字截图或复制下来，再选“导出日志”，一起发给作者。",
        "Take a screenshot or copy the text above, choose “Export logs”, and send both to the author.");

    // 命令行

    internal static string Usage => Pick(
        "用法：不带参数打开菜单；或者直接写要做的事：install、uninstall、export-logs。\n" +
        "  --game-path <文件夹>   自动找不到游戏时用",
        "Usage: run without arguments for the menu, or name the action: install, uninstall, export-logs.\n" +
        "  --game-path <folder>   only needed when the game is not found automatically");
}
