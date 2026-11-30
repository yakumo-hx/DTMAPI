using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using DTMAPI.Abstractions;
using DTMAPI.Core.Manifesting;
using DTMAPI.Core.Runtime;
using DTMAPI.Core.Services;

namespace DTMAPI.GameBridge.DolocTown
{
    public sealed partial class DolocTownGameBridge
    {
        private static readonly string[] UiContextBlockingStateTypeNames =
        {
            "DolocTown.ModUiState, Assembly-CSharp",
            "DolocTown.SettingPanelUiState, Assembly-CSharp",
            "DolocTown.GameDataUiState, Assembly-CSharp",
            "DolocTown.ModChangeListUiState, Assembly-CSharp",
            "DolocTown.MainMenuUiState, Assembly-CSharp",
            "DolocTown.SystemMenuUiState, Assembly-CSharp",
            "DolocTown.SmallTextMenuUiState, Assembly-CSharp",
            "DolocTown.ConfirmUiState, Assembly-CSharp",
            "DolocTown.InputNameUiState, Assembly-CSharp",
            "DolocTown.HomePageUiState, Assembly-CSharp"
        };
        private readonly DtmApiRuntime runtime;
        private DateTimeOffset initializedAt;
        private HarmonyPatcher? patcher;
        private AudioStartupPolicies? audioStartupPolicies;
        private Type? uiContextDolocApiType;
        private Func<bool>? uiContextIsNormalStateGetter;
        private Func<object?>? uiContextUserInputGetter;
        private Func<object, object?>? uiContextCurrentStateGetter;
        private Type? uiContextUserInputType;
        private Type[] uiContextBlockingStateTypes = Array.Empty<Type>();
        private readonly HookInstallScheduler hookInstallScheduler = new HookInstallScheduler();
        private bool shutdownCleanupRan;
        private bool saveLoadedPatched;
        private bool saveLoadedEventSubscribed;
        private bool loadRequestedPatched;
        private bool loadReturnedPatched;
        private bool nativeGameFramePatched;
        private bool saveSavingPatched;
        private bool saveSavedPatched;
        private bool returnHomeRequestedPatched;
        private bool returnHomePatched;
        private bool workshopReloadPatched;
        private bool workshopModUiRegisterPatched;
        private bool workshopModUiHidePatched;
        private bool workshopModManagerSavePatched;
        private bool workshopModUiCloseTransactionPatched;
        private bool hookResolutionDiagnosticLogged;
        private Delegate? saveLoadedUnityEventDelegate;
        private readonly List<IGameBridgeFeature> features = new List<IGameBridgeFeature>();
        private bool experimentalApisRegistered;
        private ItemDisplayNameFeature? itemDisplayNameFeature;

        public DolocTownGameBridge(DtmApiRuntime runtime)
        {
            this.runtime = runtime;
            this.runtime.ConfigureLanguageProvider(DolocTownLanguageProvider.GetCurrentLanguage);
            RegisterExperimentalApis();
        }


        public void Initialize()
        {
            initializedAt = DateTimeOffset.Now;
            try { audioStartupPolicies = new AudioStartupPolicies(runtime, runtime.AppendBgmGroups); }
            catch (Exception ex) { runtime.Diagnostics.RecordError("DTMAPI.GameBridge", "初始化游戏音频设置失败。", ex.ToString()); }
            DolocTownHookCallbacks.Runtime = runtime;
            DolocTownHookCallbacks.Bridge = this;
            hookInstallScheduler.StartRetry();
            hookInstallScheduler.Request();
        }

        private void RegisterExperimentalApis()
        {
            if (experimentalApisRegistered)
                return;
            EnsureGameBridgeFeatures();
            var manifest = new ManifestModel
            {
                Name = "DTMAPI Doloc Town GameBridge",
                Author = "DTMAPI",
                Version = DtmApiRuntime.ApiVersion,
                UniqueID = "DTMAPI.GameBridge.DolocTown",
                Type = "RuntimeApi"
            };
            RegisterGameBridgeFeatureApis(manifest);
            experimentalApisRegistered = true;
        }

        internal void UpdateRuntimeAutomation()
        {
            if (shutdownCleanupRan)
                return;
            ProcessPendingHookInstallRequests();
            RefreshUiContext();
        }

        internal void NotifyGameBridgeFeaturesSaveLoaded(bool isNewGame)
        {
            DispatchGameBridgeFeatures("SaveLoaded", feature => feature.SaveLoaded(isNewGame));
        }

        internal void NotifyGameBridgeFeaturesReturnedToTitle()
        {
            DispatchGameBridgeFeatures("ReturnedToTitle", feature => feature.ReturnedToTitle());
        }

        private void EnsureGameBridgeFeatures()
        {
            itemDisplayNameFeature ??= new ItemDisplayNameFeature(runtime);
            if (!features.Contains(itemDisplayNameFeature)) features.Add(itemDisplayNameFeature);
        }

