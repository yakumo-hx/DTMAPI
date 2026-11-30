DTMAPI-多平台

==================== 简体中文 ====================

DTMAPI-多平台是 DTMAPI 的多平台安装包，支持 Windows x64、Steam Deck 和普通 Linux x64，并提供 macOS CrossOver 的实验安装方式。创意工坊的“DTMAPI”和“DTMAPI-多平台”两个条目里是同一份文件。

功能 Mod 仍需在游戏官方 Mod 页面订阅并启用。正常安装并成功加载后，标题页左上角的小图标可以打开 DTMAPI 配置菜单。

有设置的 Mod，打开 Mod 配置修改：标题菜单里的“Mod 配置”入口、左上角的小图标都可以打开，标题页和存档里也可以按 F8 打开。

【如何找到安装包文件夹】

Steam 库 -> 多洛可小镇 -> 右侧齿轮（设置）-> 属性 -> 已安装文件 -> 浏览。打开后的游戏目录通常类似：
<Steam 库>/steamapps/common/Doloc Town

返回上级的 <Steam 库>/steamapps，然后进入（订阅的是“DTMAPI”就是前一个，“DTMAPI-多平台”是后一个）：
workshop/content/2285550/3743016467
workshop/content/2285550/3792681186

【Windows x64】

1. 先退出游戏。
2. 双击 DTMAPI-Installer.exe，会打开一个黑色的窗口。安装器会自己找到游戏，不用填路径。
3. 按键盘上的 1，再按回车。第一项会按情况写成“安装”“更新到”或“重新安装”。
4. 出现绿色的“安装完成”后关掉窗口，从 Steam 启动游戏。标题页左上角出现 DTMAPI 小图标，就是装好了。

卸载：打开 DTMAPI-Installer.exe，按 2 再按回车，再输入 y 按回车确认。
卸载会删除 DTMAPI 的程序文件，各个 Mod 的设置、存档和订阅的 Mod 都留着。
有其他 BepInEx 插件时保留 BepInEx，并列出这些插件。
导出日志：打开 DTMAPI-Installer.exe，按 3 再按回车。桌面上会多出一个 DTMAPI-logs 开头的 zip 文件。
切换语言：按 4 再按回车，在简体中文和 English 之间切换。
原生 Windows 不需要填写 Linux/Proton 启动选项。

【Steam Deck / Linux x64】

1. Steam Deck 进入桌面模式。
2. 用 Dolphin 打开本项目的完整 Workshop 安装包文件夹。
3. 按 Shift+F4 打开终端；也可以点击“工具 -> 打开终端”。
4. 复制下面的命令并按回车，会出现安装器的菜单：
   bash ./dtmapi-installer.sh
5. 按 1，再按回车，等它装完。

※ 安装后必须在 Steam -> 多洛可小镇 -> 设置 -> 属性 -> 通用 -> 启动选项中完整填写： WINEDLLOVERRIDES="winhttp=n,b" %command%

没有修改启动选项，DTMAPI 不会加载。以前填过就不用再填。安装器装完也会显示这一行，可以直接从窗口里复制。

其他操作：再运行一次上面的命令，在菜单里按 2（卸载）或 3（导出日志），再按回车。也可以直接用命令：
卸载：bash ./dtmapi-installer.sh uninstall
导出日志：bash ./dtmapi-installer.sh export-logs

双击 .sh 通常只会打开文本，请使用终端命令。普通 Linux x64 的操作与 Steam Deck 相同，游戏本体仍通过 Steam Proton 运行。

【macOS + CrossOver（实验）】

1. 完全退出游戏。
2. 打开 CrossOver。
3. 在左侧选择已经安装了 Windows Steam 和游戏的 Bottle，名称通常可能是 Steam。不要新建空 Bottle。
4. 点击右侧的 Run Command（运行命令）。
5. 点击 Browse（浏览）。
6. 找到本项目的完整 Workshop 安装包文件夹。
7. 选择 DTMAPI-Installer.exe。
8. 在打开的窗口里按 1，再按回车，等出现“安装完成”。

随后设置 winhttp 覆盖：

1. 回到 CrossOver，仍然选择同一个 Steam Bottle。
2. 打开 Wine Configuration；不同 CrossOver 版本中，它可能位于 Bottle Actions 或 Control Panels 下。
3. 切换到 Libraries 选项卡。
4. 在新增函数库覆盖的位置输入 winhttp。
5. 点击 Add。
6. 选中列表中的 winhttp，点击 Edit。
7. 将加载方式设为 Native, then Builtin。
8. 点击 Apply，再点击 OK。
9. 从这个 Bottle 中正常启动 Steam 和游戏。

【共同说明】

从 0.7.6 或更早的版本更新：原来的 1_install_dtmapi 等几个文件已经换成这一个安装器，直接运行它就行，不用先卸载。

安装器未代码签名，请仅从多洛可小镇的创意工坊订阅。遇到问题请附安装器窗口里的文字（截图即可）、导出的日志 zip、系统版本，以及 Proton 或 CrossOver 版本。

