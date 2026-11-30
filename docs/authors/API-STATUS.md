# API 兼容范围

- 支持以 0.6.0 及以后版本为目标的 Mod。0.7.7 删除了一批接口，调用这些接口的 Mod 需要按迁移说明修改并重新编译。
- 0.6.0 之前的 API 和用它编译的 Mod 不再维护。
- 0.7.5 删掉的旧类型列在 [RetiredPublicTypes.txt](../../tests/DTMAPI.Core.Tests/RetiredPublicTypes.txt)，不会恢复。程序集版本号还是 `0.5.3.0`，这不表示仍支持 0.5.x 的接口。
- SDK 只带当前版本的引用程序集。要对照旧版本的接口，看 git 的版本标签。

各项改动和替代做法见[迁移说明](MIGRATION.md)。
