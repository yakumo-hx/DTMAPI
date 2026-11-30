using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using DTMAPI.Abstractions;
using DTMAPI.Core.Manifesting;
using DTMAPI.Core.Runtime;
using DTMAPI.Core.Services;

namespace DTMAPI.BepInExBootstrap
{
    // 画设置页的一方。实现在 DTMAPI.SettingsUi，用 Unity 类型；Bootstrap 不编译引用它。
    internal interface ITitleSettingsView
    {
        // 存档里的设置页开着：游戏停在设置页自己的菜单状态上。
        bool InGameSettingsActive { get; }
        // 人物在自由行动时进入那个菜单状态，游戏随之暂停。进不去返回 false。
        bool TryEnterGameSettings();
        // 有配置弹窗开着，或者它的关闭输入还没放完。这时不做"离开标题页"的收尾。
        bool DialogBlocking { get; }
        bool HasDrawnContent { get; }
        void Update(bool titleVisible);
        void Reset();
        void Shutdown();
    }

    // 设置页的状态和操作，不碰 Unity，单元测试直接测这里。
    internal sealed class TitleSettingsController
    {
        internal const string OwnerId = "DTMAPI.TitleSettings";

        private readonly ManifestModel manifest = new ManifestModel
        {
            UniqueID = OwnerId, Name = "DTMAPI Input", Author = "DTMAPI", Version = DtmApiRuntime.ApiVersion, Type = "RuntimeApi"
        };
        private IInputHelper? entryInput;
        private IInputRegistration? entryRegistration;
        private InputSettings inputSettings = new InputSettings();
        private bool inputSettingsRegistered;
        private bool inputOwnerClosed;
        private bool keyCaptureArming;
        private bool keyCaptureAppend;
        private int keyCaptureStartedFrame = -1;
        private Task<DtmCommandResult>? pendingCommand;
        private CancellationTokenSource? commandCancellation;

        internal TitleSettingsController(DtmApiRuntime runtime, IConfigMenuRuntime configMenu)
        {
            Runtime = runtime;
            ConfigMenu = configMenu;
            Text = new DtmUiText(runtime.LanguageSource);
        }

        internal DtmApiRuntime Runtime { get; }
        internal IConfigMenuRuntime ConfigMenu { get; }
        internal DtmUiText Text { get; }
        internal ITitleSettingsView? View { get; private set; }
        internal IManifest Manifest => manifest;

        // 画面要跟着变的时候加一。画的一方记住上次画的是哪一版。
        internal int Revision { get; private set; }
        internal string StatusMessage { get; private set; } = string.Empty;
        internal string? SelectedConfigModId { get; private set; }
        internal string? DetailTitle { get; private set; }
        internal string DetailFolder { get; private set; } = string.Empty;
        internal string DetailBody { get; private set; } = string.Empty;
        internal string? DetailReturnFocus { get; private set; }
        internal string? CapturingKeybindItemId { get; private set; }
        internal bool IsCapturingKey => CapturingKeybindItemId != null;
        // 这一帧开始时在捕获按键：被捕获的那一下不再当成菜单的确认或取消。
        internal bool WasCapturingKeyAtFrameStart { get; private set; }
        internal bool NativeTitleEntryEnabledAtStartup { get; private set; }
        internal bool InputOwnerClosed => inputOwnerClosed;
        internal string CommandLine { get; set; } = "help";
        internal string[] CommandOutput { get; private set; } = Array.Empty<string>();
        internal bool CommandRunning => pendingCommand != null;
        internal string ExportedLogPath { get; private set; } = string.Empty;

        internal bool TitleVisible => Runtime.UI.InputContext.Equals("HomePageUiState", StringComparison.OrdinalIgnoreCase);
        internal bool IsMenuOpen => Runtime.UI.IsOpen &&
            Runtime.UI.ActiveMenuId.Equals("DTMAPI." + Runtime.UI.CurrentPage, StringComparison.OrdinalIgnoreCase);

        internal string T(string key, string fallback) => Text.Get(key, fallback);
        internal void Invalidate() => Revision++;
        internal void SetStatus(string message) { StatusMessage = message; Invalidate(); }
        // 玩家换了焦点，上一条操作结果就不再显示。画面上只是提示行换字，不用重画。
        internal void DismissStatus() => StatusMessage = string.Empty;

