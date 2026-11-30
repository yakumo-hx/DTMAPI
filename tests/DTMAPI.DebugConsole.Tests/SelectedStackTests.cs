using DolocTown;
using DTMAPI.DebugConsole;

namespace DTMAPI.UnitTests
{
    internal static partial class Program
    {
        private static void SelectedStackTracksContainerChanges()
        {
            var backpack = DolocAPI.archiveHandle.InventorySystem.inventory;
            var box = new BoxItem();
            var child = new Item { count = 4 };
            backpack.Items[0] = box;
            box.inventory.Items[1] = child;
            var stack = SelectedStack.Read()!;
            Assert(stack.Current && stack.HasContents, "Selected container should disclose its contents.");
            child.count++;
            Assert(!stack.Current, "A changed nested stack needs a new confirmation.");
            stack = SelectedStack.Read()!;
            box.inventory.Items[1] = new Item { count = child.count };
            Assert(!stack.Current, "A replacement with the same count must invalidate confirmation.");
            stack = SelectedStack.Read()!;
            Assert(stack.Delete() == "debug.delete.removed" && backpack.Read(0) == null, "Confirming removes the whole selected stack.");
            DolocAPI.SelectedItemIndex = -1;
            Assert(SelectedStack.Read() == null, "Equipment is outside the backpack.");
        }
    }
}

namespace UnityEngine { internal class Sprite { } }
namespace DolocTown
{
    internal class Item { internal int count = 1; }
    internal interface IContainer { LinearInventory inventory { get; } }
    internal sealed class BoxItem : Item, IContainer { public LinearInventory inventory { get; } = new LinearInventory(); }
    internal sealed class LinearInventory
    {
        internal readonly Item[] Items = new Item[2];
        internal Item[] ReadAllWithNull() => Items;
        internal Item Read(int index) => Items[index];
    }
}
internal static class DolocAPI
{
    internal static void DestroyItem(int index) => archiveHandle.InventorySystem.inventory.Items[index] = null!;
    internal static int SelectedItemIndex;
    internal static Item? SelectedItem => SelectedItemIndex < 0 ? null : archiveHandle.InventorySystem.inventory.Read(SelectedItemIndex);
    internal static readonly Archive archiveHandle = new Archive();
    internal sealed class Archive { internal readonly BagSystem InventorySystem = new BagSystem(); }
    internal sealed class BagSystem { internal readonly LinearInventory inventory = new LinearInventory(); }
}
