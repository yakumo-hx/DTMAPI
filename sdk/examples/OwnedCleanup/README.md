# 清理失败后重试

这个示例模拟两项需要恢复的设置，其中一项在第一次恢复时故意失败。你可以在标题页重试，并从日志看到两项设置各自的结果。

从公开源码的 `sdk/examples/OwnedCleanup/` 取出 `ModEntry.cs` 和 `CleanupDemo.cs`。在该目录打开 PowerShell，把前两行改为本机 SDK 解压目录和游戏目录。

```powershell
$sdk = 'D:\DTMAPI-AuthorSdk'
$game = 'D:\Steam\steamapps\common\Doloc Town'
$work = Join-Path $PWD 'OwnedCleanupMod'
& "$sdk\dtmapi-author.exe" new codemod $work --id Samples.OwnedCleanup
Copy-Item .\*.cs $work -Force
dotnet build $work
& "$sdk\dtmapi-author.exe" deploy "$work\package" --game-root $game
```

部署前先退出游戏。启动游戏后，在标题页的 Mod 页面勾选 `Samples.OwnedCleanup`，关闭页面。游戏目录的 `DTMAPI/logs/latest.log` 会出现 `Cleanup example ready.`。

在标题页按一次 F9。日志里的 `hooks=Disposed` 表示第一项已清理，`motion=Failed` 表示第二项恢复失败。再按一次 F9，两项都应显示 `Disposed`，倍率恢复为 1，尝试恢复的次数为 2。继续按 F9，次数保持不变。

编写自己的 Mod 时，把每个需要恢复的动作交给 `IDtmOwnedResources.Register`。调用返回对象的 `Dispose()` 后，查看它的 `Status`。如果恢复失败，可以用同一个对象重试。
