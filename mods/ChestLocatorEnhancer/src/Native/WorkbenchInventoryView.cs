using System;
using System.Collections.Generic;
using System.Linq;
using DolocTown;

namespace DTMAPI.ChestLocatorEnhancer
{
    internal sealed class WorkbenchInventoryView
    {
        private List<(Item, int)> shown = new List<(Item, int)>();
        private List<(Item, int)> current = new List<(Item, int)>();
        private int money;
        internal LinearInventory[] Items { get; private set; }

        internal WorkbenchInventoryView(LinearInventory[] items, int balance)
        {
            Items = items;
            money = balance;
            Read(items, shown);
        }

        internal bool Refresh(LinearInventory[] items, int balance, Action<LinearInventory[]> redraw)
        {
            Read(items, current);
            if (money == balance && Items.SequenceEqual(items) && shown.SequenceEqual(current)) return false;

            // 重画中断时，下一次连同已改过的原生面板一起刷新。
            Items = Array.Empty<LinearInventory>();
            redraw(items);
            Items = items;
            money = balance;
            (current, shown) = (shown, current);
            return true;
        }

        private static void Read(LinearInventory[] items, List<(Item, int)> contents)
        {
            contents.Clear();
            foreach (var inventory in items)
                for (int slot = 0; slot < inventory.capacity; slot++)
                {
                    var item = inventory.Read(slot);
                    if (item != null) contents.Add((item, item.count));
                }
        }
    }
}
