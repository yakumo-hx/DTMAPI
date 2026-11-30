using System;
using System.Collections.Generic;
using System.Linq;
using DolocTown;
using DolocTown.Config;
using DolocTown.Config.Animal;
using DTMAPI.Abstractions;
using UnityEngine;

namespace DTMAPI.DebugConsole
{
    internal sealed class ConsoleCatalog
    {
        internal static readonly string[] Categories = { "tool", "material", "farm", "husbandry", "product",
            "food", "kit", "equipment", "construction", "special", "monster", "animal" };
        private readonly IDtmHelper helper;
        internal ConsoleCatalog(IDtmHelper helper) => this.helper = helper;
        private string T(string key, params object[] args) => string.Format(helper.Translation.Get("debug." + key), args);

        internal List<CatalogEntry> Read()
        {
            var entries = new List<CatalogEntry>();
            var items = DebugConsoleContentSources.Read(helper, "item_tbitem");
            foreach (var item in DolocConfig.Tables.TbItem.DataList)
            {
                var id = item.Id;
                var name = Title(item.Title, id);
                string category = item.MainType?.Id?.ToLowerInvariant() ?? "special";
                entries.Add(new CatalogEntry {
                    Id = id, Name = name, Category = Categories.Contains(category) ? category : "special",
                    Tags = item.SubType_Ref?.Title ?? item.SubType ?? "",
                    Source = DebugConsoleContentSources.Resolve(items, id),
                    Available = () => item.Overlay > 0, Icon = () => item.UiSpriteAsset?.Asset,
                    Dispatch = count => {
                        int given = 0;
                        while (given < count)
                        {
                            int chunk = Math.Min(count - given, item.Overlay);
                            var stack = DolocAPI.GenerateItem(item, chunk);
                            if (stack == null)
                            {
                                helper.Monitor.Log("游戏未能生成物品 " + id, LogLevel.Error);
                                return T("items.partial", count, given, name, T("error.failed"));
                            }
                            if (!DolocAPI.TryPlaceInBackpack(stack)) break;
                            given += chunk;
                        }
                        return given == count ? T("items.gave", name, given) :
                            T("items.partial", count, given, name, T("items.inventoryFull"));
                    }
                });
            }

            var monsters = DebugConsoleContentSources.Read(helper, "monster_tbmonster");
            foreach (var proto in DolocAPI.assets.monsters.TotalProtos.OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                string id = proto.Name;
                var doc = DolocConfig.Tables.TbMonsterDocument.GetOrDefault(id);
                string name = Title(doc?.Title, id);
                entries.Add(new CatalogEntry {
                    Id = id, Name = name, Category = "monster", Source = DebugConsoleContentSources.Resolve(monsters, id),
                    Icon = () => doc?.UiSpriteAsset?.Asset, Available = () => DolocAPI.CurrentRoom is IMonsterHost,
                    Dispatch = count => {
                        var host = (IMonsterHost)DolocAPI.CurrentRoom;
                        int before = host.MonsterCount;
                        int done = 0;
                        while (done < count)
                        {
                            var monster = host.GenerateMonster(proto, DolocAPI.AgentPosition, true);
                            if (monster.Controller == null)
                            {
                                host.DM_monster.RemoveMonster(monster);
                                helper.Monitor.Log("游戏未能加载怪物模型 " + id, LogLevel.Error);
                                break;
                            }
                            done++;
                        }
                        return SpawnResult(count, done, name, host.MonsterCount - before, "error.failed");
                    }
                });
            }

            var animals = DebugConsoleContentSources.Read(helper, "animal_tbanimal");
            var packs = new AnimalContentSources(helper).GetAnimalContentSources().ToDictionary(a => a.AnimalId, StringComparer.OrdinalIgnoreCase);
            foreach (var animal in DolocConfig.Tables.TbAnimal.DataList)
            {
                var source = DebugConsoleContentSources.Resolve(animals, animal.Id);
                if (source?.IsModSource == true && packs.TryGetValue(animal.Id, out var pack))
                {
                    bool conflict = animals!.ContainsKey(animal.Id) && source.Id != pack.SourceId;
                    source = new InventoryDebugSourceGroup { Id = conflict ? "__mods" : pack.SourceId,
                        DisplayName = conflict ? "" : pack.DisplayName, IsModSource = true };
                }
                string name = Title(animal.Title, animal.Id);
                var outputs = DolocConfig.Tables.TbHusbandry.GetOrDefault(animal.Id)?.HusbandryDatas;
                foreach (AnimalState state in Enum.GetValues(typeof(AnimalState)))
                {
                    if (state == AnimalState.Ready && outputs?.Any() != true) continue;
                    entries.Add(new CatalogEntry {
                        Id = animal.Id, Name = name, Category = "animal", Source = source, State = state,
                        Icon = () => (state == AnimalState.Child ? animal.UiChildSprite : animal.UiSprite)?.Asset,
                        Badge = state == AnimalState.Ready
                            ? () => outputs![0].Output_Ref?.UiSpriteAsset?.Asset
                            : null,
                        Available = () => DolocAPI.CurrentRoom is IAnimalHost,
                        Dispatch = count => SpawnAnimal(animal, name, count, state)
                    });
                }
            }
            return entries.OrderBy(e => e.Source?.IsModSource == true).ToList();
        }