==================== 繁體中文 ====================

DTMAPI-多平台是 DTMAPI 的多平台安裝包，支援 Windows x64、Steam Deck 和一般 Linux x64，並提供 macOS CrossOver 的實驗安裝方式。創意工坊的「DTMAPI」和「DTMAPI-多平台」兩個項目裡是同一份檔案。

功能 Mod 仍需在遊戲官方 Mod 頁面訂閱並啟用。正常安裝並成功載入後，標題頁左上角的小圖示可以開啟 DTMAPI 設定選單。

有設定的 Mod，開啟 Mod 設定修改：標題選單中的「Mod 設定」入口、左上角的小圖示都可以開啟，標題畫面和存檔裡也可以按 F8 開啟。

【如何找到安裝包資料夾】

Steam 收藏庫 -> 多洛可小鎮 -> 右側齒輪（設定）-> 內容 -> 已安裝檔案 -> 瀏覽。開啟後的遊戲目錄通常類似：
<Steam 收藏庫>/steamapps/common/Doloc Town

返回上層的 <Steam 收藏庫>/steamapps，然後進入（訂閱的是「DTMAPI」就是前一個，「DTMAPI-多平台」是後一個）：
workshop/content/2285550/3743016467
workshop/content/2285550/3792681186

【Windows x64】

1. 先結束遊戲。
2. 雙擊 DTMAPI-Installer.exe，會開啟一個黑色的視窗。安裝程式會自己找到遊戲，不用填路徑。
3. 按鍵盤上的 1，再按 Enter。第一項會依情況寫成「安裝」「更新到」或「重新安裝」。
4. 出現綠色的「安裝完成」後關掉視窗，從 Steam 啟動遊戲。標題畫面左上角出現 DTMAPI 小圖示，就是裝好了。

解除安裝：開啟 DTMAPI-Installer.exe，按 2 再按 Enter，再輸入 y 按 Enter 確認。
解除安裝會刪除 DTMAPI 的程式檔案，各個 Mod 的設定、存檔和訂閱的 Mod 都會保留。
有其他 BepInEx 外掛時保留 BepInEx，並列出這些外掛。
匯出日誌：開啟 DTMAPI-Installer.exe，按 3 再按 Enter。桌面上會多出一個 DTMAPI-logs 開頭的 zip 檔案。
切換語言：按 4 再按 Enter。安裝程式只有簡體中文和 English 兩種文字。
原生 Windows 不需要填寫 Linux/Proton 啟動選項。

【Steam Deck / Linux x64】

1. Steam Deck 進入桌面模式。
2. 使用 Dolphin 開啟本項目的完整 Workshop 安裝包資料夾。
3. 按 Shift+F4 開啟終端機；也可以點選「工具 -> 開啟終端機」。
4. 複製下列命令並按 Enter，會出現安裝程式的選單：
   bash ./dtmapi-installer.sh
5. 按 1，再按 Enter，等它裝完。

※ 安裝後必須在 Steam -> 多洛可小鎮 -> 設定 -> 內容 -> 一般 -> 啟動選項中完整填寫： WINEDLLOVERRIDES="winhttp=n,b" %command%

若未修改啟動選項，DTMAPI 不會載入。以前填過就不用再填。安裝程式裝完也會顯示這一行，可以直接從視窗裡複製。

其他操作：再執行一次上面的命令，在選單裡按 2（解除安裝）或 3（匯出日誌），再按 Enter。也可以直接用命令：
解除安裝：bash ./dtmapi-installer.sh uninstall
匯出日誌：bash ./dtmapi-installer.sh export-logs

雙擊 .sh 通常只會開啟文字內容，請使用終端命令。一般 Linux x64 的操作與 Steam Deck 相同，遊戲本體仍透過 Steam Proton 執行。

【macOS + CrossOver（實驗）】

1. 完全結束遊戲。
2. 開啟 CrossOver。
3. 在左側選擇已經安裝 Windows Steam 與遊戲的 Bottle，名稱通常可能是 Steam。請勿建立空白 Bottle。
4. 點選右側的 Run Command（執行命令）。
5. 點選 Browse（瀏覽）。
6. 找到本項目的完整 Workshop 安裝包資料夾。
7. 選擇 DTMAPI-Installer.exe。
8. 在開啟的視窗裡按 1，再按 Enter，等出現「安裝完成」。

接著設定 winhttp 覆寫：

1. 回到 CrossOver，仍然選擇同一個 Steam Bottle。
2. 開啟 Wine Configuration；在不同 CrossOver 版本中，它可能位於 Bottle Actions 或 Control Panels 下。
3. 切換到 Libraries 分頁。
4. 在新增函式庫覆寫的位置輸入 winhttp。
5. 點選 Add。
6. 選取清單中的 winhttp，點選 Edit。
7. 將載入方式設為 Native, then Builtin。
8. 點選 Apply，再點選 OK。
9. 從這個 Bottle 中正常啟動 Steam 與遊戲。

