# 模态弹窗

在主线程上从自己的 UI helper 获取 IUiModalSessions，打开弹窗并保存返回的句柄。

```csharp
IUiModalSessions modals = helper.UI as IUiModalSessions
    ?? throw new InvalidOperationException("This Mod requires modal sessions from Runtime 0.7.5.");
DtmModalOpenResult result = modals.OpenModal("Author.MyMod.Panel");
IUiModalSession? session = result.Session;
if (session == null)
    helper.Monitor.Log("Panel was not acquired: " + result.Status);
```

Opened 表示已打开。再次打开自己的同名弹窗会得到 AlreadyOpen，两个句柄指向同一次打开。其他菜单占用时返回 Busy，此时 Session 为空。

用 Session.IsOpen 判断弹窗是否仍然打开。关闭时先清理自己的界面、焦点和原生输入，再调用 Close 或 Dispose。Close 返回本次是否关闭成功。已经关闭的旧句柄可以重复释放，也可以在同名弹窗重新打开后释放。

平台根据弹窗所属的 Mod 分发快捷键。Mod 负责绘制界面、处理原生输入和恢复焦点。
