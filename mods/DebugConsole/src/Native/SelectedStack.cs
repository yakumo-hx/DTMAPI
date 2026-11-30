using System.Collections.Generic;
using System.Linq;
using DolocTown;

namespace DTMAPI.DebugConsole
{
    // 两次点击之间，玩家选中的整叠和容器里的东西都必须还是原来那些。
    internal sealed class SelectedStack
    {
        internal readonly int Slot;
        internal readonly Item Item;
        internal bool HasContents => contents.Count > 1;
        internal int Count => contents[Item].Count;
        private readonly Dictionary<Item, (int Count, Item[]? Slots)> contents = new Dictionary<Item, (int, Item[]?)>();

        private SelectedStack(int slot, Item item)
        {
            Slot = slot;
            Item = item;
            Record(item);
        }

        internal static SelectedStack? Read()
        {
            int slot = DolocAPI.SelectedItemIndex;
            var item = DolocAPI.SelectedItem;
            return slot >= 0 && item != null && ReferenceEquals(DolocAPI.archiveHandle.InventorySystem.inventory.Read(slot), item)
                ? new SelectedStack(slot, item) : null;
        }

        internal string Delete()
        {
            if (!Current) return "debug.delete.target-changed";
            DolocAPI.DestroyItem(Slot);
            return "debug.delete.removed";
        }

        private void Record(Item item)
        {
            if (contents.ContainsKey(item)) return;
            var slots = (item as IContainer)?.inventory.ReadAllWithNull()?.ToArray();
            contents.Add(item, (item.count, slots));
            if (slots != null)
                foreach (var child in slots)
                    if (child != null) Record(child);
        }

        internal bool Current => DolocAPI.SelectedItemIndex == Slot &&
            ReferenceEquals(Item, DolocAPI.archiveHandle.InventorySystem.inventory.Read(Slot)) &&
            contents.All(pair => pair.Key.count == pair.Value.Count && (pair.Value.Slots == null ||
                ((IContainer)pair.Key).inventory.ReadAllWithNull().SequenceEqual(pair.Value.Slots)));
    }
}
