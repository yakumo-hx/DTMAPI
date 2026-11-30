using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using DTMAPI.ChestLocatorEnhancer;
using DTMAPI.Testing;
using DolocTown;
using DolocTown.GameData;

namespace DTMAPI.UnitTests
{
    internal static class ChestLocatorEnhancerProductTests
    {
        internal static void RunAll()
        {
            WorkbenchRedrawsOncePerChange();
            CurrentRoomUsesNativeResultAndStillReachesInteriors();
            IndexedGraphIncludesDerivedDeepRoomsAndPreservesNativeOrder();
            QueryReadsCurrentMembershipAndNativeSettings();
        }

        private static void WorkbenchRedrawsOncePerChange()
        {
            var bag = new LinearInventory();
            bag.Items.Add(new Item { count = 1 });
            var items = new[] { bag };
            var view = new WorkbenchInventoryView(items, 5);
            int draws = 0;
            int balance = 5;
            void CheckDraws(int expected)
            {
                view.Refresh(items, balance, _ => draws++);
                view.Refresh(items, balance, _ => draws++);
                Assert(draws == expected, "Unexpected redraw count: " + draws);
            }
            CheckDraws(0);
            bag.Read(0).count++;
            CheckDraws(1);
            bag.Items[0] = new Item { count = 2 };
            CheckDraws(2);
            bag.Items.Add(new Item { count = 1 });
            CheckDraws(3);
            bag.Items.RemoveAt(1);
            CheckDraws(4);
            balance++;
            CheckDraws(5);
            bag.Read(0).count++;
            try { view.Refresh(items, balance, _ => throw new InvalidOperationException("redraw interrupted")); }
            catch (InvalidOperationException) { }
            bag.Read(0).count--;
            CheckDraws(6);
        }

        private static void CurrentRoomUsesNativeResultAndStillReachesInteriors()
        {
            var f = new Fixture();
            var local = new Case { IsShared = true };
            f.CurrentRoom.DM_equipment.Entries.Add(local);
            f.CurrentRoom.DM_equipment.OnQuery = () => throw new InvalidOperationException("Current-room containers belong to the native query.");
            var native = new[] { f.Native[0], local.inventory };
            var result = Query(f, native: native);
            EqualReferences(result, native.Concat(new[] { f.Case.inventory, f.Box.inventory }).ToArray());
            Assert(f.CurrentRoom.DM_equipment.IndexQueries == 0 && f.Room.DM_equipment.IndexQueries == 2,
                "Preserve the native current-room result and query only reachable remote inventories.");
        }

        private static void IndexedGraphIncludesDerivedDeepRoomsAndPreservesNativeOrder()
        {
            var f = new Fixture();
            var child = new Room();
            var deep = new Room();
            f.Room.DM_building.Buildings.Add(new Building { room = child });
            child.DM_building.Buildings.Add(new Building { room = deep });
            deep.DM_building.Buildings.Add(new Building { room = f.Room });
            var derived = new DerivedCase { IsShared = true };
            var derivedShelf = new DerivedShelf { IsShared = true };
            var box = new DerivedBox();
            derivedShelf.inventory.Items.Add(box);
            deep.DM_equipment.Entries.AddRange(new Equipment[] { derived, derivedShelf, new Equipment() });
            f.Room.DM_equipment.Entries.Add(new Case { IsShared = true, inventory = derived.inventory });
            // Preserve the native result verbatim, including native duplicates/null.
            var native = new[] { f.Native[0], f.Native[0], null! };
            var result = Query(f, native: native);
            EqualReferences(result, native.Concat(new[] { f.Case.inventory, derived.inventory, f.Box.inventory, box.inventory }).ToArray());
            Assert(f.CurrentRoom.DM_equipment.IndexQueries == 0 && f.Room.DM_equipment.IndexQueries == 2 && child.DM_equipment.IndexQueries == 2 && deep.DM_equipment.IndexQueries == 2, "One query per relevant native type in remote rooms, no current-room repetition or AllEquipments enumeration.");
            EqualReferences(Query(f, native: native), result);
        }

