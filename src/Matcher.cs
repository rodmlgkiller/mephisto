using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Mephisto
{
    public enum Method { CCoeffNormed, SqDiffNormed, CCorrNormed }

    // Template matching equivalent to cv2.matchTemplate for the three normalized methods.
    // Scores are normalized like Charge-Grinder does: CCOEFF -> (r+1)/2, SQDIFF -> 1-r, CCORR -> r (1 = perfect).
    public static class Matcher
    {
        // Above this many multiply-adds a coarse (half or quarter size) pass is done first.
        const double DirectCostLimit = 2.5e7;

        public static double Normalize(Method m, float raw)
        {
            switch (m)
            {
                case Method.CCoeffNormed: return (raw + 1) / 2.0;
                case Method.SqDiffNormed: return 1 - raw;
                default: return raw;
            }
        }

        // Raw OpenCV-style result map for every position. img and tpl must have the same channel count.
        public static float[] MatchMap(Img img, Img tpl, Method m, out int rw, out int rh)
        {
            rw = img.W - tpl.W + 1;
            rh = img.H - tpl.H + 1;
            if (rw <= 0 || rh <= 0) { rw = rh = 0; return new float[0]; }
            if (img.C != tpl.C) throw new ArgumentException("channel mismatch");
            var res = new float[rw * rh];
            Compute(img, tpl, m, 0, 0, rw, rh, res, rw);
            return res;
        }

        // Score at a set of positions only (used for refinement).
        static float ScoreAt(Img img, Img tpl, Method m, int x, int y)
        {
            var r = new float[1];
            Compute(img, tpl, m, x, y, 1, 1, r, 1);
            return r[0];
        }

        // Core: computes the raw result for positions [x0, x0+w) x [y0, y0+h) into res (row stride = stride).
        static unsafe void Compute(Img img, Img tpl, Method m, int x0, int y0, int w, int h, float[] res, int stride)
        {
            int C = img.C, tw = tpl.W, th = tpl.H, iw = img.W;
            int n = tw * th;
            int rowLen = tw * C;
            // kernel: zero-mean template for CCOEFF, raw template otherwise
            var kernel = new float[n * C];
            var tmean = new double[C];
            for (int i = 0; i < n; i++) for (int c = 0; c < C; c++) tmean[c] += tpl.D[i * C + c];
            for (int c = 0; c < C; c++) tmean[c] /= n;
            double tnorm = 0, tsq = 0;
            for (int i = 0; i < n; i++)
                for (int c = 0; c < C; c++)
                {
                    double v = tpl.D[i * C + c];
                    double z = v - tmean[c];
                    kernel[i * C + c] = (float)(m == Method.CCoeffNormed ? z : v);
                    tnorm += z * z;
                    tsq += v * v;
                }

            byte[] D = img.D;
            Parallel.For(0, h, ry =>
            {
                int y = y0 + ry;
                var sum = new double[C];
                fixed (byte* pimg = D)
                fixed (float* pk = kernel)
                {
                    for (int rx = 0; rx < w; rx++)
                    {
                        int x = x0 + rx;
                        double cross = 0, sq = 0;
                        for (int c = 0; c < C; c++) sum[c] = 0;
                        float* k = pk;
                        for (int ty = 0; ty < th; ty++)
                        {
                            byte* p = pimg + ((y + ty) * iw + x) * C;
                            float acc = 0;
                            int sqi = 0;
                            if (C == 1)
                            {
                                int s1 = 0;
                                for (int i = 0; i < rowLen; i++)
                                {
                                    int v = p[i];
                                    acc += k[i] * v;
                                    s1 += v;
                                    sqi += v * v;
                                }
                                sum[0] += s1;
                            }
                            else
                            {
                                int s0 = 0, s1 = 0, s2 = 0;
                                for (int i = 0; i < rowLen; i += 3)
                                {
                                    int b = p[i], g = p[i + 1], r = p[i + 2];
                                    acc += k[i] * b + k[i + 1] * g + k[i + 2] * r;
                                    s0 += b; s1 += g; s2 += r;
                                    sqi += b * b + g * g + r * r;
                                }
                                sum[0] += s0; sum[1] += s1; sum[2] += s2;
                            }
                            cross += acc;
                            sq += sqi;
                            k += rowLen;
                        }
                        double num, den;
                        if (m == Method.CCoeffNormed)
                        {
                            double var = sq;
                            for (int c = 0; c < C; c++) var -= sum[c] * sum[c] / n;
                            num = cross;
                            den = Math.Sqrt(Math.Max(var, 0) * tnorm);
                        }
                        else if (m == Method.SqDiffNormed)
                        {
                            num = tsq - 2 * cross + sq;
                            den = Math.Sqrt(tsq * sq);
                        }
                        else
                        {
                            num = cross;
                            den = Math.Sqrt(tsq * sq);
                        }
                        double r2;
                        // same guard as OpenCV's common_matchTemplate
                        if (Math.Abs(num) < den) r2 = num / den;
                        else if (Math.Abs(num) < den * 1.125) r2 = num > 0 ? 1 : -1;
                        else r2 = m == Method.SqDiffNormed ? 1 : 0;
                        res[ry * stride + rx] = (float)r2;
                    }
                }
            });
        }

        // All matches with normalized score >= conf, de-duplicated (best first within nmsDist px),
        // returned sorted top-to-bottom then left-to-right. offX/offY are added to the boxes.
        public static List<Box> FindAll(Img img, Img tpl, Method m, double conf, int nmsDist, int offX, int offY, int max)
        {
            var found = new List<Box>();
            if (tpl.W > img.W || tpl.H > img.H || tpl.W == 0 || tpl.H == 0) return found;
            if (img.C != tpl.C) { img = img.ToGray(); tpl = tpl.ToGray(); }

            double cost = (double)(img.W - tpl.W + 1) * (img.H - tpl.H + 1) * tpl.W * tpl.H * img.C;
            var cands = new List<Box>();
            int f = 1;
            if (cost > DirectCostLimit && Math.Min(tpl.W, tpl.H) >= 16)
            {
                f = 2;
                if (cost / 16 > DirectCostLimit && Math.Min(tpl.W, tpl.H) >= 40) f = 4;
            }
            if (f == 1)
            {
                int rw, rh;
                var map = MatchMap(img, tpl, m, out rw, out rh);
                for (int y = 0; y < rh; y++)
                    for (int x = 0; x < rw; x++)
                    {
                        double s = Normalize(m, map[y * rw + x]);
                        if (s >= conf) cands.Add(new Box(x, y, tpl.W, tpl.H, s));
                    }
            }
            else
            {
                var si = img.Resize(img.W / f, img.H / f);
                var st = tpl.Resize(Math.Max(1, (int)Math.Round(tpl.W / (double)f)), Math.Max(1, (int)Math.Round(tpl.H / (double)f)));
                int rw, rh;
                var map = MatchMap(si, st, m, out rw, out rh);
                double coarse = conf - 0.1;
                // local maxima above the coarse threshold
                var seeds = new List<Box>();
                for (int y = 0; y < rh; y++)
                    for (int x = 0; x < rw; x++)
                    {
                        double s = Normalize(m, map[y * rw + x]);
                        if (s < coarse) continue;
                        bool peak = true;
                        for (int dy = -1; dy <= 1 && peak; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int xx = x + dx, yy = y + dy;
                                if ((dx == 0 && dy == 0) || xx < 0 || yy < 0 || xx >= rw || yy >= rh) continue;
                                if (Normalize(m, map[yy * rw + xx]) > s) { peak = false; break; }
                            }
                        if (peak) seeds.Add(new Box(x, y, 0, 0, s));
                    }
                seeds.Sort((a, b) => b.Score.CompareTo(a.Score));
                if (seeds.Count > 60) seeds.RemoveRange(60, seeds.Count - 60);
                int fw = img.W - tpl.W + 1, fh = img.H - tpl.H + 1;
                foreach (var sd in seeds)
                {
                    int bx = -1, by = -1; double best = -2;
                    for (int y = sd.Y * f - f; y <= sd.Y * f + f; y++)
                        for (int x = sd.X * f - f; x <= sd.X * f + f; x++)
                        {
                            if (x < 0 || y < 0 || x >= fw || y >= fh) continue;
                            double s = Normalize(m, ScoreAt(img, tpl, m, x, y));
                            if (s > best) { best = s; bx = x; by = y; }
                        }
                    if (bx >= 0 && best >= conf) cands.Add(new Box(bx, by, tpl.W, tpl.H, best));
                }
            }

            cands.Sort((a, b) => b.Score.CompareTo(a.Score));
            // never keep two hits that overlap by more than half the template
            nmsDist = Math.Max(nmsDist, Math.Min(tpl.W, tpl.H) / 2);
            foreach (var c in cands)
            {
                bool near = false;
                foreach (var k in found)
                    if (Math.Abs(k.X - c.X) <= nmsDist && Math.Abs(k.Y - c.Y) <= nmsDist) { near = true; break; }
                if (near) continue;
                found.Add(c);
                if (found.Count >= max) break;
            }
            for (int i = 0; i < found.Count; i++)
            {
                var b = found[i];
                found[i] = new Box(b.X + offX, b.Y + offY, b.W, b.H, b.Score);
            }
            found.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
            return found;
        }

        // Best score anywhere (cv2.minMaxLoc on the normalized map). Returns -1 if the template does not fit.
        public static double BestScore(Img img, Img tpl, Method m, out Pt where)
        {
            where = new Pt(-1, -1);
            if (tpl.W > img.W || tpl.H > img.H) return -1;
            if (img.C != tpl.C) { img = img.ToGray(); tpl = tpl.ToGray(); }
            double cost = (double)(img.W - tpl.W + 1) * (img.H - tpl.H + 1) * tpl.W * tpl.H * img.C;
            if (cost > DirectCostLimit * 4 && Math.Min(tpl.W, tpl.H) >= 16)
            {
                var all = FindAll(img, tpl, m, -10, 0, 0, 0, 1);
                if (all.Count == 0) return -1;
                where = new Pt(all[0].X, all[0].Y);
                return all[0].Score;
            }
            int rw, rh;
            var map = MatchMap(img, tpl, m, out rw, out rh);
            double best = -10;
            for (int i = 0; i < map.Length; i++)
            {
                double s = Normalize(m, map[i]);
                if (s > best) { best = s; where = new Pt(i % rw, i / rw); }
            }
            return best;
        }
    }
}
