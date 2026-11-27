using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace Mephisto
{
    // Axis-aligned rectangle in 1920x1080 game coordinates (x, y, width, height), like the regions of Charge-Grinder.
    public struct Rect
    {
        public int X, Y, W, H;
        public Rect(int x, int y, int w, int h) { X = x; Y = y; W = w; H = h; }
        public int Right { get { return X + W; } }
        public int Bottom { get { return Y + H; } }
        public Pt Center { get { return new Pt(X + W / 2, Y + H / 2); } }
        public bool Contains(Pt p) { return p.X > X && p.X < X + W && p.Y > Y && p.Y < Y + H; }
        public static readonly Rect Full = new Rect(0, 0, 1920, 1080);
        public override string ToString() { return "(" + X + "," + Y + " " + W + "x" + H + ")"; }
    }

    public struct Pt
    {
        public int X, Y;
        public Pt(int x, int y) { X = x; Y = y; }
        public override string ToString() { return "(" + X + "," + Y + ")"; }
    }

    // A match result: box in game coordinates plus its normalized score (1 = perfect, like Charge-Grinder's conf).
    public struct Box
    {
        public int X, Y, W, H;
        public double Score;
        public Box(int x, int y, int w, int h, double score) { X = x; Y = y; W = w; H = h; Score = score; }
        public Pt Center { get { return new Pt(X + W / 2, Y + H / 2); } }
        public Rect Rect { get { return new Rect(X, Y, W, H); } }
        public override string ToString() { return "[" + X + "," + Y + " " + W + "x" + H + " " + Score.ToString("0.000") + "]"; }
    }

    // 8-bit image, 3 channels in BGR order (like OpenCV) or 1 channel. Row-major, no padding.
    public sealed class Img
    {
        public readonly int W, H, C;
        public readonly byte[] D;

        public Img(int w, int h, int c) { W = w; H = h; C = c; D = new byte[w * h * c]; }
        public Img(int w, int h, int c, byte[] d) { W = w; H = h; C = c; D = d; }

        public byte At(int x, int y, int ch) { return D[(y * W + x) * C + ch]; }

        // ---------- IO ----------
        public static Img FromBitmap(Bitmap bmp)
        {
            int w = bmp.Width, h = bmp.Height;
            var img = new Img(w, h, 3);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[w * 4];
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), row, 0, w * 4);
                    int o = y * w * 3;
                    for (int x = 0; x < w; x++)
                    {
                        // ignore alpha, like cv2.imread(IMREAD_COLOR)
                        img.D[o++] = row[x * 4];
                        img.D[o++] = row[x * 4 + 1];
                        img.D[o++] = row[x * 4 + 2];
                    }
                }
            }
            finally { bmp.UnlockBits(data); }
            return img;
        }

        public static Img Load(string path)
        {
            // read through a stream so the file is not locked
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var bmp = new Bitmap(fs))
                return FromBitmap(bmp);
        }

        public Bitmap ToBitmap()
        {
            var bmp = new Bitmap(W, H, PixelFormat.Format24bppRgb);
            var data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                var row = new byte[data.Stride];
                for (int y = 0; y < H; y++)
                {
                    for (int x = 0; x < W; x++)
                    {
                        if (C == 3)
                        {
                            int s = (y * W + x) * 3;
                            row[x * 3] = D[s]; row[x * 3 + 1] = D[s + 1]; row[x * 3 + 2] = D[s + 2];
                        }
                        else
                        {
                            byte v = D[y * W + x];
                            row[x * 3] = v; row[x * 3 + 1] = v; row[x * 3 + 2] = v;
                        }
                    }
                    Marshal.Copy(row, 0, new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), data.Stride);
                }
            }
            finally { bmp.UnlockBits(data); }
            return bmp;
        }

        public void Save(string path)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            using (var bmp = ToBitmap()) bmp.Save(path, ImageFormat.Png);
        }

        // ---------- geometry ----------
        public Img Crop(Rect r)
        {
            int x0 = Math.Max(0, r.X), y0 = Math.Max(0, r.Y);
            int x1 = Math.Min(W, r.X + r.W), y1 = Math.Min(H, r.Y + r.H);
            int w = Math.Max(0, x1 - x0), h = Math.Max(0, y1 - y0);
            var o = new Img(w, h, C);
            for (int y = 0; y < h; y++)
                Buffer.BlockCopy(D, ((y0 + y) * W + x0) * C, o.D, y * w * C, w * C);
            return o;
        }

        public Img Clone() { return new Img(W, H, C, (byte[])D.Clone()); }

        public void FillRect(Rect r, byte v)
        {
            int x0 = Math.Max(0, r.X), y0 = Math.Max(0, r.Y);
            int x1 = Math.Min(W, r.X + r.W), y1 = Math.Min(H, r.Y + r.H);
            for (int y = y0; y < y1; y++)
                for (int i = (y * W + x0) * C; i < (y * W + x1) * C; i++) D[i] = v;
        }

        // ---------- color ----------
        // Same fixed-point weights as OpenCV's BGR2GRAY.
        public Img ToGray()
        {
            if (C == 1) return this;
            var o = new Img(W, H, 1);
            int n = W * H;
            for (int i = 0, s = 0; i < n; i++, s += 3)
                o.D[i] = (byte)((D[s] * 1868 + D[s + 1] * 9617 + D[s + 2] * 4899 + 8192) >> 14);
            return o;
        }

        public Img ToBgr()
        {
            if (C == 3) return this;
            var o = new Img(W, H, 3);
            for (int i = 0; i < W * H; i++) { o.D[i * 3] = D[i]; o.D[i * 3 + 1] = D[i]; o.D[i * 3 + 2] = D[i]; }
            return o;
        }

        // OpenCV 8-bit HSV: H in [0,180), S and V in [0,255].
        public Img ToHsv()
        {
            var o = new Img(W, H, 3);
            int n = W * H;
            for (int i = 0; i < n; i++)
            {
                int b = D[i * 3], g = D[i * 3 + 1], r = D[i * 3 + 2];
                int v = Math.Max(r, Math.Max(g, b));
                int mn = Math.Min(r, Math.Min(g, b));
                int diff = v - mn;
                int s = v == 0 ? 0 : (diff * 255 + v / 2) / v;
                double h = 0;
                if (diff != 0)
                {
                    if (v == r) h = 60.0 * (g - b) / diff;
                    else if (v == g) h = 120.0 + 60.0 * (b - r) / diff;
                    else h = 240.0 + 60.0 * (r - g) / diff;
                    if (h < 0) h += 360;
                }
                int hh = (int)Math.Round(h / 2.0);
                if (hh >= 180) hh -= 180;
                o.D[i * 3] = (byte)hh; o.D[i * 3 + 1] = (byte)s; o.D[i * 3 + 2] = (byte)v;
            }
            return o;
        }

        // cv2.inRange: 255 where every channel is within [lo, hi] (inclusive), else 0.
        public Img InRange(int[] lo, int[] hi)
        {
            var o = new Img(W, H, 1);
            int n = W * H;
            for (int i = 0; i < n; i++)
            {
                bool ok = true;
                for (int c = 0; c < C && ok; c++)
                {
                    int v = D[i * C + c];
                    if (v < lo[c] || v > hi[c]) ok = false;
                }
                o.D[i] = ok ? (byte)255 : (byte)0;
            }
            return o;
        }

        // Mean of each channel.
        public double[] Mean()
        {
            var sum = new double[C];
            int n = W * H;
            for (int i = 0; i < n; i++) for (int c = 0; c < C; c++) sum[c] += D[i * C + c];
            for (int c = 0; c < C; c++) sum[c] /= Math.Max(1, n);
            return sum;
        }

        public double MeanSaturation()
        {
            var hsv = ToHsv();
            double s = 0;
            int n = W * H;
            for (int i = 0; i < n; i++) s += hsv.D[i * 3 + 1];
            return s / Math.Max(1, n);
        }

        // Threshold TOZERO on a gray image.
        public Img ThresholdToZero(int t)
        {
            var g = ToGray();
            var o = new Img(g.W, g.H, 1);
            for (int i = 0; i < g.D.Length; i++) o.D[i] = g.D[i] > t ? g.D[i] : (byte)0;
            return o;
        }

        // ---------- resampling ----------
        // INTER_AREA style when shrinking, bilinear when enlarging (per axis).
        public Img Resize(int nw, int nh)
        {
            if (nw == W && nh == H) return this;
            nw = Math.Max(1, nw); nh = Math.Max(1, nh);
            var wx = AxisWeights(W, nw);
            var wy = AxisWeights(H, nh);
            // separable: first along x into float buffer, then along y
            var tmp = new float[H * nw * C];
            for (int y = 0; y < H; y++)
            {
                for (int ox = 0; ox < nw; ox++)
                {
                    var list = wx[ox];
                    for (int c = 0; c < C; c++)
                    {
                        float acc = 0;
                        for (int k = 0; k < list.Count; k++) acc += D[(y * W + list[k].Index) * C + c] * list[k].Weight;
                        tmp[(y * nw + ox) * C + c] = acc;
                    }
                }
            }
            var o = new Img(nw, nh, C);
            for (int oy = 0; oy < nh; oy++)
            {
                var list = wy[oy];
                for (int ox = 0; ox < nw; ox++)
                    for (int c = 0; c < C; c++)
                    {
                        float acc = 0;
                        for (int k = 0; k < list.Count; k++) acc += tmp[(list[k].Index * nw + ox) * C + c] * list[k].Weight;
                        int v = (int)Math.Round(acc);
                        o.D[(oy * nw + ox) * C + c] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v);
                    }
            }
            return o;
        }

        public Img Scale(double f) { return Resize((int)Math.Round(W * f), (int)Math.Round(H * f)); }

        struct Wt { public int Index; public float Weight; public Wt(int i, float w) { Index = i; Weight = w; } }

        static List<Wt>[] AxisWeights(int src, int dst)
        {
            var res = new List<Wt>[dst];
            double scale = (double)src / dst;
            for (int o = 0; o < dst; o++)
            {
                var l = new List<Wt>();
                if (scale >= 1)
                {
                    // area: source interval [o*scale, (o+1)*scale)
                    double a = o * scale, b = (o + 1) * scale;
                    int i0 = (int)Math.Floor(a), i1 = Math.Min(src, (int)Math.Ceiling(b));
                    for (int i = i0; i < i1; i++)
                    {
                        double cover = Math.Min(b, i + 1) - Math.Max(a, i);
                        if (cover > 1e-9) l.Add(new Wt(Math.Min(src - 1, i), (float)(cover / scale)));
                    }
                }
                else
                {
                    // bilinear with pixel-center alignment
                    double s = (o + 0.5) * scale - 0.5;
                    if (s < 0) s = 0;
                    int i0 = (int)Math.Floor(s);
                    if (i0 >= src - 1) { l.Add(new Wt(src - 1, 1f)); }
                    else
                    {
                        float t = (float)(s - i0);
                        l.Add(new Wt(i0, 1 - t));
                        if (t > 0) l.Add(new Wt(i0 + 1, t));
                    }
                }
                res[o] = l;
            }
            return res;
        }

        // Charge-Grinder's Locate._distort: a trapezoid warp used for map nodes seen at an angle.
        public Img Distort(double ratio)
        {
            int w = W, h = H;
            int shift = (int)(w * ratio);
            var src = new double[,] { { 0, 0 }, { w - 1, 0 }, { w - 1, h - 1 }, { 0, h - 1 } };
            var dst = new double[,] { { shift, 0 }, { w - 1 + shift, 0 }, { w - 1 - shift, h - 1 }, { -shift, h - 1 } };
            var m = Homography(src, dst);
            // translation by -shift//2 (python floor division)
            int tx = (int)Math.Floor(-shift / 2.0);
            // combined = T @ M ; we need its inverse to sample source pixels
            var comb = new double[3, 3];
            for (int c = 0; c < 3; c++)
            {
                comb[0, c] = m[0, c] + tx * m[2, c];
                comb[1, c] = m[1, c];
                comb[2, c] = m[2, c];
            }
            var inv = Invert3(comb);
            int ow = w + 1, oh = h;
            var o = new Img(ow, oh, C);
            for (int y = 0; y < oh; y++)
                for (int x = 0; x < ow; x++)
                {
                    double zx = inv[0, 0] * x + inv[0, 1] * y + inv[0, 2];
                    double zy = inv[1, 0] * x + inv[1, 1] * y + inv[1, 2];
                    double zw = inv[2, 0] * x + inv[2, 1] * y + inv[2, 2];
                    if (Math.Abs(zw) < 1e-12) continue;
                    double sx = zx / zw, sy = zy / zw;
                    int x0 = (int)Math.Floor(sx), y0 = (int)Math.Floor(sy);
                    double fx = sx - x0, fy = sy - y0;
                    for (int c = 0; c < C; c++)
                    {
                        double v = Sample(x0, y0, c) * (1 - fx) * (1 - fy) + Sample(x0 + 1, y0, c) * fx * (1 - fy)
                                 + Sample(x0, y0 + 1, c) * (1 - fx) * fy + Sample(x0 + 1, y0 + 1, c) * fx * fy;
                        o.D[(y * ow + x) * C + c] = (byte)Math.Max(0, Math.Min(255, Math.Round(v)));
                    }
                }
            return o;
        }

        double Sample(int x, int y, int c)
        {
            if (x < 0 || y < 0 || x >= W || y >= H) return 0;
            return D[(y * W + x) * C + c];
        }

        static double[,] Homography(double[,] s, double[,] d)
        {
            // solve 8 unknowns (h33 = 1)
            var a = new double[8, 9];
            for (int i = 0; i < 4; i++)
            {
                double x = s[i, 0], y = s[i, 1], u = d[i, 0], v = d[i, 1];
                int r = i * 2;
                a[r, 0] = x; a[r, 1] = y; a[r, 2] = 1; a[r, 6] = -x * u; a[r, 7] = -y * u; a[r, 8] = u;
                a[r + 1, 3] = x; a[r + 1, 4] = y; a[r + 1, 5] = 1; a[r + 1, 6] = -x * v; a[r + 1, 7] = -y * v; a[r + 1, 8] = v;
            }
            for (int col = 0; col < 8; col++)
            {
                int piv = col;
                for (int r = col + 1; r < 8; r++) if (Math.Abs(a[r, col]) > Math.Abs(a[piv, col])) piv = r;
                for (int k = 0; k < 9; k++) { double t = a[col, k]; a[col, k] = a[piv, k]; a[piv, k] = t; }
                double p = a[col, col];
                if (Math.Abs(p) < 1e-12) continue;
                for (int k = 0; k < 9; k++) a[col, k] /= p;
                for (int r = 0; r < 8; r++)
                {
                    if (r == col) continue;
                    double f = a[r, col];
                    if (f == 0) continue;
                    for (int k = 0; k < 9; k++) a[r, k] -= f * a[col, k];
                }
            }
            return new double[,] { { a[0, 8], a[1, 8], a[2, 8] }, { a[3, 8], a[4, 8], a[5, 8] }, { a[6, 8], a[7, 8], 1 } };
        }

        static double[,] Invert3(double[,] m)
        {
            double det = m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1])
                       - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
                       + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
            var r = new double[3, 3];
            if (Math.Abs(det) < 1e-15) { r[0, 0] = r[1, 1] = r[2, 2] = 1; return r; }
            r[0, 0] = (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) / det;
            r[0, 1] = (m[0, 2] * m[2, 1] - m[0, 1] * m[2, 2]) / det;
            r[0, 2] = (m[0, 1] * m[1, 2] - m[0, 2] * m[1, 1]) / det;
            r[1, 0] = (m[1, 2] * m[2, 0] - m[1, 0] * m[2, 2]) / det;
            r[1, 1] = (m[0, 0] * m[2, 2] - m[0, 2] * m[2, 0]) / det;
            r[1, 2] = (m[0, 2] * m[1, 0] - m[0, 0] * m[1, 2]) / det;
            r[2, 0] = (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]) / det;
            r[2, 1] = (m[0, 1] * m[2, 0] - m[0, 0] * m[2, 1]) / det;
            r[2, 2] = (m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0]) / det;
            return r;
        }
    }
}
