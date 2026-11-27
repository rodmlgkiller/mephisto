using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;

namespace Mephisto
{
    // Finds the Limbus Company window, captures it and converts between game space (1920x1080) and screen pixels.
    public static class GameWindow
    {
        public const string ProcessName = "LimbusCompany";
        static IntPtr cached = IntPtr.Zero;

        public static IntPtr Handle
        {
            get
            {
                if (cached != IntPtr.Zero && Native.IsWindow(cached)) return cached;
                cached = IntPtr.Zero;
                foreach (var p in Process.GetProcessesByName(ProcessName))
                {
                    try
                    {
                        if (p.MainWindowHandle != IntPtr.Zero) { cached = p.MainWindowHandle; break; }
                    }
                    catch { }
                }
                return cached;
            }
        }

        public static bool Exists { get { return Handle != IntPtr.Zero; } }

        public static bool IsForeground
        {
            get
            {
                IntPtr h = Handle;
                return h != IntPtr.Zero && Native.GetForegroundWindow() == h;
            }
        }

        // Client area in screen pixels.
        public static Rectangle ClientRect
        {
            get
            {
                IntPtr h = Handle;
                if (h == IntPtr.Zero) return Rectangle.Empty;
                Native.RECT r;
                Native.GetClientRect(h, out r);
                var p = new Native.POINT();
                Native.ClientToScreen(h, ref p);
                return new Rectangle(p.X, p.Y, r.Right - r.Left, r.Bottom - r.Top);
            }
        }

        // Scale from game space to screen pixels (1.0 at 1920x1080).
        public static double Scale
        {
            get
            {
                var r = ClientRect;
                return r.Width > 0 ? r.Width / 1920.0 : 1.0;
            }
        }

        public static Point ToScreen(int gx, int gy)
        {
            var r = ClientRect;
            double s = r.Width > 0 ? r.Width / 1920.0 : 1.0;
            return new Point(r.X + (int)Math.Round(gx * s), r.Y + (int)Math.Round(gy * s));
        }

        public static Pt ToGame(int sx, int sy)
        {
            var r = ClientRect;
            double s = r.Width > 0 ? r.Width / 1920.0 : 1.0;
            return new Pt((int)Math.Round((sx - r.X) / s), (int)Math.Round((sy - r.Y) / s));
        }

        // Brings the game to the foreground (works around the foreground lock).
        public static bool Focus()
        {
            IntPtr h = Handle;
            if (h == IntPtr.Zero) return false;
            if (Native.IsIconic(h)) Native.ShowWindow(h, Native.SW_RESTORE);
            if (Native.GetForegroundWindow() == h) return true;
            IntPtr fg = Native.GetForegroundWindow();
            uint pid;
            uint fgThread = Native.GetWindowThreadProcessId(fg, out pid);
            uint me = Native.GetCurrentThreadId();
            bool attached = fgThread != 0 && fgThread != me && Native.AttachThreadInput(me, fgThread, true);
            try
            {
                // a harmless Alt tap lets this process take the foreground
                Input.TapVk(0x12);
                Native.BringWindowToTop(h);
                Native.SetForegroundWindow(h);
            }
            finally
            {
                if (attached) Native.AttachThreadInput(me, fgThread, false);
            }
            for (int i = 0; i < 20 && Native.GetForegroundWindow() != h; i++) Thread.Sleep(50);
            return Native.GetForegroundWindow() == h;
        }

        // Captures the client area and returns it in game space (resized to 1920x1080 when needed).
        // Uses a screen copy when the game is in front (fast) and PrintWindow otherwise.
        public static Img Capture()
        {
            IntPtr h = Handle;
            if (h == IntPtr.Zero) return null;
            var r = ClientRect;
            if (r.Width <= 0 || r.Height <= 0) return null;
            Img img = null;
            if (UsePrintWindow || !IsForeground) img = CapturePrintWindowFast(h, r);
            if (img == null) img = IsForeground ? CaptureScreen(r) : CapturePrintWindow(h, r);
            if (img == null) return null;
            if (img.W != 1920 || img.H != 1080)
            {
                int nh = (int)Math.Round(img.H * 1920.0 / img.W);
                img = img.Resize(1920, nh);
                if (nh != 1080)
                {
                    // non 16:9 window: pad or crop to 1080 rows so regions stay valid
                    var full = new Img(1920, 1080, 3);
                    int rows = Math.Min(1080, nh);
                    Buffer.BlockCopy(img.D, 0, full.D, 0, rows * 1920 * 3);
                    img = full;
                }
            }
            return img;
        }

