using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace Mephisto
{
    // Draws the app icon (a gold bus wheel on a dark plate) and writes a multi-size .ico with PNG entries.
    public static class IconMaker
    {
        public static Bitmap Draw(int size)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float s = size / 256f;
                var plate = new RectangleF(8 * s, 8 * s, 240 * s, 240 * s);
                using (var path = RoundRect(plate, 48 * s))
                {
                    using (var b = new LinearGradientBrush(plate, Color.FromArgb(46, 38, 30), Color.FromArgb(14, 12, 11), 90f)) g.FillPath(b, path);
                    using (var p = new Pen(Color.FromArgb(222, 168, 66), Math.Max(1f, 10 * s))) g.DrawPath(p, path);
                }
                // steering wheel (the bus "Mephistopheles")
                var gold = Color.FromArgb(236, 182, 74);
                float cx = 128 * s, cy = 132 * s;
                using (var p = new Pen(gold, Math.Max(1.5f, 18 * s)))
                {
                    g.DrawEllipse(p, cx - 72 * s, cy - 72 * s, 144 * s, 144 * s);
                    for (int i = 0; i < 3; i++)
                    {
                        double a = Math.PI / 2 + i * 2 * Math.PI / 3;
                        g.DrawLine(p, cx, cy, cx + (float)Math.Cos(a) * 70 * s, cy + (float)Math.Sin(a) * 70 * s);
                    }
                }
                using (var b = new SolidBrush(gold)) g.FillEllipse(b, cx - 22 * s, cy - 22 * s, 44 * s, 44 * s);
                using (var b = new SolidBrush(Color.FromArgb(196, 52, 42))) g.FillEllipse(b, cx - 10 * s, cy - 10 * s, 20 * s, 20 * s);
            }
            return bmp;
        }

        static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // 32-bit BGRA bottom-up DIB with an empty AND mask (the alpha channel does the masking).
        static void WriteDib(Bitmap bmp, Stream s)
        {
            int w = bmp.Width, h = bmp.Height;
            var bw = new BinaryWriter(s);
            bw.Write(40); bw.Write(w); bw.Write(h * 2); bw.Write((short)1); bw.Write((short)32);
            bw.Write(0); bw.Write(w * h * 4); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
            for (int y = h - 1; y >= 0; y--)
                for (int x = 0; x < w; x++)
                {
                    var c = bmp.GetPixel(x, y);
                    bw.Write(c.B); bw.Write(c.G); bw.Write(c.R); bw.Write(c.A);
                }
            int maskRow = ((w + 31) / 32) * 4;
            bw.Write(new byte[maskRow * h]);
            bw.Flush();
        }

        public static void Write(string path)
        {
            int[] sizes = { 16, 24, 32, 48, 64, 256 };
            var pngs = new List<byte[]>();
            foreach (int sz in sizes)
                using (var bmp = Draw(sz))
                using (var ms = new MemoryStream())
                {
                    if (sz >= 256) bmp.Save(ms, ImageFormat.Png); // PNG only for the big one, classic DIB for the rest
                    else WriteDib(bmp, ms);
                    pngs.Add(ms.ToArray());
                }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            using (var fs = new FileStream(path, FileMode.Create))
            using (var w = new BinaryWriter(fs))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0); w.Write((byte)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(pngs[i].Length);
                    w.Write(offset);
                    offset += pngs[i].Length;
                }
                foreach (var p in pngs) w.Write(p);
            }
        }
    }
}
