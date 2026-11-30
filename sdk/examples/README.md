# 作者 SDK 示例

[给旧配置里的字段改名](LegacyConfig/README.md)演示如何保留玩家的开关和倍率。[清理失败后重试](OwnedCleanup/README.md)演示如何再次执行失败的恢复动作。

这两个示例的源码在公开仓库的 `sdk/examples/` 下。按各自的说明用 SDK 新建工程，把示例中的两个 C# 文件复制到工程根目录，覆盖生成的 `ModEntry.cs`。运行 `dotnet build` 后，把生成的 `package` 目录部署到游戏。如果要分发 ZIP，用 `dtmapi-author pack` 压缩该目录。
