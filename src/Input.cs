using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace Mephisto
{
    // Plain SendInput mouse/keyboard in game coordinates (1920x1080 space).
    public static class Input
    {
        static readonly Random rng = new Random();
        static Point lastSet = new Point(int.MinValue, int.MinValue);
        static readonly object gate = new object();

        static readonly Dictionary<string, ushort> Vk = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
        {
            { "space", 0x20 }, { "enter", 0x0D }, { "esc", 0x1B }, { "escape", 0x1B }, { "tab", 0x09 },
            { "backspace", 0x08 }, { "alt", 0x12 }, { "ctrl", 0x11 }, { "shift", 0x10 },
            { "left", 0x25 }, { "up", 0x26 }, { "right", 0x27 }, { "down", 0x28 },
            { "f1", 0x70 }, { "f2", 0x71 }, { "f3", 0x72 }, { "f4", 0x73 }, { "f5", 0x74 },
        };

        static int Jit(int lo, int hi) { lock (rng) return rng.Next(lo, hi + 1); }

        // ---- mouse ----
        static void SendMove(Point s)
        {
            int vx = Native.GetSystemMetrics(76), vy = Native.GetSystemMetrics(77);
            int vw = Native.GetSystemMetrics(78), vh = Native.GetSystemMetrics(79);
            if (vw <= 1 || vh <= 1) { vx = 0; vy = 0; vw = Native.GetSystemMetrics(0); vh = Native.GetSystemMetrics(1); }
            var inp = new Native.INPUT { type = Native.INPUT_MOUSE };
            inp.u.mi.dx = (int)Math.Round((s.X - vx) * 65535.0 / (vw - 1));
            inp.u.mi.dy = (int)Math.Round((s.Y - vy) * 65535.0 / (vh - 1));
            inp.u.mi.dwFlags = Native.MOUSEEVENTF_MOVE | Native.MOUSEEVENTF_ABSOLUTE | Native.MOUSEEVENTF_VIRTUALDESK;
            Native.SendInput(1, new[] { inp }, Marshal.SizeOf(typeof(Native.INPUT)));
            lastSet = s;
        }

        static void SendButton(uint flag, int wheel)
        {
            var inp = new Native.INPUT { type = Native.INPUT_MOUSE };
            inp.u.mi.dwFlags = flag;
            inp.u.mi.mouseData = wheel;
            Native.SendInput(1, new[] { inp }, Marshal.SizeOf(typeof(Native.INPUT)));
        }

        // Smooth move to a game point (a few eased steps so hover states update).
        public static void MoveTo(int gx, int gy, int ms = 0)
        {
            lock (gate)
            {
                Point target = GameWindow.ToScreen(gx, gy);
                Native.POINT cur;
                Native.GetCursorPos(out cur);
                double dist = Math.Sqrt((double)(target.X - cur.X) * (target.X - cur.X) + (double)(target.Y - cur.Y) * (target.Y - cur.Y));
                if (dist < 2) { SendMove(target); return; }
                if (ms <= 0) ms = (int)Math.Min(160, 40 + dist / 12);
                int steps = Math.Max(3, ms / 12);
                for (int i = 1; i <= steps; i++)
                {
                    double t = (double)i / steps;
                    t = t < 0.5 ? 2 * t * t : -1 + (4 - 2 * t) * t; // ease in-out
                    var p = new Point((int)Math.Round(cur.X + (target.X - cur.X) * t), (int)Math.Round(cur.Y + (target.Y - cur.Y) * t));
                    SendMove(p);
                    Thread.Sleep(Math.Max(1, ms / steps));
                }
                SendMove(target);
            }
        }

        public static void MouseDown() { SendButton(Native.MOUSEEVENTF_LEFTDOWN, 0); }
        public static void MouseUp() { SendButton(Native.MOUSEEVENTF_LEFTUP, 0); }

        public static void Click(int gx, int gy, int jitter = 0)
        {
            if (jitter > 0) { gx += Jit(-jitter, jitter); gy += Jit(-jitter, jitter); }
            MoveTo(gx, gy);
            Thread.Sleep(Jit(35, 60));
            ClickHere();
        }

        public static void Click(Pt p, int jitter = 0) { Click(p.X, p.Y, jitter); }

        public static void ClickHere()
        {
            MouseDown();
            Thread.Sleep(Jit(55, 95));
            MouseUp();
            Thread.Sleep(Jit(30, 50));
        }

        public static void Drag(int x1, int y1, int x2, int y2, int ms = 350)
        {
            MoveTo(x1, y1);
            Thread.Sleep(60);
            MouseDown();
            Thread.Sleep(80);
            int steps = Math.Max(6, ms / 15);
            Point a = GameWindow.ToScreen(x1, y1), b = GameWindow.ToScreen(x2, y2);
            for (int i = 1; i <= steps; i++)
            {
                double t = (double)i / steps;
                SendMove(new Point((int)Math.Round(a.X + (b.X - a.X) * t), (int)Math.Round(a.Y + (b.Y - a.Y) * t)));
                Thread.Sleep(Math.Max(1, ms / steps));
            }
            Thread.Sleep(80);
            MouseUp();
            Thread.Sleep(60);
        }

        // Positive = wheel up.
        public static void Scroll(int notches)
        {
            int dir = Math.Sign(notches);
            for (int i = 0; i < Math.Abs(notches); i++)
            {
                SendButton(Native.MOUSEEVENTF_WHEEL, 120 * dir);
                Thread.Sleep(15);
            }
        }

        // True when the cursor is far from where the bot last put it (the user grabbed the mouse).
        public static bool UserMovedMouse(int tolerance = 60)
        {
            if (lastSet.X == int.MinValue) return false;
            Native.POINT cur;
            Native.GetCursorPos(out cur);
            return Math.Abs(cur.X - lastSet.X) > tolerance || Math.Abs(cur.Y - lastSet.Y) > tolerance;
        }

        public static void ForgetCursor() { lastSet = new Point(int.MinValue, int.MinValue); }

        // ---- keyboard ----
        static ushort VkOf(string key)
        {
            ushort vk;
            if (Vk.TryGetValue(key, out vk)) return vk;
            if (key.Length == 1)
            {
                char c = char.ToUpperInvariant(key[0]);
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) return c;
            }
            throw new ArgumentException("unknown key " + key);
        }

        static void SendKey(ushort vk, bool up)
        {
            var inp = new Native.INPUT { type = Native.INPUT_KEYBOARD };
            ushort scan = (ushort)Native.MapVirtualKey(vk, 0);
            inp.u.ki.wVk = vk;
            inp.u.ki.wScan = scan;
            uint flags = up ? Native.KEYEVENTF_KEYUP : 0;
            if (vk >= 0x21 && vk <= 0x28) flags |= Native.KEYEVENTF_EXTENDEDKEY; // arrows / page keys
            inp.u.ki.dwFlags = flags;
            Native.SendInput(1, new[] { inp }, Marshal.SizeOf(typeof(Native.INPUT)));
        }

        public static void TapVk(ushort vk)
        {
            SendKey(vk, false);
            Thread.Sleep(20);
            SendKey(vk, true);
        }

        public static void Press(string key, int times = 1, int intervalMs = 120)
        {
            ushort vk = VkOf(key);
            for (int i = 0; i < times; i++)
            {
                SendKey(vk, false);
                Thread.Sleep(Jit(45, 80));
                SendKey(vk, true);
                if (i < times - 1) Thread.Sleep(intervalMs);
            }
            Thread.Sleep(Jit(30, 50));
        }
    }
}
