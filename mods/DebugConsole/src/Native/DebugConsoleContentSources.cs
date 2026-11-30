using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTMAPI.Abstractions;
using SimpleJSON;
using UnityEngine;
using UnityEngine.AddressableAssets;
using DolocTown.Config;
using HarmonyLib;

namespace DTMAPI.DebugConsole
{
    // 只为 Y 补来源名称。物品及其数值仍取游戏当前表，不另建内容表。
    internal static class DebugConsoleContentSources
    {
        private static readonly InventoryDebugSourceGroup UnattributedMod = new InventoryDebugSourceGroup
        {
            Id = "__mods", IsModSource = true
        };

        internal static InventoryDebugSourceGroup? Resolve(
            IReadOnlyDictionary<string, InventoryDebugSourceGroup>? sources,
            string id) => sources == null ? null : sources.TryGetValue(id, out InventoryDebugSourceGroup? source) ? source : UnattributedMod;

        internal static IReadOnlyDictionary<string, InventoryDebugSourceGroup>? Read(IDtmHelper helper, string table)
        {
            var sources = new Dictionary<string, InventoryDebugSourceGroup>(StringComparer.Ordinal);
            try
            {
                var vanilla = new InventoryDebugSourceGroup { Id = "__base" };
                foreach (var row in JSON.Parse(ReadBase(table)).AsArray.Children)
                    sources[row["id"].Value] = vanilla;
            }
            catch (Exception error)
            {
                helper.Monitor.LogOnce("base-source:" + table, "Y 无法读取本体来源 Configs/" + table + ".json，只显示全部：" + error, LogLevel.Warn);
                return null;
            }

            try
            {
                validate ??= (ValidateConfig)Delegate.CreateDelegate(
                    typeof(ValidateConfig), AccessTools.Method(typeof(ModManager), "TryValidateMergedConfig"));
            }
            catch (Exception error)
            {
                helper.Monitor.LogOnce("validate-source", "Y 无法绑定 ModManager.TryValidateMergedConfig，模组内容只归到“模组”：" + error, LogLevel.Warn);
                return sources;
            }

            if (!DolocAPI.modManager.CachedConfigs.TryGetValue(table, out var mods)) return sources;
            var known = helper.Workshop.GetDtmApiMods();
            // 顺序和文件列表都来自原生缓存，_ignore 不会进入这里。
            foreach (var mod in mods)
            {
                string root = mod.rootPath;
                IWorkshopModInfo? manifest = known.FirstOrDefault(m =>
                    Path.GetFullPath(m.RootPath).Equals(Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase));
                var source = new InventoryDebugSourceGroup
                {
                    Id = manifest?.UniqueID ?? mod.id,
                    DisplayName = manifest?.Name ?? mod.title,
                    IsModSource = true
                };
                foreach (string path in mod.configs[table])
                {
                    try
                    {
                        var array = JSON.Parse(File.ReadAllText(path)).AsArray;
                        if (!validate(table, array, out var reason))
                        {
                            helper.Monitor.LogOnce("source:" + path, "Y 跳过来源文件 " + path + "：" + reason, LogLevel.Warn);
                            continue;
                        }
                        foreach (var row in array.Children)
                            AddModSource(sources, table, row["id"].Value, source);
                    }
                    catch (Exception error)
                    {
                        helper.Monitor.LogOnce("source:" + path, "Y 来源文件读取失败：" + path + "；" + error, LogLevel.Warn);
                    }
                }
            }
            return sources;
        }

        private static void AddModSource(Dictionary<string, InventoryDebugSourceGroup> sources,
            string table, string id, InventoryDebugSourceGroup source)
        {
            if (sources.TryGetValue(id, out InventoryDebugSourceGroup? existing))
            {
                // 本体中已有的 ID 始终算本体，即使某个包改过它的数值。
                if (!existing.IsModSource) return;
                if (table == "animal_tbanimal" && !existing.Id.Equals(source.Id, StringComparison.OrdinalIgnoreCase))
                    source = UnattributedMod;
            }
            sources[id] = source;
        }

        // 游戏校验方法没有公开，第一次读来源时绑定，沿用游戏合并表时的规则。
        // 游戏改了这个方法时只丢掉具体 Mod 名，Y 照常打开。
        private delegate bool ValidateConfig(string table, JSONArray rows, out string error);
        private static ValidateConfig? validate;

        private static string ReadBase(string table)
        {
            var handle = Addressables.LoadAssetAsync<TextAsset>("Configs/" + table + ".json");
            try { return handle.WaitForCompletion().text; }
            finally { Addressables.Release(handle); }
        }
    }
}
