# 用 AI 写 DTMAPI Mod

这份文件给帮作者写《多洛可小镇》Mod 的 AI 读，作者自己也看一遍。`dtmapi-author new codemod` 会把它放进新工程，文件名是 `AGENTS.md`。用别的工具时，把它放到你的 AI 会读的位置，或者整份贴给它。

下面的"你"指 AI。规则来自 2026 年 8 月到 11 月玩家实际报上来的问题。

## 先知道这些

- DTMAPI 的接口都在 `DTMAPI.Abstractions.dll` 里，常用的列在下面"常用接口"。名字像星露谷的 SMAPI（`helper.Events`、`helper.Monitor`），但不是 SMAPI：下面没列、你又没在 DLL 里看到的成员，不要写。
- DTMAPI 不包装游戏逻辑。要改游戏的行为，用 Harmony 给游戏的方法打补丁。
- 游戏的类型和成员以作者电脑上的 `<游戏目录>/DolocTown_Data/Managed/Assembly-CSharp.dll` 为准。用 ILSpy 或 dnSpy 打开看。你自己看不了，就请作者把反编译出来的那个类贴给你。不凭印象写类名、方法名、参数和 ID。
- 目标框架是 `netstandard2.0`，跑在 Unity 的 Mono 上。DTMAPI 的接口和游戏对象只在主线程上用；后台线程算完的结果，在 `UpdateTicked` 回调里取。
- DTMAPI、游戏、Unity、Harmony、BepInEx 的 DLL 由游戏和 DTMAPI 提供。引用时写 `Private="false"`，不放进包里。
- 代码不会热更新：重新编译，关掉游戏，部署，再启动。
- 玩家在标题页勾选 Mod 后，`Entry` 当场执行，这时游戏早就启动完了。`GameLaunched` 会单独给这个 Mod 补发一次。
- 日志在 `<游戏目录>/DTMAPI/logs/latest.log`，所有 Mod 写同一个文件。玩家反馈问题时导出的就是它。

## 常用接口

```csharp
using System;
using System.Runtime.Serialization;
using DTMAPI.Abstractions;

namespace DtmApiMod;

public sealed class ModEntry : DtmMod, IDisposable
{
    private Config config = new Config();

    public override void Entry(IDtmHelper helper)
    {
        // 配置：存在 <游戏目录>/DTMAPI/config/ 里，随时可以写。
        config = helper.ReadConfig<Config>();

        // 按键：注册后玩家能在设置页改；设置页开着时不会触发。
        var toggle = helper.Input.RegisterKeybind("toggle", config.ToggleKey, DtmInputScope.Gameplay);
        helper.Events.Input.KeybindPressed += (_, e) => { if (e.KeybindId == "toggle") config.Enabled = !config.Enabled; };

        // 事件。回调里抛出的异常由 DTMAPI 接住，记在这个 Mod 名下。
        helper.Events.GameLoop.GameLaunched += (_, __) => { };          // 标题页就绪
        helper.Events.GameLoop.UpdateTicked += (_, __) => { };          // 每帧
        helper.Events.GameLoop.OneSecondUpdateTicked += (_, __) => { }; // 每秒
        helper.Events.GameLoop.ReturnedToTitle += (_, __) => { };       // 回到标题页
        helper.Events.Save.SaveLoaded += (_, e) => { };                 // 读档完成，e.SaveSlot、e.IsNewGame
        helper.Events.Save.SaveSaving += (_, e) => { };                 // 游戏正要保存
        helper.Events.Save.SaveSaved += (_, e) => { };                  // 游戏保存成功

        // 设置页。显示的文字都传函数，游戏换语言后会重新取。
        var menu = helper.ModRegistry.GetApi<IDtmConfigMenuApi>("DTMAPI.ModConfigMenu");
        if (menu != null)
        {
            menu.Register(helper.ModManifest, () => config = new Config(), () =>
            {
                helper.WriteConfig(config);
                toggle.Update(DtmKeybindList.Parse(config.ToggleKey), DtmInputScope.Gameplay);
            });
            menu.AddBoolOption(helper.ModManifest, () => T(helper, "enabled", "启用"), () => "", () => config.Enabled, v => config.Enabled = v);
            menu.AddNumberOption(helper.ModManifest, () => T(helper, "speed", "速度"), () => "", () => config.Speed, v => config.Speed = v, 0, 10, 0.5);
            menu.AddKeybindOption(helper.ModManifest, () => T(helper, "key", "开关按键"), () => "", () => config.ToggleKey, v => config.ToggleKey = v);
        }

        helper.Monitor.Log("已加载。");
    }

    // 文字放在包里的 i18n/schinese.json、i18n/english.json 等文件，跟游戏语言走。
    private static string T(IDtmHelper helper, string key, string fallback) => helper.Translation.Get(key, fallback);

    // Entry 失败时和退出游戏时各调用一次。自己的清理写在这里。
    public void Dispose() { }

    [DataContract]
    public sealed class Config
    {
        [DataMember] public bool Enabled { get; set; } = true;
        [DataMember] public double Speed { get; set; } = 1.0;
        [DataMember] public string ToggleKey { get; set; } = "F9";
    }
}
```

