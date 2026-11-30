using DolocTown;

namespace DTMAPI.SettingsUi
{
    // 画布由设置页绘制。游戏状态机负责暂停、菜单输入和返回上一状态。
    internal sealed class InGameSettingsState : DolocGameUiState
    {
        internal void Close() => gameController.WaitToPopState(this);

        protected override void Show() { }
        protected override void Hide() { }
    }
}