        private void RefreshUiContext()
        {
            try
            {
                patcher ??= new HarmonyPatcher(runtime);
                if (uiContextDolocApiType == null)
                {
                    uiContextDolocApiType = patcher.ResolveType("DolocAPI, Assembly-CSharp");
                    if (uiContextDolocApiType != null)
                        BuildUiContextNativeCache(uiContextDolocApiType);
                }
                Type? dolocApi = uiContextDolocApiType;
                if (dolocApi == null)
                {
                    runtime.UI.SetUiContext("Unknown", canDrawOverlay: true, gameplayHotkeysAllowed: true, reason: "DolocAPI not visible yet.");
                    return;
                }

                if (uiContextIsNormalStateGetter?.Invoke() == true)
                {
                    runtime.UI.SetUiContext("Gameplay", canDrawOverlay: true, gameplayHotkeysAllowed: true, reason: "DolocAPI.IsNormalState.");
                    return;
                }

                // HomePageUiState can remain in the state stack behind official title-page
                // panels. Prefer blocking panels first so the DTMAPI title button hides
                // when Doloc Town owns the visible UI.
                string context = FirstActiveUiState() ?? "Gameplay";

                bool gameplayHotkeysAllowed = context.Equals("Gameplay", StringComparison.OrdinalIgnoreCase);
                runtime.UI.SetUiContext(context, canDrawOverlay: true, gameplayHotkeysAllowed: gameplayHotkeysAllowed, reason: "Active Doloc Town UI state.");
            }
            catch (Exception ex)
            {
                runtime.Diagnostics.RecordErrorOnce("DTMAPI.GameBridge", "刷新界面输入状态失败。", ex.ToString());
                runtime.UI.SetUiContext("Unknown", canDrawOverlay: true, gameplayHotkeysAllowed: true, reason: "UI context query failed once; see diagnostics.");
            }
        }

        private void BuildUiContextNativeCache(Type dolocApi)
        {
            uiContextIsNormalStateGetter = GameBridgeNativeAccessors.CreateStaticBoolGetter(
                GameBridgeNativeAccessors.FindMember(dolocApi, "IsNormalState", isStatic: true));
            uiContextUserInputGetter = GameBridgeNativeAccessors.CreateStaticObjectGetter(
                GameBridgeNativeAccessors.FindMember(dolocApi, "userInput", isStatic: true));
            uiContextBlockingStateTypes = UiContextBlockingStateTypeNames
                .Select(typeName => patcher?.ResolveType(typeName))
                .Where(type => type != null)
                .Cast<Type>()
                .ToArray();
            uiContextCurrentStateGetter = null;
            uiContextUserInputType = null;
        }

        private string? FirstActiveUiState()
        {
            object? userInput = uiContextUserInputGetter?.Invoke();
            if (userInput == null)
                return null;

            Type userInputType = userInput.GetType();
            if (!ReferenceEquals(uiContextUserInputType, userInputType))
            {
                uiContextUserInputType = userInputType;
                uiContextCurrentStateGetter = GameBridgeNativeAccessors.CreateObjectGetter(
                    GameBridgeNativeAccessors.FindMember(userInputType, "CurrentState"));
            }

            object? currentState = uiContextCurrentStateGetter?.Invoke(userInput);
            if (currentState == null)
                return null;
            for (int index = 0; index < uiContextBlockingStateTypes.Length; index++)
            {
                Type stateType = uiContextBlockingStateTypes[index];
                if (stateType.IsInstanceOfType(currentState))
                    return stateType.Name;
            }
            return null;
        }

        private bool TrySubscribeSaveLoadedUnityEvent(HarmonyPatcher patcher)
        {
            try
            {
                Type? dolocApi = patcher.ResolveType("DolocAPI, Assembly-CSharp");
                FieldInfo? field = dolocApi?.GetField("OnAfterLoadArchiveData", BindingFlags.Public | BindingFlags.Static);
                object? unityEvent = field?.GetValue(null);
                if (unityEvent == null)
                    return false;

                MethodInfo? addListener = unityEvent.GetType().GetMethods()
                    .FirstOrDefault(m => m.Name == "AddListener" && m.GetParameters().Length == 1);
                MethodInfo? callback = typeof(DolocTownHookCallbacks).GetMethod(nameof(DolocTownHookCallbacks.AfterLoadArchiveDataPostfix), BindingFlags.Public | BindingFlags.Static);
                Type? delegateType = addListener?.GetParameters()[0].ParameterType;
                if (addListener == null || callback == null || delegateType == null)
                    return false;

                saveLoadedUnityEventDelegate = Delegate.CreateDelegate(delegateType, callback);
                addListener.Invoke(unityEvent, new object[] { saveLoadedUnityEventDelegate });

                return true;
            }
            catch (Exception ex)
            {
                runtime.Diagnostics.RecordErrorOnce("DTMAPI.GameBridge", "订阅 DolocAPI.OnAfterLoadArchiveData 失败。", ex.ToString());
                return false;
            }
        }

        private void UnsubscribeSaveLoadedUnityEvent()
        {
            if (saveLoadedUnityEventDelegate == null || patcher == null)
                return;

            Delegate listener = saveLoadedUnityEventDelegate;
            try
            {
                Type? dolocApi = patcher.ResolveType("DolocAPI, Assembly-CSharp");
                FieldInfo? field = dolocApi?.GetField("OnAfterLoadArchiveData", BindingFlags.Public | BindingFlags.Static);
                object? unityEvent = field?.GetValue(null);
                if (unityEvent == null)
                    return;

                MethodInfo? removeListener = unityEvent.GetType().GetMethods()
                    .FirstOrDefault(m =>
                    {
                        if (m.Name != "RemoveListener")
                            return false;
                        ParameterInfo[] parameters = m.GetParameters();
                        return parameters.Length == 1 && parameters[0].ParameterType.IsAssignableFrom(listener.GetType());
                    });
                removeListener?.Invoke(unityEvent, new object[] { listener });

            }
            catch (Exception ex)
            {
                runtime.Diagnostics.RecordError("DTMAPI.GameBridge", "无法取消订阅 DolocAPI.OnAfterLoadArchiveData。", ex.ToString());
            }
            finally
            {
                saveLoadedUnityEventDelegate = null;
                saveLoadedEventSubscribed = false;
            }
        }

    }
}

