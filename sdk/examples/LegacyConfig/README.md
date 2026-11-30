# 给旧配置里的字段改名

这个示例读取同一份配置，把旧字段改成新名字。玩家设置过的开关和倍率会保留下来。

从公开源码的 `sdk/examples/LegacyConfig/` 取出 `ModEntry.cs`、`LegacySettings.cs` 和 `legacy.json`。在该目录打开 PowerShell，把前两行改为本机 SDK 解压目录和游戏目录。

```powershell
$sdk = 'D:\DTMAPI-AuthorSdk'
$game = 'D:\Steam\steamapps\common\Doloc Town'
$work = Join-Path $PWD 'LegacyConfigMod'
& "$sdk\dtmapi-author.exe" new codemod $work --id Samples.LegacyConfig
Copy-Item .\*.cs $work -Force
dotnet build $work
& "$sdk\dtmapi-author.exe" deploy "$work\package" --game-root $game
```

部署前先退出游戏。启动游戏后，在标题页的 Mod 页面勾选 `Samples.LegacyConfig`，关闭页面。游戏目录的 `DTMAPI/logs/latest.log` 会出现 `Config example: enabled=True; tool=True; fill=True`。

退出游戏，把示例的旧配置复制到这个 Mod 的配置文件。

```powershell
Copy-Item .\legacy.json "$game\DTMAPI\config\Samples.LegacyConfig.json" -Force
```

再次启动游戏，日志里的三个开关都应为 `False`。打开刚才复制到游戏目录的配置文件，可以看到以下变化。

| 旧字段 | 新字段 | 示例中的值 |
| --- | --- | --- |
| ToolSpeedEnabled | ToolEnabled | false |
| BottleFillSpeedEnabled | FillEnabled | false |
| BottleFillMultiplier | FillMultiplier | 3.2 |

总开关 `Enabled` 保留为 `false`，工具倍率 `ToolMultiplier` 保留为 `2.5`。文件还会多出 `SchemaVersion`，值为 1。新旧字段同时存在时，示例采用新字段。配置损坏或版本无法识别时，示例会报错并保留原文件。
