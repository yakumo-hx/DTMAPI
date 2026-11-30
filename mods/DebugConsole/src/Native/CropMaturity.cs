using System;
using System.Linq;
using DolocTown;
using UnityEngine;

namespace DTMAPI.DebugConsole
{
    internal static class CropMaturity
    {
        internal static string Apply(int radius, Func<string, string> translate)
        {
            var room = DolocAPI.CurrentRoom;
            var center = DolocAPI.AgentRoomCellPosition;
            bool InRange(Vector2Int cell) => (cell - center).sqrMagnitude <= radius * radius;
            int basins = 0, grassBasins = 0, plants = 0, grass = 0, empty = 0, mature = 0;
            foreach (var basin in room.DM_equipment.AllEquipments.ToArray())
            {
                if (!(basin is PlantBasin || basin is PlantBasinTree || basin is PlantBasinGrass)) continue;
                if (basin.IsRemoved || basin.CurrentRoom != room) continue;
                var cells = basin.CoveredPositions;
                if (!(cells != null && cells.Length > 0 ? cells.Any(InRange) : InRange(basin.Anchor))) continue;
                basins++;
                if (basin is PlantBasinGrass meadow)
                {
                    grassBasins++;
                    bool any = false;
                    foreach (var blade in meadow.Feeders.Cast<ForageGrass>())
                    {
                        any = true;
                        if (blade == null) empty++;
                        else if (blade.IsMature) mature++;
                        else { blade.DEBUG_SetLevel(blade.seedProto.MatureLevel); grass++; }
                    }
                    if (!any) empty++;
                }
                else if (basin is PlantBasinTree tree)
                {
                    var crop = tree.Crop;
                    if (crop == null || crop.currentHealth <= 0) empty++;
                    else if (crop.isMature) mature++;
                    else { crop.DEBUG_SetLevel(crop.protoTree.MaxLevel); plants++; }
                }
                else if (basin is PlantBasin pot)
                {
                    var crop = pot.Crop;
                    if (crop == null || crop.isDead) empty++;
                    else if (crop.isMature) mature++;
                    else { crop.DEBUG_SetLevel(pot.IsRender, crop.seedProto.MatureLevel); plants++; }
                }
            }
            return string.Format(translate("debug.advanced.cropsSummary"), radius, basins, grassBasins,
                plants + grass + mature + empty, plants, grass, mature, empty);
        }
    }
}
