using System;
using DTMAPI.Abstractions;
using Yuuka.DTMAPI.FishBreedingAssistant;

namespace DTMAPI.UnitTests
{
    internal static class FishBreedingProductTests
    {
        internal static void RunAll()
        {
            var names = new Names();
            string Title(string id, string title) => FishRoeTitle.WithFishName(title, id, names);
            Equal("鱼卵 (鲤鱼)", Title("carp", "鱼卵"));
            Equal("鱼卵 (鲤鱼)", Title("carp", "鱼卵 (鲤鱼)"));
            Equal("鱼卵 (鳗鱼)", Title("eel", "鱼卵"));
            names.English = true;
            Equal("Roe (Eel)", Title("eel", "Roe"));
            int queries = names.Queries;
            Equal("鱼卵", Title(" ", "鱼卵"));
            Check(names.Queries == queries, "Empty fish IDs must not query names.");
            Equal("鱼卵", Title("unknown", "鱼卵"));
            Equal("鱼卵", Title("empty", "鱼卵"));
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
        private static void Equal(string expected, string actual) => Check(expected == actual, "Expected '" + expected + "', got '" + actual + "'.");

        private sealed class Names : IItemDisplayNameApi
        {
            internal bool English;
            internal int Queries;
            public bool TryGetDisplayName(string itemId, out string displayName)
            {
                Queries++;
                displayName = itemId == "carp" ? (English ? "Carp" : "鲤鱼") : itemId == "eel" ? (English ? "Eel" : "鳗鱼") : "";
                return itemId != "unknown";
            }
        }
    }
}
