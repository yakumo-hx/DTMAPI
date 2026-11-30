# 迁移到 0.7.7

代码 Mod 引用 `DTMAPI.Abstractions.dll`。配置菜单接口也在该程序集中。畜牧和音频内容写在 `PackData/content.json` 里。

Runtime 移除了 `DTMAPI.MonsterContent`。代码 Mod 请移除对它的引用。内容包可以删掉 `PackData/content.json` 的 `monsters` 分区。Runtime 跳过这个分区，仍会读取同一文件中的动物和音频。

命令参数和输出、资源和上下文注册都取消了固定配额。

在主线程调用命令，从其他线程调用 `IDtmCommands.Execute` 会抛出异常。后台计算完成后，在主线程的更新回调里取回结果。

调试本地包时，在游戏的官方 Mod 页启用本地副本并关闭同 ID 的工坊副本。SDK 已删除 `dtmapi-author source` 命令，Runtime 只读取官方启用状态和顺序。

将清理逻辑放在 Mod 的 `IDisposable.Dispose`。退出时按加载的相反顺序各调用一次。`Entry` 失败时先调用该实例的 `Dispose`，再按注册的相反顺序收回已注册的内容，重启后才能重新加载。退出时平台只调用 `Dispose`，不再释放用 `IDtmOwnedResources.Register` 注册的资源。

排查启动或补丁错误时，直接查看游戏内导出 ZIP 中的原始日志。Runtime 不再创建 `DTMAPI/evidence` 目录。

用到下表接口的 Mod，请更新引用程序集，调整调用后重新编译。