        // PrintWindow copies the game's own window, so windows on top of it (a video, the HUD, notifications) never get in the way.
        public static bool UsePrintWindow = true;

        public static Img CaptureScreenArea(Rectangle r) { return CaptureScreen(r); }

        // PrintWindow into a GDI bitmap (no GDI+); null if it fails or comes back black.
        static Img CapturePrintWindowFast(IntPtr h, Rectangle client)
        {
            Native.RECT wr;
            if (!Native.GetWindowRect(h, out wr)) return null;
            int ww = wr.Right - wr.Left, wh = wr.Bottom - wr.Top;
            if (ww <= 0 || wh <= 0) return null;
            IntPtr screen = Native.GetDC(IntPtr.Zero);
            IntPtr mem = Native.CreateCompatibleDC(screen);
            IntPtr bmp = Native.CreateCompatibleBitmap(screen, ww, wh);
            IntPtr old = Native.SelectObject(mem, bmp);
            try
            {
                if (!Native.PrintWindow(h, mem, 2)) return null;
                var full = FromHBitmap(mem, bmp, ww, wh);
                var img = full.Crop(new Rect(client.X - wr.Left, client.Y - wr.Top, client.Width, client.Height));
                return LooksBlack(img) ? null : img;
            }
            finally
            {
                Native.SelectObject(mem, old);
                Native.DeleteObject(bmp);
                Native.DeleteDC(mem);
                Native.ReleaseDC(IntPtr.Zero, screen);
            }
        }

        static bool LooksBlack(Img img)
        {
            long sum = 0; int n = 0;
            for (int i = 0; i < img.D.Length; i += 997) { sum += img.D[i]; n++; }
            return n > 0 && sum / n < 2;
        }

        static Img CaptureScreen(Rectangle r)
        {
            IntPtr screen = Native.GetDC(IntPtr.Zero);
            IntPtr mem = Native.CreateCompatibleDC(screen);
            IntPtr bmp = Native.CreateCompatibleBitmap(screen, r.Width, r.Height);
            IntPtr old = Native.SelectObject(mem, bmp);
            try
            {
                Native.BitBlt(mem, 0, 0, r.Width, r.Height, screen, r.X, r.Y, Native.SRCCOPY);
                return FromHBitmap(mem, bmp, r.Width, r.Height);
            }
            finally
            {
                Native.SelectObject(mem, old);
                Native.DeleteObject(bmp);
                Native.DeleteDC(mem);
                Native.ReleaseDC(IntPtr.Zero, screen);
            }
        }

        static Img CapturePrintWindow(IntPtr h, Rectangle client)
        {
            Native.RECT wr;
            Native.GetWindowRect(h, out wr);
            int ww = wr.Right - wr.Left, wh = wr.Bottom - wr.Top;
            if (ww <= 0 || wh <= 0) return null;
            using (var bmp = new Bitmap(ww, wh, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    try { Native.PrintWindow(h, hdc, 2); }
                    finally { g.ReleaseHdc(hdc); }
                }
                var full = Img.FromBitmap(bmp);
                return full.Crop(new Rect(client.X - wr.Left, client.Y - wr.Top, client.Width, client.Height));
            }
        }

        static Img FromHBitmap(IntPtr dc, IntPtr bmp, int w, int h)
        {
            var bmi = new Native.BITMAPINFO();
            bmi.bmiHeader.biSize = 40;
            bmi.bmiHeader.biWidth = w;
            bmi.bmiHeader.biHeight = -h;
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmi.bmiColors = new uint[3];
            var buf = new byte[w * h * 4];
            Native.GetDIBits(dc, bmp, 0, (uint)h, buf, ref bmi, 0);
            var img = new Img(w, h, 3);
            for (int i = 0, j = 0; i < w * h; i++, j += 4)
            {
                img.D[i * 3] = buf[j];
                img.D[i * 3 + 1] = buf[j + 1];
                img.D[i * 3 + 2] = buf[j + 2];
            }
            return img;
        }
    }
}
