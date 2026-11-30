# 平台服务

这些平台服务由 API 0.6.2 引入，包括运行时上下文、资源清理和命令。普通 netstandard2.0 工程引用所需 API DLL，并声明实际最低 Runtime 版本即可。SDK 不是使用前提；旧 0.5.5 引用没有这些类型。

## 获取服务与生命周期

在 `Entry` 中使用 `helper.GetRequiredService<T>("0.6.2", "0.6.2")` 获取必需服务，可选服务使用 `helper.GetOptionalService<T>()`。获取服务要在主线程上，而且这个 Mod 还没被收回。查找依据准确契约 Type，不按名称查找，也不会退回 Mod API registry。

`IDtmRuntimeContext.Snapshot` 是不可变快照，不包含原生对象，可在后台线程读取。`IsMainThread` 描述当前调用线程。快照先发布，再同步通知 `Subscribe` 订阅者。加载失败也会消耗一个 save epoch；房间切换会先使 world epoch 失效，再发布下一个就绪世界。`SaveLoaded` 仍是原有加载回调，不表示 `WorldReady`；这两种 epoch 都不是持久存档 ID。

## 随 Mod 释放资源

`IDtmOwnedResources.Register` 在主线程上注册一个 `IDisposable` 并返回句柄。`Unregister` 解除注册，句柄的 `Dispose` 释放资源。范围失效时，平台按注册的相反顺序释放资源。一项释放失败会记录错误，其余继续。`Entry` 失败后，平台清理这个 Mod 一次并标记需要重启。退出游戏时不释放这些资源；退出时要做的事写在 Mod 的 `Dispose` 里。

[清理失败后重试示例](../../sdk/examples/OwnedCleanup/README.md)演示单项失败、其余继续、状态检查及重试。

## 命令

`IDtmCommands.Register("status", handler, scope, description, parameters, alias)` 注册规范名称 `UniqueID/status`。名称和别名比较不区分大小写；别名冲突会失败，不覆盖先前注册。`GetHelp` 返回只读快照。`Execute` 在主线程执行，并检查注册时指定的范围。handler 收到 request ID、owner ID、只读参数及 `WriteLine`。在 handler 返回前用 `WriteLine` 写入各行输出。解析器支持带引号参数、反斜杠转义和空引号参数；输入不是 shell 命令或脚本。

存在注册命令时，Mod 设置页的 Mod 列表页下方会显示命令输入框。用 `help` 查看名称；界面显示简短输出，完整输出写入日志。Mod 也可以调用 `IDtmCommands.Execute`。修改代码或内容后重新部署并重启游戏，再查看 Runtime 日志。
