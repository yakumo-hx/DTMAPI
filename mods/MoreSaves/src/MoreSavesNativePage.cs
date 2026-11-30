using System;
using System.IO;
using System.Linq;
using System.Reflection;
using DTMAPI.Abstractions;
using DolocTown;
using DolocTown.Config;
using DolocTown.GameData;
using DolocTown.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DTMAPI.MoreSaves
{
    // Only the native GameDataUiState/Panel pair is adapted. Grid indices always remain local.
    internal sealed partial class MoreSavesNativePage : IMoreSavesPageHost, IMoreSavesRenameHost
    {
        private readonly GameDataUiState state;
        private readonly LocalSave localSave;
        private readonly Func<string, string, string> translate;
        private readonly IMonitor monitor;
        private static readonly AccessTools.FieldRef<DataPersistenceManager, LocalSave> SaveHandler =
            AccessTools.FieldRefAccess<DataPersistenceManager, LocalSave>("fileDataHandler");
        private static readonly AccessTools.FieldRef<GameDataUiState, int> NativeIndex =
            AccessTools.FieldRefAccess<GameDataUiState, int>("currentIndex");
        private static readonly AccessTools.FieldRef<GameDataSlot, Text> EmptyText =
            AccessTools.FieldRefAccess<GameDataSlot, Text>("emptyTxt");
        private static readonly MethodInfo NativeLoad = AccessTools.Method(typeof(GameDataUiState), "Load", new[] { typeof(bool), typeof(int) })
            ?? throw new MissingMethodException(nameof(GameDataUiState), "Load");
        private static MethodInfo SaveMethod(string name, params Type[] types) =>
            AccessTools.Method(typeof(LocalSave), name, types) ?? throw new MissingMethodException(nameof(LocalSave), name);
        private static readonly MethodInfo FullPath = SaveMethod("GetDataFullPath", typeof(int));
        private static readonly MethodInfo BackupPath = SaveMethod("GetDataBackupPath", typeof(int));
        private static readonly MethodInfo Decrypt = SaveMethod("TryDecryptData", typeof(string));
        private static readonly MethodInfo FixIndex = SaveMethod("FixArchiveIndex", typeof(int), typeof(string), typeof(string).MakeByRefType());
        private static readonly MethodInfo TempPath = SaveMethod("GetDataTempPath", typeof(int));
        private static readonly MethodInfo PrevPath = SaveMethod("GetDataPrevPath", typeof(int), typeof(int));
        private static readonly MethodInfo Rotate = SaveMethod("ScrollBackups", typeof(int), typeof(int));
        private static readonly MethodInfo Encode = SaveMethod("GetDataToStore", typeof(object));
        private readonly MoreSavesArchiveStorage storage;
        private readonly MoreSavesArchiveRename rename;
        private GameObject? pager;
        private Button? previous;
        private Button? next;
        private Text? pageText;
        internal MoreSavesPageSession Session { get; }
        internal GameDataPanel Panel { get; }

        internal MoreSavesNativePage(GameDataUiState state, Func<string, string, string> translate, IMonitor monitor)
        {
            this.state = state;
            this.translate = translate;
            this.monitor = monitor;
            Panel = DolocAPI.uiSystem.GetEntity<GameDataPanel>(state);
            localSave = SaveHandler(DolocAPI.dataPersistenceManager);
            Session = new MoreSavesPageSession(this);
            storage = new MoreSavesArchiveStorage(this);
            rename = new MoreSavesArchiveRename(this);
        }

        public string PathFor(int index) => (string)FullPath.Invoke(localSave, new object[] { index });
        public string BackupPathFor(int index) => (string)BackupPath.Invoke(localSave, new object[] { index });
        public string Decode(string encoded) => (string)Decrypt.Invoke(localSave, new object[] { encoded });
        public string CopyWithNativeIndex(string encoded, int targetIndex)
        {
            object[] args = { targetIndex, encoded, null! };
            FixIndex.Invoke(localSave, args);
            return (string)args[2];
        }
        public bool DeleteNative(int index) => localSave.DeleteGame(index);
        public bool CanRename => !DolocAPI.IsDataLoaded && ReferenceEquals(DolocAPI.userInput.CurrentState, state);
        public int NameLimit => DolocAPI.GlobalParameter.InputPlayerNameMaxLength;
        public string DefaultName => DolocAPI.GlobalParameter.PlayerDefaultName;
        public int BackupCount => DolocAPI.gameManager.backupCount;
        public string TempPathFor(int index) => (string)TempPath.Invoke(localSave, new object[] { index });
        public string PrevPathFor(int index, int previous) => (string)PrevPath.Invoke(localSave, new object[] { index, previous });
        public void ScrollBackups(int index) => Rotate.Invoke(localSave, new object[] { index, BackupCount });
        public string EncodeDocument(object document) => (string)Encode.Invoke(localSave, new[] { document });
        public string SummaryName(MoreSavesArchive archive) => ((BaseArchiveData)archive.Data!).customPlayerName;
        public MoreSavesOperationResult Rename(MoreSavesArchive archive, string name, Func<bool> current) => rename.Rename(archive, name, current);
        public void RenderRenamed(int cell, MoreSavesArchive archive) => Panel.Render(cell, (BaseArchiveData)archive.Data!);

        public MoreSavesArchive Read(int index)
        {
            try
            {
                string before = MoreSavesFileIdentity.ReadStamp(PathFor(index), out bool exists);
                BaseArchiveData? data = exists ? ReadSummary(PathFor(index)) : null;
                string after = MoreSavesFileIdentity.ReadStamp(PathFor(index), out bool stillExists);
                if (before != after || exists != stillExists) throw new InvalidOperationException("Archive changed while reading its summary.");
                return new MoreSavesArchive(index, !exists ? ArchiveAvailability.Empty : data == null ? ArchiveAvailability.Unavailable : ArchiveAvailability.Ready, after, data);
            }
            catch (Exception ex)
            {
                monitor.LogOnce("read-" + index, $"读取第 {index + 1} 槽失败：{ex}", LogLevel.Warn);
                return new MoreSavesArchive(index, ArchiveAvailability.Unavailable, string.Empty);
            }
        }

        private BaseArchiveData? ReadSummary(string path)
        {
            BaseArchiveData? data = MoreSavesArchiveDocument.ReadSummary<BaseArchiveData>(Decode(File.ReadAllText(path)));
            string? version = data?.version;
            return DolocAPI.gameManager.gameOuterConfig.ignoreMinimumVersion ||
                (version != null && new Version(version) >= new Version(DolocAPI.gameManager.minimumSupportedVersion))
                ? data : null;
        }

        public bool Matches(MoreSavesArchive archive)
        {
            if (archive.Availability == ArchiveAvailability.Unavailable || archive.Identity.Length == 0) return false;
            try { return MoreSavesFileIdentity.ReadStamp(PathFor(archive.Index), out _) == archive.Identity; }
            catch { return false; }
        }

        internal void Show()
        {
            EnsurePager();
            EnsureRenameInput();
            pager!.SetActive(true);
            renameRoot!.SetActive(true);
            Session.Open();
            DolocAPI.UIRaisePopUp();
            Panel.Show();
        }

        public void Render(int page, MoreSavesArchive[] archives)
        {
            Panel.Render(archives.Select(a => (BaseArchiveData)a.Data!).ToArray(), DolocAPI.Has087DemoData());
            for (int cell = 0; cell < archives.Length; cell++)
            {
                GameDataSlot slot = Panel.GetSlot(cell);
                slot.SetIndex(archives[cell].Index);
                if (archives[cell].Availability == ArchiveAvailability.Unavailable)
                    EmptyText(slot).text = T("archive.unavailable", "Unavailable");
            }
            previous!.interactable = page > 0;
            next!.interactable = page + 1 < MoreSavesPageSession.PageCount;
            pageText!.text = (page + 1) + " / " + MoreSavesPageSession.PageCount;
        }

        public void Select(int globalIndex, int cell, ArchiveAvailability availability)
        {
            NativeIndex(state) = globalIndex;
            Panel.selectedIndex = cell;
            Panel.HighLightButton(Panel.btnConfirm);
            Panel.SetConfirmText(availability == ArchiveAvailability.Unavailable ? T("archive.unavailable", "Unavailable") :
                availability == ArchiveAvailability.Empty ? DolocConfig.StaticTexts.GameDataStart : DolocConfig.StaticTexts.GameDataLoad);
            if (!Panel.GetSlot(cell).IsSelected) Panel.GetSlot(cell).Select();
        }

        internal void UpdateInput()
        {
            if (!Session.IsOpen || !DolocAPI.UserInput.BaseIsCancelPressed) return;
            if (nameInput != null && nameInput.isFocused) return;
            GameObject? selected = EventSystem.current?.currentSelectedGameObject;
            bool returnToSlot = Panel.focusedOnFunctionButtons || (pager != null && selected != null && selected.transform.IsChildOf(pager.transform)) ||
                (renameRoot != null && selected != null && selected.transform.IsChildOf(renameRoot.transform));
            if (returnToSlot) Panel.GetSlot(Session.Cell).Select();
            else DolocAPI.userInput.PopState();
        }

        public void ConfirmLoad(MoreSavesArchive archive, Action confirmed)
        {
            DolocAPI.UIRaiseConfirm();
            if (archive.Data is BaseArchiveData data)
            {
                var changes = new ModChangeData(data.enabledModInfos, DolocAPI.modManager.EnabledMods);
                if (changes.hasChanged)
                {
                    DolocAPI.EnterUI<ModChangeListUiState>(dialog => dialog.HandleStartUpArgs(changes, confirmed, null, !changes.hasRemoved));
                    return;
                }
            }
            confirmed();
        }

        public void HandoffLoad(Action dispatch)
        {
            // Native menu transition; the request already owns its immutable target before these exits.
            DolocAPI.gameUiStates.GetState<HomePageUiState>().Kill();
            DolocAPI.userInput.PopState();
            if (DolocAPI.userInput.CheckState<HomePageUiState>()) DolocAPI.userInput.PopState();
            DolocAPI.uiSystem.GetEntity<LoadingPanel>().Show(true, () => DolocAPI.DelayFrame(dispatch));
        }

        public void Load(bool isNew, int globalIndex)
        {
            // Delegate native new/load/error handling, with an index captured before the loading transition.
            NativeLoad.Invoke(state, new object[] { isNew, globalIndex });
        }

        public void RejectLoad()
        {
            DolocAPI.HidePanel<LoadingPanel>();
            DolocAPI.EnterUI<HomePageUiState>();
            Notice("target.changed");
        }

        public void ConfirmDelete(int globalIndex, Action confirmed) => DolocAPI.ShowQuestionBox(
            DolocUtils.Format(DolocConfig.StaticTexts.GameDataDelConfirm, "#" + (globalIndex + 1)), confirmed, null, false);
        public MoreSavesOperationResult Delete(MoreSavesArchive archive, Func<bool> current) => storage.Delete(archive, current);
        public MoreSavesOperationResult Duplicate(MoreSavesArchive archive, Func<bool> current) => storage.Duplicate(archive, current);
        public void NoticeOperation(string operation, MoreSavesOperationResult result)
        {
            string suffix = result.Status == MoreSavesOperationStatus.Full ? "full" :
                result.Status == MoreSavesOperationStatus.InvalidName ? "invalid" :
                result.Status == MoreSavesOperationStatus.Unavailable ? "unavailable" :
                result.Status == MoreSavesOperationStatus.Changed ? "changed" :
                result.Status == MoreSavesOperationStatus.CommittedUnverified ? "uncertain" : "failed";
            monitor.Log("第 " + (result.Index + 1) + " 槽操作失败（" + operation + "）：" + result.Status + " " + result.Detail, LogLevel.Warn);
            DolocAPI.ShowMessageBoxSmall(T(operation + "." + suffix, operation + ": " + suffix) + " (#" + (result.Index + 1) + ")");
        }
        public void Notice(string key) => DolocAPI.ShowMessageBoxSmall(T(key, key));
        private string T(string key, string fallback) => translate(key, fallback);

        internal void Close() { Session.Close(); if (pager != null) pager.SetActive(false); if (renameRoot != null) renameRoot.SetActive(false); }

        internal void DiscardControls()
        {
            UnityEngine.Object.Destroy(pager);
            UnityEngine.Object.Destroy(renameRoot);
        }

        private void EnsurePager()
        {
            if (pager != null) return;
            pager = new GameObject("DTMAPI.MoreSaves.Paging", typeof(RectTransform), typeof(LayoutElement));
            // AutoSizeUIPanel's vertical layout otherwise recentres every new child.
            pager.GetComponent<LayoutElement>().ignoreLayout = true;
            var rect = (RectTransform)pager.transform;
            rect.SetParent(Panel.transform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1, 0);
            rect.sizeDelta = new Vector2(260, 36);
            rect.anchoredPosition = new Vector2(-12, 12);
            Text style = Panel.btnConfirm.GetComponentInChildren<Text>(true);
            previous = MakeButton("Previous", "<", new Vector2(0, 0), style, () => Session.TurnPage(-1));
            next = MakeButton("Next", ">", new Vector2(200, 0), style, () => Session.TurnPage(1));
            pageText = MakeText("Page", style, pager.transform, new Vector2(65, 0), new Vector2(130, 36));
        }

        private Button MakeButton(string name, string caption, Vector2 position, Text style, Action clicked)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            var rect = (RectTransform)go.transform;
            rect.SetParent(pager!.transform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(60, 36);
            var source = Panel.btnConfirm.targetGraphic as Image;
            Image image = go.GetComponent<Image>();
            if (source != null) { image.sprite = source.sprite; image.type = source.type; image.color = source.color; }
            Button button = go.GetComponent<Button>();
            button.targetGraphic = image;
            button.colors = Panel.btnConfirm.colors;
            button.onClick.AddListener(() => clicked());
            MakeText("Label", style, go.transform, Vector2.zero, rect.sizeDelta).text = caption;
            return button;
        }

        private static Text MakeText(string name, Text style, Transform parent, Vector2 position, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            Text text = go.GetComponent<Text>();
            text.font = style.font;
            text.fontSize = style.fontSize;
            text.color = style.color;
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            return text;
        }
    }
}
