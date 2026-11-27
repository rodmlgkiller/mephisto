using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

namespace Mephisto
{
    public sealed class OcrLine
    {
        public string Text;
        public Rect Box;   // game coordinates
        public override string ToString() { return Text + " " + Box; }
    }

    // Windows' built-in OCR (Windows.Media.Ocr), English recognizer (the game must be in English).
    public static class Ocr
    {
        static OcrEngine engine;
        static readonly object gate = new object();
        public static string Error;

        static OcrEngine Engine
        {
            get
            {
                if (engine != null) return engine;
                lock (gate)
                {
                    if (engine != null) return engine;
                    try
                    {
                        engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
                        if (engine == null) engine = OcrEngine.TryCreateFromUserProfileLanguages();
                        if (engine == null) Error = "No hay motor OCR de Windows disponible";
                    }
                    catch (Exception e) { Error = e.Message; }
                    return engine;
                }
            }
        }

        public static bool Available { get { return Engine != null; } }

        static T Wait<T>(IAsyncOperation<T> op)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (op.Status == AsyncStatus.Started)
            {
                if (sw.ElapsedMilliseconds > 5000) { op.Cancel(); throw new TimeoutException("OCR timeout"); }
                Thread.Sleep(3);
            }
            if (op.Status != AsyncStatus.Completed) throw new InvalidOperationException("OCR " + op.Status);
            return op.GetResults();
        }

        // Reads the lines of text inside region (game coords). Small text reads better upscaled (scale 2).
        // binarize > 0: pixels brighter than that become black text on white (small light-on-dark numbers).
        public static List<OcrLine> Read(Img frame, Rect region, double scale = 2.0, bool invert = false, int binarize = 0)
        {
            var lines = new List<OcrLine>();
            var eng = Engine;
            if (eng == null || frame == null) return lines;
            var crop = frame.Crop(region);
            if (crop.W < 4 || crop.H < 4) return lines;
            if (scale != 1) crop = crop.Resize((int)(crop.W * scale), (int)(crop.H * scale));
            var bgra = new byte[crop.W * crop.H * 4];
            for (int i = 0; i < crop.W * crop.H; i++)
            {
                byte b, g, r;
                if (crop.C == 3) { b = crop.D[i * 3]; g = crop.D[i * 3 + 1]; r = crop.D[i * 3 + 2]; }
                else { b = g = r = crop.D[i]; }
                if (invert) { b = (byte)(255 - b); g = (byte)(255 - g); r = (byte)(255 - r); }
                if (binarize > 0) { b = g = r = (byte)(0.114 * b + 0.587 * g + 0.299 * r > binarize ? 0 : 255); }
                bgra[i * 4] = b; bgra[i * 4 + 1] = g; bgra[i * 4 + 2] = r; bgra[i * 4 + 3] = 255;
            }
            OcrResult res;
            lock (gate)
            {
                var buf = CryptographicBuffer.CreateFromByteArray(bgra);
                var sb = SoftwareBitmap.CreateCopyFromBuffer(buf, BitmapPixelFormat.Bgra8, crop.W, crop.H, BitmapAlphaMode.Premultiplied);
                res = Wait(eng.RecognizeAsync(sb));
            }
            int ox = Math.Max(0, region.X), oy = Math.Max(0, region.Y);
            foreach (var line in res.Lines)
            {
                double x0 = double.MaxValue, y0 = double.MaxValue, x1 = 0, y1 = 0;
                foreach (var w in line.Words)
                {
                    var r = w.BoundingRect;
                    x0 = Math.Min(x0, r.X); y0 = Math.Min(y0, r.Y);
                    x1 = Math.Max(x1, r.X + r.Width); y1 = Math.Max(y1, r.Y + r.Height);
                }
                lines.Add(new OcrLine
                {
                    Text = line.Text,
                    Box = new Rect(ox + (int)(x0 / scale), oy + (int)(y0 / scale), (int)((x1 - x0) / scale), (int)((y1 - y0) / scale))
                });
            }
            return lines;
        }

        public static string ReadText(Img frame, Rect region, double scale = 2.0, int binarize = 0)
        {
            var sb = new StringBuilder();
            foreach (var l in Read(frame, region, scale, false, binarize)) { if (sb.Length > 0) sb.Append(' '); sb.Append(l.Text); }
            return sb.ToString();
        }
    }

    public static class Text
    {
        // Lowercase letters and digits only ("Hell's Chicken" -> "hellschicken").
        public static string Norm(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s.ToLowerInvariant())
                if (char.IsLetterOrDigit(c)) sb.Append(c);
            return sb.ToString();
        }

        public static int Levenshtein(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length];
        }

        // 1 = identical after normalization.
        public static double Similarity(string a, string b)
        {
            a = Norm(a); b = Norm(b);
            if (a.Length == 0 && b.Length == 0) return 1;
            if (a.Length == 0 || b.Length == 0) return 0;
            return 1.0 - (double)Levenshtein(a, b) / Math.Max(a.Length, b.Length);
        }

        // Similarity allowing the OCR text to contain extra characters around the wanted text.
        public static double ContainsScore(string haystack, string needle)
        {
            string h = Norm(haystack), n = Norm(needle);
            if (n.Length == 0) return 0;
            if (h.Contains(n)) return 1;
            if (h.Length <= n.Length) return Similarity(h, n);
            double best = 0;
            for (int i = 0; i + n.Length <= h.Length; i++)
                best = Math.Max(best, 1.0 - (double)Levenshtein(h.Substring(i, n.Length), n) / n.Length);
            return best;
        }

        // Number written in the game's stylized digits, read by OCR with letter look-alikes
        // ("qo" -> 40, "GO" -> 60, "I" -> 1). Returns -1 if there is no digit-like character.
        public static int ParseNumber(string s)
        {
            if (s == null) return -1;
            var sb = new StringBuilder();
            bool started = false;
            foreach (char c in s)
            {
                char d = DigitOf(c);
                if (d != '\0') { sb.Append(d); started = true; }
                else if (started && c != ' ') break;
            }
            if (sb.Length == 0 || sb.Length > 6) return -1;
            return int.Parse(sb.ToString());
        }

        static char DigitOf(char c)
        {
            if (char.IsDigit(c)) return c;
            switch (c)
            {
                case 'o': case 'O': case 'D': case 'Q': return '0';
                case 'I': case 'l': case 'i': case '|': case '!': case 'j': case 'J': return '1';
                case 'Z': case 'z': return '2';
                case 'q': case 'A': return '4';
                case 'S': case 's': return '5';
                case 'G': case 'b': return '6';
                case 'T': return '7';
                case 'B': return '8';
                case 'g': return '9';
                default: return '\0';
            }
        }

        // First integer in a string (OCR of "Lv60", "x 3", "STAGE 10"), or -1.
        public static int FirstInt(string s)
        {
            if (s == null) return -1;
            int i = 0;
            while (i < s.Length && !char.IsDigit(s[i])) i++;
            if (i == s.Length) return -1;
            int v = 0;
            while (i < s.Length && char.IsDigit(s[i]) && v < 100000) { v = v * 10 + (s[i] - '0'); i++; }
            return v;
        }
    }
}