还有 `AddTextOption`、`AddChoiceOption`、`AddButton`、`AddSectionTitle`、`AddParagraph`，以及读取某个按键当前状态的 `helper.Input.IsDown`。完整接口用 ILSpy 看 `DTMAPI.Abstractions.dll`。

## 规则

1. **游戏的成员先看再写。** 打补丁前，在反编译里确认类、方法、参数和返回值。补丁打在具体类的具体方法上，不打接口方法和抽象方法。游戏更新以后重新编译一次：字段或参数里用到的游戏类型没了，整个 DLL 都可能出问题，表现是新档黑屏这类和你的功能看起来无关的故障。
2. **补丁装不上，要让玩家看得见。** 在 `Entry` 里装补丁。这个 Mod 离不开的补丁装不上，就让异常抛出去：设置页的 Mod 列表会显示"加载失败"和原因。只影响一个小功能的，用 `helper.Monitor.Log(..., LogLevel.Error)` 写明哪个功能没起来、缺的是哪个成员，其他功能照常。不要记一行日志就当作加载成功。
3. **每个补丁回调在入口接一层异常。** 只接自己代码的异常，用 `helper.Monitor.LogOnce(回调名, 说明 + 异常, LogLevel.Error)` 记第一次。出错时还没改动游戏状态，就让游戏原来的逻辑照常执行（前置补丁返回 `true`）。已经扣了材料、发了东西的，停掉这次操作，不重做也不退还。
4. **玩法数据跟着游戏存档走。** 物品、装备、进度这类数据：`SaveLoaded` 时读，游玩中只放在内存里，`SaveSaving` 时写。写进游戏存档自己的数据里，不另存文件。另存的文件不会跟着存档一起回档、删除、云同步，玩家换电脑或读旧档以后数据就对不上。公开源码里的 `mods/MoreEquipmentSlots` 把数据写进游戏的对话变量存储（`DialogueVariableStorage`），可以照着做。配置和按键不算玩法数据，随时可以写。
5. **读档时数据对不上，保住原数据。** 自己的设备被拆了、物品 ID 不存在、数据格式读不懂：停掉这个功能，告诉玩家原因，原数据原样留着。不要崩溃，也不要拿空数据去覆盖。
6. **不要替玩家保存。** 需要保存时让玩家自己去睡觉或用存档菜单。确实要调用游戏的保存，先确认玩家在存档里、房间已经加载好。有 Mod 在房间没就绪时保存，把存档写坏过。
7. **设置保存后就用新值。** 玩家在存档里也能打开设置页，保存时游戏正停在那一刻。保存回调里把新值交给正在运行的代码，不要只在启动时读一次。必须重启才生效的那一项，加完后调用 `(menu as IDtmConfigMenuRestartApi)?.RequireRestartForLastOption(helper.ModManifest)`，玩家关设置页时会看到提示。把上限改小时，已经超过新上限的旧数据要保住：有 Mod 把堆叠上限从 999 降到 99 以后，玩家原有的大堆被截成了 99。
8. **功能自己停下时，说明原因。** 条件不满足而停止（比如检测到玩家移动就停止自动操作），在游戏里给一句提示，或者写一行日志。玩家只看到"没反应"时会当成 Bug 来报。
9. **日志只用 `helper.Monitor`。** 不自己建日志文件，不加"详细日志"开关。Info 记加载完成、功能启停；Warn 记哪个东西用不了、接下来会怎样；Error 记失败的操作和完整异常。每帧都会走到的地方用 `LogOnce`。不记按键、每帧、每次补丁被调用。
10. **manifest 里的最低版本写你测过的版本。** `MinimumDTMApiVersion` 写低了，旧版本上的玩家会看到加载失败。

## 交给作者之前

你多半不能自己启动游戏，所以每次改完，给作者这几样：

- 怎么编译和部署（`dotnet build`，再 `dtmapi-author deploy`），游戏要先关掉。
- 进游戏后具体点什么、按什么，应该看到什么。用玩家的入口来试：从标题页读档，实际按那个键、开那个界面。
- 改了存档数据的，至少试这四样：不保存就退出再进；读一个装这个 Mod 之前的旧档；删档后在同一个槽新建；保存、退出、再读档。
- 要发到创意工坊的，用 `dtmapi-author pack` 打出来的包，在一份干净的游戏上试一遍，不要只看编译通过。
- 出了问题，请作者把 `<游戏目录>/DTMAPI/logs/latest.log` 发给你。先读日志开头那一段：DTMAPI 版本、每个 Mod 加载成没成；再找自己 Mod 名下的 Error。