        private string SpawnAnimal(AnimalInfo proto, string name, int count, AnimalState state)
        {
            var room = DolocAPI.CurrentRoom;
            var host = (IAnimalHost)room;
            int done = 0, before = host.animalSystem.TotalCount;
            foreach (var cell in AnimalPositions.Find(room, host, proto.Size))
            {
                if (!host.CheckAnimalSpace(proto.Space)) break;
                var animal = host.CreateAnimal(proto, cell, true);
                if (animal == null) break;
                animal.SetHomeRoom(room.Type == RoomType.Farm ? room : DolocAPI.archiveHandle.MainFarm);
                if (state != AnimalState.Child) animal.DEBUG_SetAdult(true);
                if (state == AnimalState.Ready)
                {
                    animal.Metabolism = 100;
                    animal.Mood = 100;
                    animal.Energy = 100;
                    var husbandry = DolocConfig.Tables.TbHusbandry.GetOrDefault(proto.Id);
                    if (husbandry != null)
                        foreach (var output in husbandry.HusbandryDatas)
                            animal.DEBUG_SetHusbandryValue(output.Output, output.Threshold);
                }
                if (++done == count) break;
            }
            return SpawnResult(count, done, name, host.animalSystem.TotalCount - before, "animal.noSpace");
        }

        private string SpawnResult(int count, int done, string name, int entities, string reason) =>
            done == count ? T("spawn.complete", count, done, name, entities) :
                T("spawn.partial", count, done, name, entities, T(reason));

        private static string Title(string? title, string id) => string.IsNullOrWhiteSpace(title) ? id : title!;
    }

    internal static class AnimalPositions
    {
        internal static IEnumerable<Vector2Int> Find(Room room, IAnimalHost host, int width)
        {
            var center = DolocAPI.AgentRoomCellPosition;
            var size = room.DM_terrain.Size;
            var occupied = new HashSet<Vector2Int>(host.DM_animal.AllAnimals.SelectMany(a => a.CoverPositions));
            int last = Math.Max(center.x, size.x - 1 - center.x) + Math.Max(center.y, size.y - 1 - center.y);
            for (int radius = 0; radius <= last; radius++)
            for (int y = -radius; y <= radius; y++)
            {
                int dx = radius - Math.Abs(y);
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    var pos = center + new Vector2Int(sign * dx, y);
                    if (AnimalUtils.IsPositionWalkable(room, pos, width) &&
                        !Enumerable.Range(0, width).Any(i => occupied.Contains(pos + Vector2Int.right * i)))
                    {
                        for (int i = 0; i < width; i++) occupied.Add(pos + Vector2Int.right * i);
                        yield return pos;
                    }
                    if (dx == 0) break;
                }
            }
        }
    }
}