【共同說明】

從 0.7.6 或更早的版本更新：原來的 1_install_dtmapi 等幾個檔案已經換成這一個安裝程式，直接執行它就行，不用先解除安裝。

安裝程式未經程式碼簽署，請僅透過《多洛可小鎮》的 Steam 創意工坊訂閱。遇到問題時，請附上安裝程式視窗裡的文字（截圖即可）、匯出的日誌 zip、系統版本，以及 Proton 或 CrossOver 版本。

==================== English ====================

DTMAPI-多平台 is the multi-platform installer for DTMAPI. It supports Windows x64, Steam Deck and standard Linux x64, and offers an experimental install path for macOS with CrossOver. The Workshop items "DTMAPI" and "DTMAPI-多平台" contain the same files.

Functional mods must still be subscribed to and enabled on their official in-game Mod pages. After DTMAPI is installed and loaded successfully, use the small icon in the top-left corner of the title screen to open the DTMAPI configuration menu.

For mods with settings, open Mod config from the Mod config entry in the title menu or the small icon in the top-left corner. F8 opens it both on the title screen and in a save.

【Finding the package folder】

In Steam, open Library -> Doloc Town -> gear icon (Manage) -> Properties -> Installed Files -> Browse. The game folder normally looks like:
<Steam library>/steamapps/common/Doloc Town

Go back to <Steam library>/steamapps, then open one of these (the first if you subscribed to "DTMAPI", the second for "DTMAPI-多平台"):
workshop/content/2285550/3743016467
workshop/content/2285550/3792681186

【Windows x64】

1. Quit the game first.
2. Double-click DTMAPI-Installer.exe. A black window opens. The installer finds the game by itself, so there is no path to type.
3. Press 1 on your keyboard, then press Enter. The first menu item reads Install, Update to, or Reinstall depending on what is already there.
4. When the green "Installed" line appears, close the window and start the game from Steam. A small DTMAPI icon in the top-left corner of the title screen means it worked.

Uninstall: open DTMAPI-Installer.exe, press 2, then Enter, then type y and press Enter to confirm.
Uninstalling removes DTMAPI's program files. Mod settings, saves and subscribed mods are kept.
If other BepInEx plugins are present, BepInEx is kept and those plugins are listed.
Export logs: open DTMAPI-Installer.exe, press 3, then Enter. A zip file whose name starts with DTMAPI-logs appears on your Desktop.
Switch language: press 4, then Enter, to switch between 简体中文 and English.
Native Windows does not need the Linux/Proton launch option.

【Steam Deck / Linux x64】

1. On Steam Deck, switch to Desktop Mode.
2. Open this item's complete Workshop package folder in Dolphin.
3. Press Shift+F4 to open a terminal; you can also use Tools -> Open Terminal.
4. Paste the following command and press Enter. The installer menu appears:
   bash ./dtmapi-installer.sh
5. Press 1, then press Enter, and wait for it to finish.

※ After installation, open Steam -> Doloc Town -> Settings -> Properties -> General -> Launch Options and enter this exact line: WINEDLLOVERRIDES="winhttp=n,b" %command%

DTMAPI will not load unless the launch option is changed. Skip this if you already did it. The installer also shows this line when it finishes, so you can copy it from the window.

Other actions: run the command above again and press 2 (Uninstall) or 3 (Export logs) in the menu, then Enter. Or use the commands directly:
Uninstall: bash ./dtmapi-installer.sh uninstall
Export logs: bash ./dtmapi-installer.sh export-logs

Double-clicking a .sh file usually opens it as text, so run it from the terminal. Standard Linux x64 uses the same steps as Steam Deck; the Windows game build still runs through Steam Proton.

【macOS + CrossOver (experimental)】

1. Quit the game completely.
2. Open CrossOver.
3. In the left sidebar, select the existing Bottle that contains Windows Steam and the game. It may simply be named Steam. Do not create an empty Bottle.
4. Click Run Command on the right.
5. Click Browse.
6. Find this item's complete Workshop package folder.
7. Select DTMAPI-Installer.exe.
8. In the window that opens, press 1, then Enter, and wait for the "Installed" line.

Then configure the winhttp override:

1. Return to CrossOver and keep the same Steam Bottle selected.
2. Open Wine Configuration. Depending on your CrossOver version, it may be under Bottle Actions or Control Panels.
3. Open the Libraries tab.
4. Enter winhttp in the field for a new library override.
5. Click Add.
6. Select winhttp in the list and click Edit.
7. Set its load order to Native, then Builtin.
8. Click Apply, then OK.
9. Start Steam and the game normally from this Bottle.

【Notes for all platforms】

Updating from 0.7.6 or earlier: the old 1_install_dtmapi files have been replaced by this single installer. Just run it; there is no need to uninstall first.

The installer is not code-signed. Subscribe only through the Doloc Town Steam Workshop. When reporting a problem, include the text in the installer window (a screenshot is fine), the exported log zip, OS version, and Proton or CrossOver version.
