using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Steamworks;
using UnityEngine;
using static DTMAPI.ModPage.ModEntry;

namespace DTMAPI.ModPage;

internal sealed class WorkshopTags : IDisposable
{
    private sealed class Catalog
    {
        public string Language = "";
        public Dictionary<string, string> Names = new Dictionary<string, string>();
        public Dictionary<ulong, string[]> Items = new Dictionary<ulong, string[]>();
    }

    private readonly string path = Path.Combine(Path.GetDirectoryName(Application.dataPath)!, "DTMAPI", "config", "DTMAPI.ModPage.workshop-tags.json");
    private readonly Action changed;
    private static string lastWarning = "";
    private static Catalog catalog = new Catalog();
    private readonly Catalog incoming = new Catalog();
    private PublishedFileId_t[] ids = Array.Empty<PublishedFileId_t>();
    private int offset;
    private CallResult<SteamUGCQueryCompleted_t>? callback;
    private UGCQueryHandle_t handle = UGCQueryHandle_t.Invalid;
    internal WorkshopTags(Action changed) => this.changed = changed;
    internal string[] Keys => catalog.Items.Values.SelectMany(tags => tags).Distinct().OrderBy(Name).ToArray();
    internal bool Matches(ulong id, string tag) => catalog.Items.TryGetValue(id, out var tags) && Array.IndexOf(tags, tag) >= 0;
    internal string Name(string tag)
    {
        if (catalog.Language == Helper.Translation.Language && catalog.Names.TryGetValue(tag, out var name) && name != tag)
            return name;
        return Helper.Translation.Get("tag." + tag, tag);
    }

    internal void Open()
    {
        try
        {
            if (!SteamUser.BLoggedOn()) { UseCache("Steam 离线"); return; }
            ids = new PublishedFileId_t[SteamUGC.GetNumSubscribedItems()];
            uint count = SteamUGC.GetSubscribedItems(ids, (uint)ids.Length);
            Array.Resize(ref ids, (int)count);
            incoming.Language = Helper.Translation.Language;
            callback = CallResult<SteamUGCQueryCompleted_t>.Create(Receive);
            Next();
        }
        catch (Exception ex) { UseCache(ex.Message); }
    }

    private void Next()
    {
        if (offset == ids.Length)
        {
            catalog = incoming;
            lastWarning = "";
            try { File.WriteAllText(path, JsonConvert.SerializeObject(catalog)); }
            catch (Exception ex) { Helper.Monitor.LogOnce("save-tags", "无法保存 workshop-tags.json：" + ex, DTMAPI.Abstractions.LogLevel.Warn); }
            changed();
            return;
        }
        // Steam 的详情查询每次最多接受 1000 个订阅 ID。
        var batch = ids.Skip(offset).Take(1000).ToArray();
        offset += batch.Length;
        handle = SteamUGC.CreateQueryUGCDetailsRequest(batch, (uint)batch.Length);
        if (handle == UGCQueryHandle_t.Invalid) { UseCache("无法创建 Steam 查询"); return; }
        SteamUGC.SetLanguage(handle, incoming.Language);
        var request = SteamUGC.SendQueryUGCRequest(handle);
        if (request == SteamAPICall_t.Invalid) { UseCache("无法发送 Steam 查询"); return; }
        callback!.Set(request);
    }

    private void Receive(SteamUGCQueryCompleted_t result, bool failure)
    {
        try
        {
            if (failure || result.m_eResult != EResult.k_EResultOK) { UseCache(result.m_eResult.ToString()); return; }
            for (uint i = 0; i < result.m_unNumResultsReturned; i++)
            {
                if (!SteamUGC.GetQueryUGCResult(handle, i, out var item)) { UseCache("缺少工坊项目详情"); return; }
                if (item.m_eResult == EResult.k_EResultFileNotFound || item.m_eResult == EResult.k_EResultAccessDenied) continue;
                if (item.m_eResult != EResult.k_EResultOK) { UseCache(item.m_eResult.ToString()); return; }
                var tags = new List<string>();
                uint count = SteamUGC.GetQueryUGCNumTags(handle, i);
                for (uint n = 0; n < count; n++)
                {
                    if (!SteamUGC.GetQueryUGCTag(handle, i, n, out var tag, Constants.k_cchTagListMax)) { UseCache("缺少工坊标签"); return; }
                    tags.Add(tag);
                    if (SteamUGC.GetQueryUGCTagDisplayName(handle, i, n, out var label, Constants.k_cchTagListMax) && label.Length > 0)
                        incoming.Names[tag] = label;
                }
                incoming.Items[item.m_nPublishedFileId.m_PublishedFileId] = tags.ToArray();
            }
            ReleaseQuery();
            Next();
        }
        catch (Exception ex) { UseCache(ex.Message); }
    }

    private void UseCache(string reason)
    {
        ReleaseQuery();
        string warning;
        try
        {
            catalog = JsonConvert.DeserializeObject<Catalog>(File.ReadAllText(path)) ?? new Catalog();
            // 缓存是磁盘输入。缺少条目或标签数组时按无法读取处理。
            if (catalog.Items == null || catalog.Names == null || catalog.Items.Values.Any(tags => tags == null))
                throw new InvalidDataException("缓存缺少标签列表");
            warning = "工坊标签读取失败，已使用 workshop-tags.json：" + reason;
        }
        catch (FileNotFoundException)
        {
            catalog = new Catalog();
            warning = "工坊标签读取失败：" + reason + "。本机还没有标签缓存。";
        }
        catch (Exception ex)
        {
            catalog = new Catalog();
            warning = "工坊标签读取失败：" + reason + "。缓存 workshop-tags.json 读取失败：" + ex.Message;
        }
        if (lastWarning != warning) Helper.Monitor.Log(warning, DTMAPI.Abstractions.LogLevel.Warn);
        lastWarning = warning;
        changed();
    }

    private void ReleaseQuery()
    {
        if (handle == UGCQueryHandle_t.Invalid) return;
        SteamUGC.ReleaseQueryUGCRequest(handle);
        handle = UGCQueryHandle_t.Invalid;
    }

    public void Dispose()
    {
        callback?.Dispose();
        ReleaseQuery();
    }
}
