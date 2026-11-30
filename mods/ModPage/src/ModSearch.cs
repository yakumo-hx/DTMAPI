using System;
using System.Collections.Generic;
using System.Linq;

namespace DTMAPI.ModPage;

internal enum BrowseOrder { NameAscending, NameDescending, Priority }

internal static class ModSearch
{
    internal static List<T> Order<T>(IEnumerable<T> source, string query, BrowseOrder order,
        Func<T, string> title, Func<T, string> author, Func<T, string> id, Func<T, string> workshopId)
    {
        var ranked = source.Select(item => (item, rank: Rank(query, title(item), author(item), id(item), workshopId(item))))
            .Where(row => row.rank >= 0).OrderBy(row => row.rank);
        var names = StringComparer.CurrentCultureIgnoreCase;
        if (order == BrowseOrder.NameAscending) ranked = ranked.ThenBy(row => title(row.item), names);
        if (order == BrowseOrder.NameDescending) ranked = ranked.ThenByDescending(row => title(row.item), names);
        if (order != BrowseOrder.Priority) ranked = ranked.ThenBy(row => id(row.item), StringComparer.OrdinalIgnoreCase);
        return ranked.Select(row => row.item).ToList();
    }

    private static int Rank(string query, params string[] fields)
    {
        if (query.Length == 0 || fields.Any(field => field.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)) return 0;
        if (query.Length < 4 || !query.All(c => c < 128) || !query.Any(char.IsLetter)) return -1;
        int tolerance = query.Length < 8 ? 1 : 2;
        return fields.Any(field => NearSubstring(query, field, tolerance)) ? 1 : -1;
    }

    // 第一行全零，让匹配从字段中的任意位置开始。
    private static bool NearSubstring(string query, string field, int tolerance)
    {
        var row = new int[query.Length + 1];
        for (int i = 1; i < row.Length; i++) row[i] = i;
        foreach (char c in field)
        {
            int diagonal = 0;
            for (int i = 1; i < row.Length; i++)
            {
                int previous = row[i];
                int substitution = diagonal + (char.ToUpperInvariant(c) == char.ToUpperInvariant(query[i - 1]) ? 0 : 1);
                row[i] = Math.Min(substitution, 1 + Math.Min(previous, row[i - 1]));
                diagonal = previous;
            }
            if (row[query.Length] <= tolerance) return true;
        }
        return false;
    }
}