        // 读文件、加载程序集是出错边界：界面加载不了时照常运行，只是没有设置页。
        internal void LoadView()
        {
            const string relativePath = "DTMAPI/components/settings/DTMAPI.SettingsUi.dll";
            string path = Path.Combine(Runtime.Paths.GamePath, relativePath);
            try
            {
                Assembly assembly = Assembly.LoadFrom(path);
                MethodInfo create = assembly.GetType("DTMAPI.SettingsUi.SettingsUiEntry", throwOnError: true)!
                    .GetMethod("Create", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
                View = (ITitleSettingsView)create.Invoke(null, new object[] { this })!;
            }
            catch (Exception ex)
            {
                Runtime.Diagnostics.RecordError(OwnerId, "设置页界面加载失败：" + relativePath, ex.ToString());
            }
        }

        internal void Update()
        {
            WasCapturingKeyAtFrameStart = IsCapturingKey;
            InitializeInputSettings();
            PollCommand();
            bool titleVisible = TitleVisible;
            if (!titleVisible && View?.InGameSettingsActive != true)
            {
                if (View?.DialogBlocking == true)
                {
                    View.Update(false);
                    return;
                }
                // 已经离开标题页后才到的请求也要收掉；只有空的、收完的状态才算闲着。
                if (HasTransientState())
                    ResetBoundary("离开标题页");
                View?.Update(false);
                return;
            }

            UpdateKeyCapture();
            View?.Update(titleVisible);
        }

        internal void ResetForSaveBoundary()
        {
            Runtime.ConfigDialogs.Clear();
            ResetBoundary("进入存档");
        }

        internal void ResetForTitleBoundary()
        {
            Runtime.ConfigDialogs.Clear();
            ResetBoundary("返回标题页");
        }

        internal void Shutdown()
        {
            Runtime.ConfigDialogs.Clear();
            CloseInputOwner();
            ResetBoundary("退出游戏");
            View?.Shutdown();
            View = null;
        }

        private bool HasTransientState() =>
            IsMenuOpen || IsCapturingKey || pendingCommand != null || commandCancellation != null ||
            CommandOutput.Length > 0 || StatusMessage.Length > 0 || DetailTitle != null ||
            (SelectedConfigModId != null && ConfigMenu.GetPage(SelectedConfigModId)?.HasPendingChanges == true) ||
            View?.HasDrawnContent == true;

        internal void ResetBoundary(string reason)
        {
            CancelCommand();
            CancelSelectedConfigPendingChanges(reason);
            CloseOwnedMenu();
            CancelKeyCapture();
            StatusMessage = string.Empty;
            ClearDetail();
            View?.Reset();
            Invalidate();
        }

        // ---- 打开和关闭 ----

        internal void Open()
        {
            Runtime.UI.OpenConfigPage(SelectedConfigModId);
            StatusMessage = string.Empty;
            Invalidate();
            Runtime.RuntimeMonitor.Log("已打开 Mod 配置。");
        }

        // 页签的顺序。
        internal static readonly DtmOverlayPage[] Tabs = { DtmOverlayPage.Config, DtmOverlayPage.Mods, DtmOverlayPage.Logs };

        internal void NavigateTab(int delta)
        {
            int index = Math.Max(0, Array.IndexOf(Tabs, Runtime.UI.CurrentPage));
            NavigateTo(Tabs[(index + delta % Tabs.Length + Tabs.Length) % Tabs.Length]);
        }

        internal void NavigateTo(DtmOverlayPage page)
        {
            ClearDetail();
            StatusMessage = string.Empty;
            Runtime.UI.SetPage(page);
            Invalidate();
        }

        internal void Close()
        {
            string? cancelError = CancelSelectedConfigPendingChanges("关闭配置页");
            if (cancelError != null)
            {
                SetStatus(cancelError);
                return;
            }
            CancelKeyCapture();
            Invalidate();
            if (TryShowRestartNotice()) return;
            CloseOwnedMenu();
        }

        internal void CloseOwnedMenu()
        {
            if (IsMenuOpen) Runtime.UI.Close();
        }

        private bool TryShowRestartNotice()
        {
            if (!ConfigMenu.HasUnnotifiedRestartChanges()) return false;
            var dialog = new DtmConfigDialog(T("config.restartTitle", "Restart required"),
                T("config.restartBody", "Restart the game to apply:") + "\n" + string.Join("\n\n", ConfigMenu.GetPendingRestartChanges()),
                new[] { new DtmConfigDialogButton("ok", T("dialog.ok", "Got it")) }, "ok");
            return ((IDtmConfigMenuDialogsApi)ConfigMenu).TryShowDialog(manifest, dialog, _ =>
            {
                ConfigMenu.AcknowledgeRestartChanges();
                CloseOwnedMenu();
            }, out _);
        }

        // ---- Mod 配置 ----

        // 选中的配置页：按请求的、上次选的、第一页的顺序取。selectionChanged 时列表滚到它。
        internal IConfigMenuPage? ResolveSelectedPage(IConfigMenuPage[] orderedPages, out bool selectionChanged)
        {
            selectionChanged = false;
            if (orderedPages.Length == 0) return null;
            string? requested = Runtime.UI.RequestedConfigUniqueId;
            if (requested != null && Contains(orderedPages, requested) &&
                !string.Equals(SelectedConfigModId, requested, StringComparison.OrdinalIgnoreCase))
            {
                SelectedConfigModId = requested;
                selectionChanged = true;
            }
            if (SelectedConfigModId == null || !Contains(orderedPages, SelectedConfigModId))
            {
                SelectedConfigModId = orderedPages[0].Manifest.UniqueID;
                selectionChanged = true;
            }
            IConfigMenuPage page = ConfigMenu.GetPage(SelectedConfigModId!) ?? orderedPages[0];
            if (!page.IsEditing) ConfigMenu.BeginEditing(page.Manifest.UniqueID);
            return page;
        }

        private static bool Contains(IConfigMenuPage[] pages, string uniqueId) =>
            pages.Any(page => page.Manifest.UniqueID.Equals(uniqueId, StringComparison.OrdinalIgnoreCase));

        internal void SelectConfigPage(string uniqueId)
        {
            if (SelectedConfigModId != null && !string.Equals(SelectedConfigModId, uniqueId, StringComparison.OrdinalIgnoreCase))
            {
                string? cancelError = CancelSelectedConfigPendingChanges("切换配置页");
                if (cancelError != null)
                {
                    SetStatus(cancelError);
                    return;
                }
            }
            SelectedConfigModId = uniqueId;
            Runtime.UI.OpenConfigPage(uniqueId);
            StatusMessage = string.Empty;
            CancelKeyCapture();
            Invalidate();
        }

        internal void SaveConfigPage(IConfigMenuPage page) =>
            TryPageAction(page, T("config.saved", "Saved"), () => ConfigMenu.Save(page.Manifest.UniqueID));

        internal void ResetConfigPage(IConfigMenuPage page) =>
            TryPageAction(page, T("config.resetPending", "Reset pending"), () => ConfigMenu.Reset(page.Manifest.UniqueID));

        internal void CancelConfigPage(IConfigMenuPage page) =>
            TryPageAction(page, T("config.canceled", "Canceled"), () => ConfigMenu.Cancel(page.Manifest.UniqueID));

        internal void InvokeConfigButton(IConfigMenuPage page, IConfigMenuItem item) =>
            TryPageAction(page, T("item.actionInvoked", "Action invoked"), item.Invoke);

        // 保存、重置和按钮会调到 Mod 的回调：出错记在状态栏，页面照常。
        private void TryPageAction(IConfigMenuPage page, string success, Action action)
        {
            try
            {
                action();
                StatusMessage = page.DisplayName + ": " + success;
                CancelKeyCapture();
            }
            catch (Exception ex)
            {
                StatusMessage = page.Manifest.UniqueID + ": " + ex.Message;
            }
            Invalidate();
        }

        // 这一项能不能改，按页面上显示的值判断：同页别的项改了还没保存也算数，跟画页面时一致。
        internal void SetPending(IConfigMenuItem item, string value)
        {
            IConfigMenuPage? page = SelectedConfigModId == null ? null : ConfigMenu.GetPage(SelectedConfigModId);
            using (page == null ? null : ConfigMenu.PreviewPendingValues(page))
                StatusMessage = item.TrySetPendingValue(value, out string error) ? string.Empty : item.Name + ": " + error;
            Invalidate();
        }

        internal void ResetKeybind(IConfigMenuItem item, IResettableKeybindConfigMenuItem resettable)
        {
            StatusMessage = resettable.TryResetPendingValue(out string error) ? string.Empty : item.Name + ": " + error;
            CancelKeyCapture();
            Invalidate();
        }

        private string? CancelSelectedConfigPendingChanges(string reason)
        {
            IConfigMenuPage? page = SelectedConfigModId == null ? null : ConfigMenu.GetPage(SelectedConfigModId);
            if (page == null || !page.HasPendingChanges) return null;
            try
            {
                ConfigMenu.Cancel(page.Manifest.UniqueID);
                return null;
            }
            catch (Exception ex)
            {
                Runtime.Diagnostics.RecordError(OwnerId, "取消未保存的配置失败。", reason + "。" + ex);
                return page.Manifest.UniqueID + ": " + ex.Message;
            }
        }

        // ---- 按键捕获 ----

        internal void BeginKeyCapture(string itemId, bool append)
        {
            keyCaptureStartedFrame = ReflectedUnityInput.BeginKeyCapture();
            CapturingKeybindItemId = itemId;
            keyCaptureArming = true;
            keyCaptureAppend = append;
            Invalidate();
        }

        internal void CancelKeyCapture()
        {
            if (CapturingKeybindItemId == null) return;
            CapturingKeybindItemId = null;
            keyCaptureArming = false;
            keyCaptureStartedFrame = -1;
            Invalidate();
        }

        private void UpdateKeyCapture()
        {
            if (CapturingKeybindItemId == null) return;
            if (keyCaptureArming)
            {
                // 点"捕获"的那一帧不算，免得把这次点击当成按键。
                int currentFrame = ReflectedUnityInput.GetUnityFrameCount();
                if (keyCaptureStartedFrame >= 0 && currentFrame >= 0 && currentFrame == keyCaptureStartedFrame) return;
                keyCaptureArming = false;
                if (keyCaptureStartedFrame < 0 || currentFrame < 0) return;
            }
            // Esc 退出捕获，原来的键不动。退格和 Delete 清除。
            if (ReflectedUnityInput.GetKeyDown("Escape"))
            {
                CancelKeyCapture();
                return;
            }
            if (!ReflectedUnityInput.TryGetPressedKey(out string key)) return;
            IConfigMenuItem? item = SelectedConfigModId == null ? null
                : ConfigMenu.GetPage(SelectedConfigModId)?.Items.FirstOrDefault(i => i.ItemId == CapturingKeybindItemId);
            if (item != null)
                SetPending(item, keyCaptureAppend && !string.IsNullOrWhiteSpace(DtmButton.Normalize(item.PendingValue)) && key != "None"
                    ? item.PendingValue + ", " + key : key);
            CancelKeyCapture();
        }

        // ---- 详情 ----

        internal void OpenDetail(string title, string body, string returnFocus, string folder)
        {
            DetailTitle = title;
            DetailBody = body;
            DetailFolder = folder;
            DetailReturnFocus = returnFocus;
            StatusMessage = string.Empty;
            Invalidate();
        }

        internal bool TryCloseDetail()
        {
            if (DetailTitle == null) return false;
            ClearDetail();
            StatusMessage = string.Empty;
            Invalidate();
            return true;
        }

        private void ClearDetail()
        {
            DetailTitle = null;
            DetailBody = string.Empty;
            DetailFolder = string.Empty;
        }

        // ---- Mod 命令 ----

        internal bool HasCommands => Runtime.GetPlatformCommandHelp().Count > 0;

        internal void RunCommand()
        {
            if (pendingCommand != null) return;
            commandCancellation = new CancellationTokenSource();
            pendingCommand = Runtime.ExecutePlatformCommand(CommandLine, commandCancellation.Token);
            SetStatus(T("commands.queued", "Command queued."));
        }

        private void PollCommand()
        {
            if (pendingCommand == null || !pendingCommand.IsCompleted) return;
            DtmCommandResult result = pendingCommand.GetAwaiter().GetResult();
            pendingCommand = null;
            commandCancellation?.Dispose();
            commandCancellation = null;
            string outcome = result.Work.Status + (result.Work.ErrorCode.Length == 0 ? "" : ": " + result.Work.ErrorCode);
            StatusMessage = result.Work.Status == DtmWorkStatus.Succeeded
                ? T("commands.succeeded", "Command finished.")
                : T("commands.failed", "The command did not finish. See the log: ") + outcome;
            CommandOutput = result.Output.Take(4).ToArray();
            Runtime.RuntimeMonitor.Log("命令执行结果（" + result.OwnerId + "）：" + outcome);
            foreach (string line in result.Output) Runtime.RuntimeMonitor.Log("命令输出：" + line);
            if (result.Work.Message.Length != 0) Runtime.RuntimeMonitor.Log("命令详情：" + result.Work.Message);
            Invalidate();
        }

        private void CancelCommand()
        {
            commandCancellation?.Cancel();
            commandCancellation?.Dispose();
            commandCancellation = null;
            pendingCommand = null;
            CommandOutput = Array.Empty<string>();
        }

        // ---- 日志 ----

        internal void ExportLogs()
        {
            ExportedLogPath = Runtime.UI.ExportLogs();
            SetStatus(string.IsNullOrWhiteSpace(ExportedLogPath)
                ? T("logs.exportFailedShort", "Export failed. See the log.")
                : T("logs.complete", "Export completed"));
        }

        // ---- DTMAPI 自己的配置页：打开设置的按键、标题菜单入口、追加 BGM ----

        internal void InitializeInputSettings()
        {
            if (inputSettingsRegistered || inputOwnerClosed || !(ConfigMenu is IDtmConfigMenuKeybindDefaultsApi defaults) || !(ConfigMenu is IDtmConfigMenuApi api)) return;
            inputSettingsRegistered = true;
            Runtime.RegisterRuntimeConfigOwner(OwnerId);
            inputSettings = Runtime.Config.ReadConfig<InputSettings>(manifest);
            inputSettings.ShowNativeTitleEntry ??= true;
            NativeTitleEntryEnabledAtStartup = inputSettings.ShowNativeTitleEntry.Value;
            entryInput = Runtime.Input.CreateOwnerBound(OwnerId, () =>
            {
                if (inputOwnerClosed) throw new ObjectDisposedException(OwnerId);
            });
            entryRegistration = entryInput.RegisterKeybind("open-config", inputSettings.OpenConfig, DtmInputScope.Always);
            api.Register(manifest, () => inputSettings = new InputSettings(), () =>
            {
                Runtime.Config.WriteConfig(manifest, inputSettings);
                entryRegistration?.Update(DtmKeybindList.Parse(inputSettings.OpenConfig), DtmInputScope.Always);
            }, titleScreenOnly: true);
            api.SetDisplayName(manifest, () => T("controller.title", "DTMAPI Settings"));
            defaults.AddKeybindOption(manifest, () => T("controller.entry", "Open Mod config"),
                () => T("controller.help", "Open on the title screen or during gameplay."), () => inputSettings.OpenConfig, v => inputSettings.OpenConfig = v, () => "F8");
            api.AddBoolOption(manifest, () => T("controller.nativeEntry", "Show Mod config in the main menu"),
                () => T("controller.nativeEntryHelp", "Save and restart the game to apply."),
                () => inputSettings.ShowNativeTitleEntry.Value, value => inputSettings.ShowNativeTitleEntry = value);
            ((IDtmConfigMenuRestartApi)api).RequireRestartForLastOption(manifest);
            api.AddBoolOption(manifest, () => T("controller.bgmAppend", "Append BGM tracks"),
                () => T("controller.bgmAppendHelp", "Append and deduplicate tracks in official order. When off, replace each group. Restart to apply."),
                () => inputSettings.AppendBgmGroups, value => inputSettings.AppendBgmGroups = value);
            ((IDtmConfigMenuRestartApi)api).RequireRestartForLastOption(manifest);
        }

        internal bool ReadStartupBgmAppend() => Runtime.Config.ReadConfig<InputSettings>(manifest).AppendBgmGroups;

        // RecordInputFrame 已经定下这一帧的输入；要在 Update 清掉边沿之前读。
        internal void ProcessEntryAction()
        {
            if (entryInput == null || inputOwnerClosed || Runtime.UI.IsOpen || IsCapturingKey) return;
            if (entryInput.WasKeybindPressed("open-config") && (TitleVisible || View?.TryEnterGameSettings() == true))
                Open();
        }

        private void CloseInputOwner()
        {
            entryRegistration?.Dispose();
            entryRegistration = null;
            Runtime.Input.RemoveOwner(OwnerId);
            Runtime.RemoveRuntimeConfigOwner(OwnerId);
            ConfigMenu.RemoveOwner(OwnerId);
            inputOwnerClosed = true;
            entryInput = null;
        }

        [DataContract]
        public sealed class InputSettings
        {
            [DataMember]
            public string OpenConfig { get; set; } = "F8";

            [DataMember]
            public bool? ShowNativeTitleEntry { get; set; } = true;

            [DataMember]
            public bool AppendBgmGroups { get; set; } = true;

            // DataContractJsonSerializer 不跑属性初始值；文件里有的成员会盖掉这里的默认值。
            [OnDeserializing]
            private void OnDeserializing(StreamingContext context)
            {
                OpenConfig = "F8";
                ShowNativeTitleEntry = true;
                AppendBgmGroups = true;
            }
        }
    }
}
