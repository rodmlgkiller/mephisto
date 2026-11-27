using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Mephisto
{
    // Options for a template lookup (mirrors Charge-Grinder's LocatePreset parameters).
    public sealed class Look
    {
        public double Conf = 0.9;
        public bool Rgb;
        public Method Method = Method.CCoeffNormed;
        public double Comp = 1, VComp = 0, HComp = 0, Distort = 0;
        public int Nms = 8;

        public static Look Gray(double conf = 0.9) { return new Look { Conf = conf }; }
        public static Look Color(double conf = 0.9) { return new Look { Conf = conf, Rgb = true }; }
        public Look With(Method m) { var l = (Look)MemberwiseClone(); l.Method = m; return l; }
        public Look Scaled(double comp) { var l = (Look)MemberwiseClone(); l.Comp = comp; return l; }
    }

    public enum RunState { Idle, Running, Paused, Stopping }

    // Everything a task needs: screen access, detection, input, waiting, pause/stop handling and progress reporting.
    public sealed class Bot
    {
        // ---------- run control (set from the UI thread) ----------
        volatile bool stop;
        volatile bool paused;
        volatile string pauseReason;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        public RunState State { get { return stop ? RunState.Stopping : paused ? RunState.Paused : RunState.Running; } }
        public string PauseReason { get { return pauseReason; } }

        public event Action<string> Status;      // short status line for the HUD
        public event Action StateChanged;

        public bool StopOnMouseMove = true;
        public bool SaveDebugShots = true;
        public int AutoResumeIdleSec;            // > 0: resume automatic pauses after this many idle seconds
        public bool FixUiStyle;                  // switch the game's Dark UI style to Default when found (UiStyle)
        public bool UiStyleSwitched;             // this run switched it: the Runner puts Dark back at the end
        public const string UserPause = "pausado por el usuario";

        public void RequestStop() { stop = true; wake.Set(); FireState(); }

        public void Pause(string reason)
        {
            if (paused) return;
            pauseReason = reason;
            paused = true;
            Log.Warn("Pausado: " + reason);
            FireState();
        }

        public void Resume()
        {
            if (!paused) return;
            paused = false;
            pauseReason = null;
            wake.Set();
            FireState();
        }

        void FireState() { var h = StateChanged; if (h != null) try { h(); } catch { } }

        public void Report(string s)
        {
            var h = Status;
            if (h != null) try { h(s); } catch { }
        }

        // Called before every action and inside every wait loop.
        public void CheckPoint()
        {
            if (pinned) return; // offline analysis of a fixed image (tests, diagnosis): no game needed
            if (stop) throw new StopException("Detenido por el usuario");
            if (!GameWindow.Exists) throw new StopException("Limbus Company no está abierto");
            if (!paused && !GameWindow.IsForeground) Pause("Limbus Company no está en primer plano");
            if (!paused && StopOnMouseMove && Input.UserMovedMouse()) Pause("Has movido el ratón");
            if (!paused) return;
            while (paused && !stop)
            {
                wake.WaitOne(250);
                // unattended (scheduled) runs carry on by themselves once nobody has used the PC for a while
                if (AutoResumeIdleSec > 0 && pauseReason != null && pauseReason != UserPause && Native.IdleSeconds() >= AutoResumeIdleSec)
                {
                    Log.Info("Reanudo solo: el PC lleva " + AutoResumeIdleSec + " s sin usarse");
                    Resume();
                }
            }
            if (stop) throw new StopException("Detenido por el usuario");
            // resuming: bring the game back and give the user a moment
            Report("Reanudando...");
            GameWindow.Focus();
            Input.ForgetCursor();
            for (int i = 0; i < 15; i++) { Thread.Sleep(100); if (stop) throw new StopException("Detenido por el usuario"); }
            Invalidate();
        }

        // ---------- frames ----------
        Img frame, gray;
        long frameAt;
        readonly Stopwatch clock = Stopwatch.StartNew();
        public int MaxFrameAgeMs = 70;

        public void Invalidate() { if (!pinned) { frame = null; gray = null; } }

        // Offline use (diagnosis/tests): analyse a fixed image instead of live captures.
        bool pinned;
        public void UseFrame(Img img)
        {
            frame = img;
            gray = null;
            pinned = true;
            frameAt = clock.ElapsedMilliseconds;
            MaxFrameAgeMs = int.MaxValue;
        }

        public Img Frame
        {
            get
            {
                if (frame == null || clock.ElapsedMilliseconds - frameAt > MaxFrameAgeMs) Snap();
                return frame;
            }
        }

        public Img Gray
        {
            get
            {
                var f = Frame;
                if (gray == null) gray = f.ToGray();
                return gray;
            }
        }

        public Img Snap()
        {
            CheckPoint();
            Img img = null;
            for (int i = 0; i < 5 && img == null; i++)
            {
                img = GameWindow.Capture();
                if (img == null) Thread.Sleep(200);
            }
            if (img == null) throw new StopException("No se pudo capturar la ventana del juego");
            frame = img;
            gray = null;
            frameAt = clock.ElapsedMilliseconds;
            return frame;
        }

        // ---------- detection ----------
        public Box? Find(string key, Look o = null) { return Find(key, Assets.Region(key), o); }

        public Box? Find(string key, Rect region, Look o = null)
        {
            var all = FindAll(key, region, o, 1);
            if (all.Count == 0) return null;
            return all[0];
        }

        // Best match above the threshold in the region (on the current frame, or on `image` if given).
        public List<Box> FindAll(string key, Rect region, Look o = null, int max = 30, Img image = null)
        {
            if (o == null) o = Look.Gray();
            string name = Assets.BaseName(key);
            var tpl = Assets.Variant(name, o.Comp, o.VComp, o.HComp, o.Distort, !o.Rgb);
            Img src;
            if (image != null) src = o.Rgb ? image.ToBgr() : image.ToGray();
            else src = o.Rgb ? Frame : Gray;
            var crop = src.Crop(region);
            var res = Matcher.FindAll(crop, tpl, o.Method, o.Conf, o.Nms, Math.Max(0, region.X), Math.Max(0, region.Y), 50);
            if (max == 1 && res.Count > 1)
            {
                res.Sort((a, b) => b.Score.CompareTo(a.Score));
                res.RemoveRange(1, res.Count - 1);
            }
            else if (res.Count > max) res.RemoveRange(max, res.Count - max);
            return res;
        }

        // Waits until the template is found at the same place twice in a row (popups slide in on chains).
        public Box? FindStable(string key, Rect region, Look o = null, double timeoutSec = 3)
        {
            var sw = Stopwatch.StartNew();
            Box? last = null;
            while (sw.Elapsed.TotalSeconds < timeoutSec)
            {
                Invalidate();
                var b = Find(key, region, o);
                if (b.HasValue && last.HasValue && Math.Abs(b.Value.X - last.Value.X) <= 2 && Math.Abs(b.Value.Y - last.Value.Y) <= 2)
                    return b;
                last = b;
                Sleep(150);
            }
            return last;
        }

        public Box? FindStable(string key, Look o = null, double timeoutSec = 3) { return FindStable(key, Assets.Region(key), o, timeoutSec); }

        // Clicks a template once it stopped moving.
        public bool ClickStable(string key, Look o = null, double timeoutSec = 3)
        {
            var b = FindStable(key, o, timeoutSec);
            if (!b.HasValue) return false;
            Click(b.Value.Center);
            return true;
        }

        public bool Has(string key, Look o = null) { return Find(key, o).HasValue; }
        public bool Has(string key, Rect region, Look o = null) { return Find(key, region, o).HasValue; }

        // Best normalized score of a template in a region (for logging/tuning).
        public double Score(string key, Rect region, Look o = null)
        {
            if (o == null) o = Look.Gray();
            var tpl = Assets.Variant(Assets.BaseName(key), o.Comp, o.VComp, o.HComp, o.Distort, !o.Rgb);
            var crop = (o.Rgb ? Frame : Gray).Crop(region);
            Pt w;
            return Matcher.BestScore(crop, tpl, o.Method, out w);
        }

        public double Score(string key, Look o = null) { return Score(key, Assets.Region(key), o); }

        public List<OcrLine> Read(Rect region, double scale = 2.0) { return Ocr.Read(Frame, region, scale); }
        public string ReadText(Rect region, double scale = 2.0) { return Ocr.ReadText(Frame, region, scale); }

        // Finds the OCR line that best contains `wanted` (score >= minScore).
        public OcrLine FindText(Rect region, string wanted, double minScore = 0.8, double scale = 2.0)
        {
            OcrLine best = null;
            double bs = minScore;
            foreach (var l in Read(region, scale))
            {
                double s = Text.ContainsScore(l.Text, wanted);
                if (s >= bs) { bs = s; best = l; }
            }
            return best;
        }

        // ---------- input ----------
        public void Click(int x, int y, int jitter = 3)
        {
            CheckPoint();
            Input.Click(x, y, jitter);
            Invalidate();
        }

        public void Click(Pt p, int jitter = 3) { Click(p.X, p.Y, jitter); }

        public bool ClickIf(string key, Look o = null) { return ClickIf(key, Assets.Region(key), o); }

        public bool ClickIf(string key, Rect region, Look o = null)
        {
            var b = Find(key, region, o);
            if (!b.HasValue) return false;
            Click(b.Value.Center);
            return true;
        }

        public void MoveTo(int x, int y) { CheckPoint(); Input.MoveTo(x, y); }

        public void Press(string key, int times = 1, int intervalMs = 120)
        {
            CheckPoint();
            Input.Press(key, times, intervalMs);
            Invalidate();
        }

        public void Drag(int x1, int y1, int x2, int y2, int ms = 350)
        {
            CheckPoint();
            Input.Drag(x1, y1, x2, y2, ms);
            Invalidate();
        }

        // Mouse wheel at the current mouse position (positive = up).
        public void Scroll(int notches)
        {
            CheckPoint();
            Input.Scroll(notches);
            Invalidate();
        }

        public void MouseDown() { CheckPoint(); Input.MouseDown(); }
        public void MouseUp() { Input.MouseUp(); Invalidate(); }

        // ---------- timing ----------
        public void Sleep(int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                CheckPoint();
                Thread.Sleep((int)Math.Min(50, Math.Max(1, ms - sw.ElapsedMilliseconds)));
            }
            Invalidate();
        }

        // Charge-Grinder's wait_while_condition: loops while cond() is true; false on timeout.
        public bool WaitWhile(Func<bool> cond, double timeoutSec = 20, Action each = null, double intervalSec = 0.5)
        {
            var sw = Stopwatch.StartNew();
            while (true)
            {
                Invalidate();
                if (!cond()) return true;
                if (sw.Elapsed.TotalSeconds > timeoutSec) return false;
                if (each != null) each();
                Sleep((int)(intervalSec * 1000));
            }
        }

        public bool WaitUntil(Func<bool> cond, double timeoutSec = 20, Action each = null, double intervalSec = 0.3)
        {
            return WaitWhile(() => !cond(), timeoutSec, each, intervalSec);
        }

        public bool WaitFor(string key, double timeoutSec = 5, Look o = null)
        {
            return WaitUntil(() => Has(key, o), timeoutSec, null, 0.1);
        }

        // Clicks a point and waits until verify() is true; re-clicks up to `retries` times (Charge-Grinder's Action/ver).
        public bool ClickVerify(Pt p, Func<bool> verify, int retries = 3, double timeoutSec = 3)
        {
            for (int i = 0; i <= retries; i++)
            {
                Click(p);
                if (WaitUntil(verify, timeoutSec, null, 0.1)) return true;
                Log.Info("  la verificación falló, reintento " + (i + 1));
            }
            return false;
        }

        // Clicks a template (if visible) and waits for `nextKey` to appear.
        public bool ClickThen(string key, string nextKey, int retries = 3, double timeoutSec = 3, Look o = null, Look nextLook = null)
        {
            var b = Find(key, o);
            if (!b.HasValue) return false;
            return ClickVerify(b.Value.Center, () => Has(nextKey, nextLook), retries, timeoutSec);
        }

        // Clicks and waits until the region changes (Charge-Grinder's "!" verifiers).
        public bool ClickUntilChanged(Pt p, Rect region, int retries = 3, double timeoutSec = 3)
        {
            var before = Frame.Crop(region).ToGray();
            return ClickVerify(p, () => Changed(before, region), retries, timeoutSec);
        }

        public bool Changed(Img before, Rect region)
        {
            var now = Gray.Crop(region);
            if (now.W != before.W || now.H != before.H) return true;
            Pt w;
            double s = Matcher.BestScore(now, before, Method.SqDiffNormed, out w);
            return s < 0.985;
        }

        // Saves the current frame for diagnosis (debug\<tag>_<time>.png), at most one per tag every 30 s.
        readonly Dictionary<string, long> lastShot = new Dictionary<string, long>();
        public void DebugShot(string tag)
        {
            if (!SaveDebugShots) return;
            try
            {
                long now = clock.ElapsedMilliseconds, last;
                if (lastShot.TryGetValue(tag, out last) && now - last < 30000) return;
                lastShot[tag] = now;
                var f = frame ?? GameWindow.Capture();
                if (f == null) return;
                string dir = Paths.Debug;
                // keep the folder small
                var files = Directory.GetFiles(dir, "*.png");
                if (files.Length > 200)
                {
                    Array.Sort(files, (a, b) => File.GetLastWriteTime(a).CompareTo(File.GetLastWriteTime(b)));
                    for (int i = 0; i < files.Length - 150; i++) try { File.Delete(files[i]); } catch { }
                }
                f.Save(Path.Combine(dir, DateTime.Now.ToString("MMdd_HHmmss") + "_" + tag + ".png"));
            }
            catch { }
        }
    }
}
