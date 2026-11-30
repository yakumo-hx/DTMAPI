using System;
using System.Collections.Generic;
using System.Linq;
using Yuuka.DTMAPI.AnimalHusbandryProgress;

namespace DTMAPI.UnitTests
{
    internal static class AnimalHusbandryProductTests
    {
        internal static void RunAll()
        {
            AllValidRowsRemainSortedAndReadable();
            ColorPresetsNormalize();
        }
        private static void AllValidRowsRemainSortedAndReadable()
        {
            var rows = new[]
            {
                new AnimalProgressRow("c", "桥动物的自定义隐藏产物", 0, 40),
                new AnimalProgressRow("b", "Beta", 60, 60),
                new AnimalProgressRow("a", "Alpha", 60, 60),
                new AnimalProgressRow("d", "High", 125, 100),
                new AnimalProgressRow("e", "Negative", -1, 40)
            };
            var result = rows;
            Array.Sort(result, AnimalProgressRow.Compare);
            Assert(result.Select(x => x.Id).SequenceEqual(new[] { "d", "a", "b", "c", "e" }), "All five rows survive; actual ratio, then title controls ordering.");
            Assert(result[0].Fill == 1 && result[0].Text == "125/100" && result[4].Fill == 0 && result[4].Text == "-1/40", "Only the drawn bar is clamped; actual values remain visible.");
            Assert(result[3].Title == "桥动物的自定义隐藏产物", "Custom labels are not rewritten as IDs.");
        }
        private static void ColorPresetsNormalize()
        {
            var draft = new AnimalHusbandryConfig();
            draft.ColorPreset = "Custom"; draft.ProgressColorHex = "#123abc"; draft.Normalize();
            Assert(draft.ProgressColorHex == "123ABC", "Custom colors use uppercase hex.");
            draft.ProgressColorHex = "bad"; draft.Normalize();
            Assert(draft.ProgressColorHex == "FF942E", "Invalid custom colors use the declared default.");
            draft.ColorPreset = "Blue"; draft.Normalize();
            Assert(draft.ProgressColorHex == "65A6FF", "Named preset supplies its actual fill color.");
        }
        private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
