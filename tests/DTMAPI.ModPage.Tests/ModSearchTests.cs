using System;
using System.Linq;
using DTMAPI.ModPage;

namespace DTMAPI.UnitTests;

internal static class ModSearchTests
{
    internal static void SearchAndSort()
    {
        var mods = new[]
        {
            (name: "Zulu DTMPI", author: "作者", id: "Local.Z", workshop: ""),
            (name: "Alpha", author: "Yuuka", id: "Local.DTMAPI", workshop: ""),
            (name: "中文 DTMPI", author: "Alice", id: "Workshop.789012", workshop: "789012"),
            (name: "Amber", author: "dtmpi", id: "Local.A", workshop: "12345678")
        };
        string[] Find(string query, BrowseOrder order) => ModSearch.Order(mods, query, order,
            m => m.name, m => m.author, m => m.id, m => m.workshop).Select(m => m.id).ToArray();
        void Check(string query, BrowseOrder order, params string[] ids)
        {
            if (!Find(query, order).SequenceEqual(ids)) throw new Exception($"Unexpected results for {query} ({order})");
        }
        Check("dtmpi", BrowseOrder.Priority, "Local.Z", "Workshop.789012", "Local.A", "Local.DTMAPI");
        Check("local.", BrowseOrder.NameAscending, "Local.DTMAPI", "Local.A", "Local.Z");
        Check("local.", BrowseOrder.NameDescending, "Local.Z", "Local.A", "Local.DTMAPI");
        Check("文", BrowseOrder.NameAscending, "Workshop.789012");
        Check("yuuka", BrowseOrder.Priority, "Local.DTMAPI");
        Check("12345678", BrowseOrder.Priority, "Local.A");
        Check("12345679", BrowseOrder.Priority);
        Check("中又", BrowseOrder.Priority);
        Check("", BrowseOrder.Priority, mods.Select(m => m.id).ToArray());
    }
}