| 删除的接口 | 作者改法 |
| --- | --- |
| `IDtmHelper.Diagnostics`、`IDiagnosticsHelper`，`IEventsHelper.Diagnostics`、`IDiagnosticsEvents`、`LogExportedEventArgs`、`HookStatusChangedEventArgs` | 用 `helper.Monitor` 记录本 Mod 的信息。记录证据、日志导出通知和 Hook 状态变更通知没有替代。 |
| `IDtmDiagnosticsApi`、`IDtmDiagnosticsSnapshot`、`IDtmErrorInfo`、`IDtmWarningInfo`、`IHookStatusInfo`、`IDtmLoadedModInfo`、`IDtmModStatusInfo`、`IDtmFeatureStatusInfo` | 没有替代。平台不再记录 Hook 状态和功能状态。错误写在日志里，玩家在设置页的 Mod 列表看每个 Mod 的状态和原因。查已加载的 Mod 用 `helper.ModRegistry`。 |
| `IUiHelper.OpenDtmApiStatusPage`、`OpenModListPage`、`OpenErrorPage`、`OpenHookStatusPage`、`ExportLogs` | 没有替代。玩家在设置页的 Mod 列表看每个 Mod 的状态和原因，在日志页导出日志。打开配置页仍用 `OpenConfigPage`。 |
| `IWorkshopHelper.GetOfficialMods`、`IsOfficialEnablementManaged`、`GetEnablementHint`，`IWorkshopModInfo.CanDTMApiToggle`、`IsEnabledByOfficialPath` | 查 `DTMAPI` 包用 `GetDtmApiMods`。查询全部官方包、查询启用方式和提示没有替代。启停由玩家在官方 Mod 页操作。 |
| `IInputHelper.RegisterButton`、`UnregisterButton`、`GetRegisteredButtons`、`GetSuppressedButtons`、`GetState` 和 `DtmButtonState` | 用 `RegisterKeybind` 注册快捷键，释放返回的 `IInputRegistration` 即可取消。用 `IsDown`、`WasPressed`、`WasReleased` 查询物理键。枚举注册键和抑制键没有替代。 |
| `IInputEvents.ButtonPressed`、`ButtonReleased`、`KeybindReleased`，`ButtonPressedEventArgs`、`ButtonReleasedEventArgs`、`KeybindReleasedEventArgs` | 订阅 `KeybindPressed` 接收已注册快捷键的按下事件。需要检测松开时，在帧更新中调用 `WasReleased` 或 `DtmKeybindList.JustReleased`。 |
| `IEventsHelper.UI`、`IUiEvents.MenuOpened`、`MenuClosed`，`MenuOpenedEventArgs`、`MenuClosedEventArgs` | 全局菜单开关通知没有替代。自己的模态弹窗可用返回的 `IUiModalSession.IsOpen` 查询状态。`OpenModal` 不再返回 `DtmModalOpenStatus.Interrupted`，这个值一并删除。 |
| `IContentQueryHelper.TryReadTextAsset`、`GetKnownContentTypes`、`IContentAssetInfo.ContentType` | 用 `FindAssets("json")` 这样按扩展名查询包文件（不带点，现在收录 json、png、txt、csv），按 `RelativePath` 选出文件后从 `SourcePath` 读取；几个 Mod 有同名文件时看 `SourceModId`。枚举全部类型没有替代。 |
| `IConfigHelper.RegisterMigration` | 在自己的配置中保存版本，读入后转换，用 `WriteConfig` 写回。见[旧配置字段改名示例](../../sdk/examples/LegacyConfig/README.md)。 |
| `IVersionedConfigHelper` | 没有替代，改用 `ReadConfig`、`WriteConfig`。旧数据不会自动搬过去：它在 `DTMAPI/config/versioned/` 下按 Mod 分目录存（目录名是 Mod ID 的摘要），文件外层带 `SchemaVersion`，原来的配置是 `Payload` 里的 JSON 字符串。要沿用旧值，自己读出来再用 `WriteConfig` 写一次。 |
| `IOwnerFileHelper`、`IModResourceHelper`、`IGlobalDataHelper`、`OwnerDataResult` 和 `OwnerDataStatus`，扩展方法 `helper.GetOwnerFiles()`、`GetGlobalData()`、`GetModResources()` | 读取自己的包时用 `GetDtmApiMods` 找到本包的 `RootPath`，再用 System.IO 读取。全局数据存储没有替代；旧数据留在 `DTMAPI/global-data/` 下，升级后还在，玩家卸载 DTMAPI 时会删掉。 |
| `IDtmInputDiagnostics`、`DtmInputAudience`、`DtmInputBindingInfo`、`DtmInputContextSnapshot`，`IDtmTranslations`、`DtmLanguageSnapshot`、`DtmTranslationResult` | 快捷键冲突查询、输入诊断和语言变更通知没有替代。读取译文用 `helper.Translation.Get`，需要时自行替换参数。 |
| `IDtmScheduler`、`IDtmScheduledWork` | 主线程延后执行可订阅 `UpdateTicked`，在回调里检查时间或读取已完成的后台任务。公开的调度队列没有替代。`IDtmRuntimeContext`、`IDtmCommands`、`IDtmOwnedResources` 继续可用。 |
| `IContentHostService`、`IContentPack`、`IContentPackActivation`，扩展方法 `helper.GetContentHost()`，manifest 的 `ContentPackFor` | 第三方代码 Mod 托管内容包没有替代。原生内容放 `Content/`，内置畜牧、音频模块读取 `PackData/content.json`。 |
| `ICropHarvestingApi`、`CropHarvestRequest`、`CropHarvestResult`、`CropHarvestTargetResult`、`CropHarvestTargetKind`、`CropHarvestTargetStatus`，`IPanoramaCameraApi`、`BridgeFeatureStatus` 和 `DtmColor` | 没有替代。 |
| `DtmApiStatus` 和 `DtmApiStatusAttribute` | 没有替代。各版本的接口变动见更新记录。 |
| `IDtmConfigMenuApi.ConfigureDiagnostics` | 没有替代。同一个接口新加了 `OnPageRegistered`：自己实现 `IDtmConfigMenuApi` 的代码要补上这个成员，只调用它的 Mod 不用改。 |

## 从 0.7.0 迁移到 0.7.5

0.7.5 是一个破坏性版本。用 0.6.0 及以后的 API 编译、又没用到下面删掉的接口的代码 Mod，不用改就能继续加载。用到了删掉的接口，或者想换新的 manifest 格式，按这里改。

### 工程

1. 用普通的 `Microsoft.NET.Sdk` 工程，目标 `netstandard2.0`。删掉旧 SDK 要求的 Author props/targets、`NoStdLib`、`dtmapi.author.json` 和编译时的检查 target。
2. DTMAPI、游戏、Unity、Harmony、BepInEx 的程序集都用普通 `Reference`，设 `Private=false`。要用游戏的非公开类型，用 `dtmapi-author native-references` 生成引用，见[游戏程序集引用](NATIVE-REFERENCES.md)。
3. 先 `dotnet build`，再整理包目录。`pack` 只压缩已有的目录，不再替你编译；旧的 `--build-output`、`--offline` 和 policy 参数都没有了。
4. SDK 只带 0.7.5 的引用程序集，不再能选旧的 API 版本编译。

