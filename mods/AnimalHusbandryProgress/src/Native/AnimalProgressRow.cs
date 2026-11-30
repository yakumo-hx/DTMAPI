using System;
using System.Globalization;

namespace Yuuka.DTMAPI.AnimalHusbandryProgress
{
    internal sealed class AnimalProgressRow
    {
        internal AnimalProgressRow(string id, string title, int current, int threshold)
        {
            Id = id; Title = title; Current = current; Threshold = threshold;
        }
        internal string Id { get; }
        internal string Title { get; }
        internal int Current { get; }
        internal int Threshold { get; }
        internal double Ratio => Current / (double)Threshold;
        internal float Fill => (float)Math.Max(0, Math.Min(1, Ratio));
        internal string Text => Current.ToString(CultureInfo.InvariantCulture) + "/" + Threshold.ToString(CultureInfo.InvariantCulture);
        internal static int Compare(AnimalProgressRow left, AnimalProgressRow right)
        {
            int progress = right.Ratio.CompareTo(left.Ratio);
            if (progress != 0) return progress;
            int title = StringComparer.OrdinalIgnoreCase.Compare(left.Title, right.Title);
            return title != 0 ? title : StringComparer.Ordinal.Compare(left.Id, right.Id);
        }
    }
}
