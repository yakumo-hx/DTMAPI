using System;
using System.Collections.Generic;
using DTMAPI.GameBridge.DolocTown.Native;

namespace DTMAPI.BepInExBootstrap
{
    // 一个能拿到焦点的控件在面板里的位置（中心）。画的一方在它上面挂 Unity 对象。
    // LaneLeft、LaneRight 是上下移动时它占的横向范围：设置行里的控件用整行的范围，
    // 这样控件靠右、宽窄不同也不会跳过一行；左右两栏的范围不重叠，上下移动不会跑到另一栏。
    internal class FocusPoint
    {
        internal FocusPoint(string name, float x, float y) : this(name, x, y, 0f, x, x) { }

        internal FocusPoint(string name, float x, float y, float height, float laneLeft, float laneRight)
        {
            Name = name; X = x; Y = y; Height = height; LaneLeft = laneLeft; LaneRight = laneRight;
        }

        internal readonly string Name;
        internal readonly float X, Y, Height, LaneLeft, LaneRight;
    }

    internal static class MenuFocus
    {
        // direction：1 左、2 右、3 上、4 下。找不到就返回 -1，焦点留在原处。
        internal static int FindDirectionalTarget(IReadOnlyList<FocusPoint> targets, int current, int direction)
        {
            if (current < 0 || current >= targets.Count) return -1;
            FocusPoint from = targets[current];
            int best = -1; double bestScore = double.MaxValue;
            for (int i = 0; i < targets.Count; i++)
            {
                double dx = targets[i].X - from.X, dy = targets[i].Y - from.Y;
                double ahead = direction == 1 ? -dx : direction == 2 ? dx : direction == 3 ? dy : -dy;
                if (ahead < 1) continue;
                // 偏了多少按空隙算：左右移动看上下错开多少，上下移动看两边的横向范围隔多远。
                // 上下移动时同一行有几个控件，选横向离得最近的那个。
                double across = direction <= 2
                    ? Math.Max(0, Math.Abs(dy) - (targets[i].Height + from.Height) / 2)
                    : Math.Max(0, Math.Max(targets[i].LaneLeft, from.LaneLeft) - Math.Min(targets[i].LaneRight, from.LaneRight));
                double score = ahead + across * 4 + (direction <= 2 ? 0 : Math.Abs(dx) / 1000);
                if (score < bestScore) { bestScore = score; best = i; }
            }
            return best;
        }
    }

    // 输入框失焦发生在鼠标按下时。等鼠标松开、点击回调跑完再重画，免得把正被点的按钮删掉。
    internal sealed class EditRenderBarrier
    {
        internal bool IsPending { get; private set; }
        private bool sawReleasedUpdate;
        internal void Defer() { IsPending = true; sawReleasedUpdate = false; }
        internal void Reset() { IsPending = false; sawReleasedUpdate = false; }
        internal bool Advance(bool pointerHeld)
        {
            if (!IsPending) return true;
            if (pointerHeld) { sawReleasedUpdate = false; return false; }
            // 松开的那一帧，Bootstrap 的 Update 可能先于 EventSystem 的 Update。
            if (!sawReleasedUpdate) { sawReleasedUpdate = true; return false; }
            Reset();
            return true;
        }
    }

    // 把手柄和键盘的菜单输入变成一次移动、确认或取消，带长按重复。
    internal sealed class MenuNavigationCycle
    {
        private bool armed, confirmHeld, cancelHeld;
        private int direction;
        private double nextRepeat;
        // 这一帧按了"上一页"（-1）或"下一页"（1）：Q/E 或手柄肩键。
        internal int Tab { get; private set; }
        internal void Reset() { armed = false; direction = 0; confirmHeld = false; cancelHeld = false; Tab = 0; }
        internal int Advance(MenuInput sample, double now, out bool confirm, out bool cancel)
        {
            confirm = cancel = false;
            Tab = 0;
            // 打开菜单时按着的键要先松开，才开始算。
            if (!armed) { if (sample.IsNeutral) armed = true; return 0; }
            Tab = sample.Next ? 1 : sample.Previous ? -1 : 0;
            confirm = !confirmHeld && (sample.Confirm || sample.ConfirmEdge);
            cancel = !cancelHeld && (sample.Cancel || sample.CancelEdge);
            confirmHeld = sample.Confirm;
            cancelHeld = sample.Cancel;
            double threshold = direction == 0 ? 0.55 : 0.35;
            int next = sample.Left ? 1 : sample.Right ? 2 : sample.Up ? 3 : sample.Down ? 4 :
                Math.Abs(sample.X) >= Math.Abs(sample.Y) && Math.Abs(sample.X) >= threshold ? (sample.X < 0 ? 1 : 2) :
                Math.Abs(sample.Y) >= threshold ? (sample.Y > 0 ? 3 : 4) : 0;
            if (next == 0) { direction = 0; return 0; }
            if (next != direction) { direction = next; nextRepeat = now + 0.35; return next; }
            if (now < nextRepeat) return 0;
            nextRepeat = now + 0.10;
            return next;
        }
    }
}