### manifest

新格式写 `"ManifestVersion": 2`，名称、作者、版本、说明放进包根的 `info.json`：

```json
{ "name": "Hello", "author": "YourName", "version": "1.0.0", "description": "一句话说明。" }
```

- 新格式只有 DTMAPI 0.7.5 能读。玩家还在用 0.7.0 时，用新格式的 Mod 不会加载。
- 旧格式（不写 `ManifestVersion`）照样能读，版本仍从 manifest 读。
- 新格式不再需要 `CodeModKind`、`NativeContractVersion`、`DependencyContractVersion`。旧包里生成的依赖清单、引用记录文件也不再需要。
- 新格式默认的 Harmony ID 是 `<UniqueID>.Native`。想用别的，写 `HarmonyOwner`。

### 部署

- `deploy` 用目录或 ZIP 都行。它覆盖包里有的文件，包里没有的旧文件留着；要清掉旧文件，加 `--clean`。两种方式都不备份。
- `--clean` 失败时，按报错里给的完整命令重试，保留其中的 `--target`。报错里提到的临时目录装的是新包，不是旧安装的备份。
- 旧的 `--replace` 只是确认覆盖，不等于 `--clean`。

### 删掉的接口

| 删掉的 | 改用 |
| --- | --- |
| `IContentQueryHelper` 的 `GetIndexedItems`、`GetAllIndexedItems`、`GetIndexedItem`、`GetAnyIndexedItem`，以及 `IContentItemInfo` | 直接读游戏的原生物品表，名称读当前的原生 Title。查询已加载的 Mod 包里的文件用 `FindAssets`。 |
| `IMailDeliveryApi`、`MailItemDeliveryRequest`、`MailItemDeliveryResult` | 自己调用游戏的邮件接口。 |
| `CropHarvestScope` 和旧的 Include 过滤开关 | 0.7.5 可用 `MaxHarvests` 指定收获数量。0.7.7 已删除批量收获接口，没有替代。 |
| `IEquipmentSlotsApi` | 更多装备槽 2.0 不再通过平台提供接口。 |
| `DtmApiDisposition` 和它的 attribute；`DtmApiStatus` 的 `Proposed`、`Verified`、`Disabled`、`StableCandidate` | 0.7.7 已删除全部稳定级别标注。 |
| 作者会话和 SDK 的 `session` 命令 | 改完重新编译、部署、重启游戏，看日志。标题页的命令输入框和 `IDtmCommands` 还在。 |
| 0.7.5 删掉的其他旧类型 | 清单在 [RetiredPublicTypes.txt](../../tests/DTMAPI.Core.Tests/RetiredPublicTypes.txt)，不会恢复，也没有转发的空壳。 |

### 行为变化

**勾选后当场加载。** 在标题页的 Mod 页面勾选、关闭页面后，新勾选的 Mod 当场加载：先执行 `Entry`，再只给它补发一次 `GameLaunched`。别的 Mod 不会再收到 `GameLaunched`，也不补发 `SaveLoaded`。之后发出 `ModListChanged`。

- 需要在游戏一启动就打补丁或初始化的 Mod，在 manifest 写 `"RequiresRestart": true`。
- 依赖的 Mod 要等重启，依赖它的 Mod 也一起等。缺的依赖装上以后再加载。
- 取消勾选的 Mod 这次继续运行，重启后停用；重启前勾回来，就不用重启。换版本或换来源要重启。
- `ModRegistry.IsLoaded` 和 `GetApi` 反映这次实际加载了什么。

**事件和线程。** 公开 API 只能在主线程调用；在 `UpdateTicked` 中取回后台任务结果。事件在主线程上同步发出，回调里新增或取消的订阅从下一次事件开始生效。`UpdateTicked` 每帧只发一次。

**自定义动物和换音效。** 0.7.0 的 `Content/DTMAPI/custom-animals.json`、`audio-replacements.json`，以及 `ICustomAnimalApi`、`IAudioReplacementApi` 都删掉了，0.7.5 不再读这两个文件。改用 `PackData/content.json` 里的 `animals`、`audio` 两节。

- 动物没有 `aiTemplate` 了。AI 日程由官方动物表的 `schedule_id` 决定；PNG 动物直接用原生的成年、幼体动画机地址。见[畜牧](ANIMAL-CONTENT.md)。
- 换音效写成 `audio.events` 里带 `replaceNativeEvent` 的事件。见[音频](AUDIO-CONTENT.md)。
