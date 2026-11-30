using System;

namespace DTMAPI.DebugConsole
{
    public sealed class DebugConsoleConfig
    {
        private int time = 4, count = 10, radius = 25;

        public int CustomTimeMultiplier { get => time; set => SetCustomTime(value); }
        public int RightClickCount { get => count; set => SetRightClickCount(value); }
        public int CropMaturityRadius { get => radius; set => SetCropRadius(value); }

        internal void SetCustomTime(double value) => time = Normalize(value, 1, 20, 4);
        internal void SetRightClickCount(double value) => count = Normalize(value, 1, 100, 10);
        internal void SetCropRadius(double value) => radius = Normalize(value, 5, 100, 25);

        internal DebugConsoleConfig Copy() => (DebugConsoleConfig)MemberwiseClone();

        private static int Normalize(double value, int min, int max, int fallback) =>
            double.IsNaN(value) || double.IsInfinity(value)
                ? fallback : (int)Math.Max(min, Math.Min(max, Math.Round(value)));
    }
}