        private static void QueryReadsCurrentMembershipAndNativeSettings()
        {
            var f = new Fixture();
            foreach (bool useBox in new[] { false, true })
            foreach (bool auto in new[] { false, true })
            {
                var result = Query(f, useBox, auto);
                Assert(result.Cast<LinearInventory>().Contains(f.Case.inventory), "Shared Case is independent of both box settings.");
                Assert(result.Cast<LinearInventory>().Contains(f.Box.inventory) == (useBox && auto), "Shelf expansion needs both settings.");
                Assert(!result.Cast<LinearInventory>().Contains(f.Hidden.inventory), "Remote non-shared Case must not enter.");
            }
            var replacement = new ItemBox();
            f.Shelf.inventory.Items.Clear();
            f.Shelf.inventory.Items.Add(replacement);
            var current = Query(f);
            Assert(!current.Cast<LinearInventory>().Contains(f.Box.inventory) && current.Cast<LinearInventory>().Contains(replacement.inventory), "Next query must use the shelf's current box.");
            f.Shelf.IsShared = false; f.Case.IsShared = false;
            Assert(ReferenceEquals(Query(f), f.Native), "No additions returns the original native array.");
            f.Hidden.IsShared = true;
            Assert(Query(f).Cast<LinearInventory>().Contains(f.Hidden.inventory), "Changing sharing is visible on the next query.");
            var added = new Case { IsShared = true };
            f.Room.DM_equipment.Entries.Add(added);
            ChestLocatorInventoryTraversal.Invalidate();
            Assert(Query(f).Cast<LinearInventory>().Contains(added.inventory), "New indexed container is immediately visible.");
            var child = new Room(); f.Room.DM_building.Buildings.Add(new Building { room = child });
            f.Room.DM_equipment.Entries.Remove(added); child.DM_equipment.Entries.Add(added);
            ChestLocatorInventoryTraversal.Invalidate();
            Assert(Query(f).Cast<LinearInventory>().Count(i => ReferenceEquals(i, added.inventory)) == 1, "Moving between reachable rooms preserves one inventory.");
            child.DM_equipment.Entries.Remove(added);
            ChestLocatorInventoryTraversal.Invalidate();
            Assert(!Query(f).Cast<LinearInventory>().Contains(added.inventory), "Removed container disappears on next query.");
        }

        private static LinearInventory[] Query(Fixture f, bool useBox = true, bool auto = true, LinearInventory[]? native = null) =>
            ChestLocatorInventoryTraversal.Shared.Append(f.Archive, useBox && auto, native ?? f.Native);

        private static void EqualReferences(Array actual, Array expected)
        {
            Assert(actual.Length == expected.Length, "Inventory sequence length differs.");
            for (int i = 0; i < actual.Length; i++) Assert(ReferenceEquals(actual.GetValue(i), expected.GetValue(i)), "Inventory order/reference differs at " + i);
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private sealed class Fixture
        {
            internal readonly Room CurrentRoom = new Room();
            internal readonly Room Room = new Room();
            internal readonly Case Case = new Case { IsShared = true };
            internal readonly Case Hidden = new Case();
            internal readonly StorageShelf Shelf = new StorageShelf { IsShared = true };
            internal readonly ItemBox Box = new ItemBox();
            internal readonly LinearInventory[] Native = { new LinearInventory() };
            internal readonly ArchiveDataHandle Archive;
            internal Fixture()
            {
                CurrentRoom.RootRoom = CurrentRoom;
                CurrentRoom.DM_building.Buildings.Add(new Building { room = Room });
                Room.RootRoom = CurrentRoom;
                Shelf.inventory.Items.Add(Box);
                Shelf.inventory.Items.Add(new ItemBox { inventory = Case.inventory });
                Room.DM_equipment.Entries.AddRange(new Equipment[] { Case, Shelf, Hidden, new Equipment() });
                Archive = new ArchiveDataHandle { currentRoom = CurrentRoom, MainFarm = CurrentRoom, farmData = new FarmArchiveData { currentRoom = CurrentRoom, MainFarm = CurrentRoom } };
            }
        }
        private sealed class DerivedCase : Case { }
        private sealed class DerivedShelf : StorageShelf { }
        private sealed class DerivedBox : ItemBox { }
    }
}

// Contract doubles exercise traversal logic; native index maintenance and real
// count/max/cost are independently exercised by NativeProbe in the game.
namespace DolocTown
{
    internal class LinearInventory
    {
        internal readonly List<Item> Items = new List<Item>();
        public int capacity => Items.Count;
        public Item Read(int index) => Items[index];
        // The host has both overloads; open generic reflection must never win.
        public IEnumerable<T> ReadAll<T>() where T : Item => throw new Exception("Open generic ReadAll must not be invoked.");
        public Item[] ReadAll() => Items.ToArray();
    }
    internal class Item { public int count; }
    internal class ItemBox : Item { public LinearInventory inventory = new LinearInventory(); }
    internal class Equipment { }
    internal class Case : Equipment { public bool IsShared; public LinearInventory inventory = new LinearInventory(); }
    internal class StorageShelf : Equipment { public bool IsShared; public LinearInventory inventory = new LinearInventory(); }
    internal class Room { public Room? RootRoom; public EquipmentManager DM_equipment = new EquipmentManager(); public BuildingManager DM_building = new BuildingManager(); }
    internal class Building { public Room? room; }
    internal class BuildingManager { public List<Building> Buildings = new List<Building>(); }
    internal class EquipmentManager
    {
        internal readonly List<Equipment> Entries = new List<Equipment>();
        internal int IndexQueries;
        internal Action? OnQuery;
        public IEnumerable<Equipment> AllEquipments => throw new Exception("AllEquipments must not be read by this product.");
        public T[] GetEquipments<T>() where T : Equipment { IndexQueries++; OnQuery?.Invoke(); return Entries.OfType<T>().ToArray(); }
    }
}
namespace DolocTown.GameData
{
    internal class ArchiveDataHandle { public DolocTown.Room? currentRoom; public DolocTown.Room? MainFarm; public FarmArchiveData? farmData; }
    internal class FarmArchiveData { public DolocTown.Room? currentRoom; public DolocTown.Room? MainFarm; }
}

internal static class DolocAPI { }
