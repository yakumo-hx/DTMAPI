using System;
using System.Collections.Generic;
using DolocTown;
using DolocTown.GameData;

namespace DTMAPI.ChestLocatorEnhancer
{
    internal sealed class ChestLocatorInventoryTraversal
    {
        private readonly List<Equipment> containers = new List<Equipment>();
        private readonly HashSet<LinearInventory> seen = new HashSet<LinearInventory>();
        private readonly List<LinearInventory> additional = new List<LinearInventory>();
        private ArchiveDataHandle? archive;
        private Room? current, root, farm;

        internal static readonly ChestLocatorInventoryTraversal Shared = new ChestLocatorInventoryTraversal();
        internal static void Invalidate() => Shared.Clear();

        private void Clear()
        {
            archive = null;
            current = root = farm = null;
            containers.Clear();
        }

        internal LinearInventory[] Append(ArchiveDataHandle source, bool useBoxes, LinearInventory[] native)
        {
            if (archive != source || current != source.currentRoom || root != source.currentRoom?.RootRoom || farm != source.MainFarm)
                FindContainers(source);
            if (containers.Count == 0) return native;

            foreach (var inventory in native) seen.Add(inventory);
            try
            {
                foreach (var equipment in containers)
                {
                    if (equipment is Case chest && chest.IsShared)
                        Add(chest.inventory);
                    else if (useBoxes && equipment is StorageShelf shelf && shelf.IsShared)
                        for (int i = 0; i < shelf.inventory.capacity; i++)
                            if (shelf.inventory.Read(i) is ItemBox box) Add(box.inventory);
                }
                if (additional.Count == 0) return native;
                var result = new LinearInventory[native.Length + additional.Count];
                Array.Copy(native, result, native.Length);
                additional.CopyTo(result, native.Length);
                return result;
            }
            finally
            {
                seen.Clear();
                additional.Clear();
            }
        }

        private void Add(LinearInventory inventory)
        {
            if (inventory != null && seen.Add(inventory)) additional.Add(inventory);
        }

        private void FindContainers(ArchiveDataHandle source)
        {
            Clear();
            var visited = new HashSet<Room>();
            var rooms = new Stack<Room>();
            void Push(Room? room) { if (room != null) rooms.Push(room); }
            Push(source.currentRoom?.RootRoom);
            Push(source.currentRoom);
            Push(source.MainFarm);
            while (rooms.Count > 0)
            {
                var room = rooms.Pop();
                if (!visited.Add(room)) continue;
                if (room != source.currentRoom && room.DM_equipment != null)
                {
                    containers.AddRange(room.DM_equipment.GetEquipments<Case>());
                    containers.AddRange(room.DM_equipment.GetEquipments<StorageShelf>());
                }
                if (room.DM_building != null)
                    foreach (var building in room.DM_building.Buildings) Push(building.room);
            }
            current = source.currentRoom;
            root = current?.RootRoom;
            farm = source.MainFarm;
            archive = source;
        }
    }
}
