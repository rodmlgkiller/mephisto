using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace Mephisto
{
    public static class Program
    {
        public const string Version = "0.2.4";
        public static bool ConsoleMode;

        [STAThread]
        public static int Main(string[] args)
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            Native.MakeDpiAware();
            string autoRun = null;
            bool tray = false;
            if (args.Length >= 2 && args[0] == "--run") autoRun = args[1];
            else if (args.Length > 0 && args[0] == "--tray") tray = true;   // started with Windows: stay in the tray
            else if (args.Length > 0 && args[0].StartsWith("--"))
            {
                ConsoleMode = true;
                try { Native.AttachConsole(-1); } catch { }
                try { return Cli.Run(args); }
                catch (Exception e) { Console.WriteLine("ERROR: " + e); return 1; }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // before anything is written: opened inside the ZIP there are no templates next to the exe
            bool fatal;
            string problem = Install.Problem(out fatal);
            if (problem != null)
            {
                MessageBox.Show(problem, "Mephisto " + Version, MessageBoxButtons.OK, fatal ? MessageBoxIcon.Error : MessageBoxIcon.Warning);
                if (fatal) return 1;
            }
            bool created;
            using (var mutex = new Mutex(true, "Mephisto.LimbusAutopilot", out created))
            {
                if (!created)
                {
                    if (!tray) MessageBox.Show("Mephisto ya está abierto.", "Mephisto", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
                Application.ThreadException += (s, e) => ShowCrash(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => ShowCrash(e.ExceptionObject as Exception);
                Application.Run(new MainForm(autoRun, tray));
            }
            return 0;
        }

        static void ShowCrash(Exception e)
        {
            try
            {
                Log.Error("CRASH " + e);
                MessageBox.Show("Error inesperado:\n\n" + (e == null ? "?" : e.Message) + "\n\nDetalles en la carpeta logs.", "Mephisto",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }
    }

    // Developer/diagnostic command line: Mephisto.exe --cap, --find, --scan, --click ...
    public static class Cli
    {
        public static int Run(string[] a)
        {
            string cmd = a[0].Substring(2).ToLowerInvariant();
            switch (cmd)
            {
                case "cap":
                    {
                        var img = GameWindow.Capture();
                        if (img == null) { Console.WriteLine("game window not found"); return 2; }
                        string outp = a.Length > 1 ? a[1] : Path.Combine(Paths.Debug, "cap_" + DateTime.Now.ToString("HHmmss") + ".png");
                        img.Save(outp);
                        Console.WriteLine("saved " + outp + " fg=" + GameWindow.IsForeground);
                        return 0;
                    }
                case "find":
                    return Find(a);
                case "scan":
                    return Scan(a);
                case "focus":
                    Console.WriteLine("focus " + GameWindow.Focus());
                    return 0;
                case "click":
                    GameWindow.Focus();
                    Input.Click(int.Parse(a[1]), int.Parse(a[2]));
                    return 0;
                case "post":
                    {
                        // --post key P | --post click x y | --post activate : window messages to the game (no focus needed)
                        IntPtr h = GameWindow.Handle;
                        if (h == IntPtr.Zero) { Console.WriteLine("no game"); return 2; }
                        string what = a[1].ToLowerInvariant();
                        if (what == "activate" || (a.Length > 4 && a[4] == "+act"))
                        {
                            Native.SendMessage(h, Native.WM_ACTIVATEAPP, new IntPtr(1), IntPtr.Zero);
                            Native.SendMessage(h, Native.WM_ACTIVATE, new IntPtr(1), IntPtr.Zero);
                            Native.SendMessage(h, Native.WM_SETFOCUS, IntPtr.Zero, IntPtr.Zero);
                        }
                        if (what == "key")
                        {
                            uint vk = (uint)char.ToUpperInvariant(a[2][0]);
                            if (a[2].Equals("enter", StringComparison.OrdinalIgnoreCase)) vk = 0x0D;
                            if (a[2].Equals("space", StringComparison.OrdinalIgnoreCase)) vk = 0x20;
                            if (a[2].Equals("esc", StringComparison.OrdinalIgnoreCase)) vk = 0x1B;
                            uint scan = Native.MapVirtualKey(vk, 0);
                            Native.PostMessage(h, Native.WM_KEYDOWN, new IntPtr(vk), new IntPtr(1 | (scan << 16)));
                            Thread.Sleep(60);
                            Native.PostMessage(h, Native.WM_KEYUP, new IntPtr(vk), new IntPtr(1 | (scan << 16) | (3 << 30)));
                        }
                        else if (what == "click")
                        {
                            int x = int.Parse(a[2]), y = int.Parse(a[3]);
                            var lp = Native.MakeLParam(x, y);
                            Native.PostMessage(h, Native.WM_MOUSEMOVE, IntPtr.Zero, lp);
                            Thread.Sleep(50);
                            Native.PostMessage(h, Native.WM_LBUTTONDOWN, new IntPtr(1), lp);
                            Thread.Sleep(70);
                            Native.PostMessage(h, Native.WM_LBUTTONUP, IntPtr.Zero, lp);
                        }
                        Console.WriteLine("posted " + string.Join(" ", a, 1, a.Length - 1) + " fg=" + GameWindow.IsForeground);
                        return 0;
                    }
                case "rawclick":
                    // screen coordinates, without focusing the game (for testing Mephisto's own window)
                    Native.SetCursorPos(int.Parse(a[1]), int.Parse(a[2]));
                    System.Threading.Thread.Sleep(80);
                    Input.ClickHere();
                    return 0;
                case "move":
                    GameWindow.Focus();
                    Input.MoveTo(int.Parse(a[1]), int.Parse(a[2]));
                    return 0;
                case "drag":
                    GameWindow.Focus();
                    Input.Drag(int.Parse(a[1]), int.Parse(a[2]), int.Parse(a[3]), int.Parse(a[4]), a.Length > 5 ? int.Parse(a[5]) : 400);
                    return 0;
                case "scroll":
                    GameWindow.Focus();
                    if (a.Length > 3) Input.MoveTo(int.Parse(a[2]), int.Parse(a[3]));
                    Input.Scroll(int.Parse(a[1]));
                    return 0;
                case "key":
                    GameWindow.Focus();
                    Input.Press(a[1], a.Length > 2 ? int.Parse(a[2]) : 1);
                    return 0;
                case "seq":
                    return Seq(a);
                case "identify":
                    {
                        // --identify <img> : which screen the bot thinks it is
                        var bot = new Bot { StopOnMouseMove = false };
                        bot.UseFrame(Img.Load(a[1]));
                        Console.WriteLine(Game.Identify(bot));
                        return 0;
                    }
                case "checkassets":
                    {
                        // --checkassets : are all the templates this build needs next to the exe? (make_release.ps1 runs it on the zip)
                        var missing = Install.Missing();
                        bool fatal;
                        string problem = Install.Problem(out fatal);
                        int expected = Install.Expected().Count;
                        Console.WriteLine("templates expected " + expected + ", missing " + missing.Count + (fatal ? ", NO ASSETS" : ""));
                        for (int i = 0; i < missing.Count && i < 10; i++) Console.WriteLine("  " + missing[i]);
                        if (missing.Count > 10) Console.WriteLine("  ... and " + (missing.Count - 10) + " more");
                        if (problem != null) Console.WriteLine("--- message shown when opened:\n" + problem);
                        return expected > 0 && missing.Count == 0 && !fatal ? 0 : 1;
                    }
                case "test":
                    return Tests.Run(a);
                case "uistyle":
                    {
                        // --uistyle default|dark|check : the game's UI style (lobby â†» â†’ Change UI Style), as runs do it
                        var bot = new Bot { StopOnMouseMove = false };
                        GameWindow.Focus();
                        Thread.Sleep(500);
                        Input.ForgetCursor();
                        if (a[1] != "check") UiStyle.Set(bot, a[1] == "dark");
                        bot.Invalidate();
                        Console.WriteLine("dark=" + UiStyle.IsDark(bot) + " default=" + UiStyle.IsDefault(bot));
                        return 0;
                    }
                case "nav":
                    {
                        // --nav drive|lux|md : navigation only (no modules spent); md opens the Mirror Dungeons screen and backs out
                        var bot = new Bot { StopOnMouseMove = false, FixUiStyle = Flag(new List<string>(a), "--fixstyle") };
                        GameWindow.Focus();
                        Thread.Sleep(500);
                        Input.ForgetCursor();
                        if (a[1] == "lux") Game.GoToLux(bot);
                        else Game.GoToDrive(bot);
                        if (a[1] == "md")
                        {
                            var md = Game.DriveMd(bot);
                            Console.WriteLine("md button " + (md.HasValue ? md.Value.ToString() : "NOT FOUND"));
                            if (md.HasValue && bot.ClickVerify(md.Value.Center, () => bot.Has("Start", Look.Gray(0.88)), 3, 4))
                            {
                                Console.WriteLine("Mirror Dungeons screen open (Enter button found)");
                                bot.Sleep(1000);
                                Game.GoToDrive(bot);
                            }
                            else Console.WriteLine("Mirror Dungeons screen did NOT open");
                        }
                        bot.Invalidate();
                        Console.WriteLine("screen: " + Game.Identify(bot) + (bot.UiStyleSwitched ? " (UI style switched Dark -> Default)" : ""));
                        return 0;
                    }
                case "uishot":
                    {
                        // --uishot <preset> <step> <out.png> [scroll] : renders the window offscreen (no focus change)
                        Application.EnableVisualStyles();
                        if (a[1] == "options" || a[1] == "prompt") { MainForm.SnapshotDialog(a[1], a[2]); Console.WriteLine("saved " + a[2]); return 0; }
                        MainForm.Snapshot(a[1], int.Parse(a[2]), a.Length > 4 ? int.Parse(a[4]) : 0, a[3]);
                        Console.WriteLine("saved " + a[3]);
                        return 0;
                    }
                case "runpreset":
                    {
                        // --runpreset <name> : runs a saved preset from the console (logs to stdout)
                        var p = PresetStore.Load(a[1]);
                        if (p == null) { Console.WriteLine("preset not found"); return 2; }
                        var settings = Settings.Load();
                        settings.StartDelaySeconds = 1;
                        var runner = new Runner();
                        var done = new ManualResetEvent(false);
                        runner.Finished += s => done.Set();
                        runner.Bot.Status += s => { };
                        runner.Start(p, settings);
                        // no hotkeys in the console: resume by itself once the game is back in front for 3 s
                        while (!done.WaitOne(1000))
                        {
                            if (runner.Bot.State != RunState.Paused) continue;
                            int ok = 0;
                            while (ok < 3 && GameWindow.IsForeground && !done.WaitOne(1000)) ok++;
                            if (ok >= 3) { Console.WriteLine("auto-resume"); runner.Bot.Resume(); }
                        }
                        return 0;
                    }
                case "ocr":
                    {
                        // --ocr x y w h [--scale 2] [--img file]
                        var args = new List<string>(a);
                        var img = Source(args);
                        double scale = double.Parse(Opt(args, "--scale", "2"));
                        int bin = int.Parse(Opt(args, "--bin", "0"));
                        bool inv = Flag(args, "--inv");
                        var r = args.Count >= 5 ? new Rect(int.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4])) : Rect.Full;
                        var sw = Stopwatch.StartNew();
                        var lines = Ocr.Read(img, r, scale, inv, bin);
                        Console.WriteLine("ocr " + sw.ElapsedMilliseconds + " ms" + (Ocr.Error != null ? " error: " + Ocr.Error : ""));
                        foreach (var l in lines) Console.WriteLine("  " + l);
                        return 0;
                    }
                case "bench":
                    return Bench(a);
                case "battle":
                    {
                        // --battle <maxSec> <dir> : presses win rate (P, Enter) while in battle, saves frames on change,
                        // and stops on victory/defeat/formation/lux screens. Used to observe new flows safely.
                        int secs = int.Parse(a[1]);
                        string dir = a[2];
                        Directory.CreateDirectory(dir);
                        var bot = new Bot();
                        bot.StopOnMouseMove = false;
                        GameWindow.Focus();
                        var sw = Stopwatch.StartNew();
                        Img last = null;
                        int n = 0;
                        string[] exits = { "victory", "defeat", "TOBATTLE", "Exp", "RetryStage" };
                        while (sw.Elapsed.TotalSeconds < secs)
                        {
                            var img = bot.Snap();
                            var small = img.Resize(192, 108).ToGray();
                            bool changed = last == null;
                            if (!changed)
                            {
                                double diff = 0;
                                for (int i = 0; i < small.D.Length; i++) diff += Math.Abs(small.D[i] - last.D[i]);
                                changed = diff / small.D.Length > 6;
                            }
                            if (changed)
                            {
                                img.Save(Path.Combine(dir, string.Format("{0:000}_{1:0000}s.png", n++, sw.Elapsed.TotalSeconds)));
                                last = small;
                            }
                            string hit = null;
                            foreach (var e in exits) if (bot.Has(e)) { hit = e; break; }
                            if (hit != null)
                            {
                                img.Save(Path.Combine(dir, string.Format("{0:000}_{1:0000}s_{2}.png", n++, sw.Elapsed.TotalSeconds, hit)));
                                Console.WriteLine(string.Format("{0:0}s exit state: {1}", sw.Elapsed.TotalSeconds, hit));
                                return 0;
                            }
                            if (bot.Has("winrate", Look.Gray(0.9)))
                            {
                                Console.WriteLine(string.Format("{0:0}s winrate -> P, Enter", sw.Elapsed.TotalSeconds));
                                bot.Press("p");
                                bot.Sleep(500);
                                bot.Press("enter");
                                bot.Sleep(1000);
                            }
                            Thread.Sleep(250);
                        }
                        Console.WriteLine("timeout");
                        return 0;
                    }
                case "hudtest":
                    {
                        // shows the HUD for a moment and checks that a screen copy does not contain it
                        var hud = new Hud();
                        hud.Location = new System.Drawing.Point(650, 4);
                        hud.SetText("MEPHISTO · prueba", "comprobando que el HUD no sale en las capturas", false, "F8 pausa · F10 detener");
                        hud.Show();
                        Img shot = null;
                        var t = new System.Windows.Forms.Timer { Interval = 1500 };
                        t.Tick += (s, e) =>
                        {
                            t.Stop();
                            shot = GameWindow.CaptureScreenArea(new System.Drawing.Rectangle(600, 0, 720, 80));
                            hud.Close();
                            Application.ExitThread();
                        };
                        t.Start();
                        Application.Run();
                        Console.WriteLine("excluded flag: " + hud.ExcludedFromCapture);
                        if (shot != null)
                        {
                            string f = Path.Combine(Paths.Debug, "hudtest.png");
                            shot.Save(f);
                            Console.WriteLine("saved " + f);
                        }
                        return 0;
                    }
                case "makeicon":
                    IconMaker.Write(a.Length > 1 ? a[1] : Path.Combine(Paths.App, "assets", "icon.ico"));
                    Console.WriteLine("icon written");
                    return 0;
                case "montage":
                    {
                        // --montage <dir> <out.png> [cols=6] [from=0] [count=36] : thumbnails (320x180) with file names
                        string dir = a[1], outp = a[2];
                        int cols = a.Length > 3 ? int.Parse(a[3]) : 6;
                        int from = a.Length > 4 ? int.Parse(a[4]) : 0;
                        int count = a.Length > 5 ? int.Parse(a[5]) : 36;
                        var files = new List<string>(Directory.GetFiles(dir, "*.png"));
                        files.Sort(StringComparer.Ordinal);
                        files = files.GetRange(Math.Min(from, files.Count), Math.Max(0, Math.Min(count, files.Count - from)));
                        int tw = 320, th = 180, rows = (files.Count + cols - 1) / cols;
                        using (var bmp = new System.Drawing.Bitmap(cols * tw, Math.Max(1, rows) * (th + 16)))
                        using (var g = System.Drawing.Graphics.FromImage(bmp))
                        using (var font = new System.Drawing.Font("Consolas", 9))
                        {
                            g.Clear(System.Drawing.Color.Black);
                            for (int i = 0; i < files.Count; i++)
                            {
                                using (var im = new System.Drawing.Bitmap(files[i]))
                                    g.DrawImage(im, (i % cols) * tw, (i / cols) * (th + 16), tw, th);
                                g.DrawString(Path.GetFileName(files[i]), font, System.Drawing.Brushes.Yellow, (i % cols) * tw + 2, (i / cols) * (th + 16) + th);
                            }
                            bmp.Save(outp, System.Drawing.Imaging.ImageFormat.Png);
                        }
                        Console.WriteLine("saved " + outp + " (" + files.Count + " frames)");
                        return 0;
                    }
                case "watch":
                    {
                        // --watch <seconds> <intervalMs> <dir> : saves a frame whenever the screen changes
                        int secs = int.Parse(a[1]), iv = int.Parse(a[2]);
                        string dir = a[3];
                        Directory.CreateDirectory(dir);
                        var sw = Stopwatch.StartNew();
                        Img last = null;
                        int n = 0;
                        while (sw.Elapsed.TotalSeconds < secs)
                        {
                            var img = GameWindow.Capture();
                            if (img != null)
                            {
                                var small = img.Resize(192, 108).ToGray();
                                bool changed = last == null;
                                if (!changed)
                                {
                                    double diff = 0;
                                    for (int i = 0; i < small.D.Length; i++) diff += Math.Abs(small.D[i] - last.D[i]);
                                    changed = diff / small.D.Length > 6;
                                }
                                if (changed)
                                {
                                    string f = Path.Combine(dir, string.Format("{0:000}_{1:0000}s.png", n++, sw.Elapsed.TotalSeconds));
                                    img.Save(f);
                                    Console.WriteLine("saved " + f);
                                    last = small;
                                }
                            }
                            Thread.Sleep(iv);
                        }
                        return 0;
                    }
                case "crop":
                    {
                        // --crop in.png x y w h out.png  (make a template from a capture)
                        var img = Img.Load(a[1]);
                        img.Crop(new Rect(int.Parse(a[2]), int.Parse(a[3]), int.Parse(a[4]), int.Parse(a[5]))).Save(a[6]);
                        Console.WriteLine("saved " + a[6]);
                        return 0;
                    }
                default:
                    Console.WriteLine("unknown command " + cmd);
                    return 1;
            }
        }

        static Img Source(List<string> args)
        {
            int i = args.IndexOf("--img");
            if (i >= 0) { var img = Img.Load(args[i + 1]); args.RemoveRange(i, 2); return img; }
            return GameWindow.Capture();
        }

        static string Opt(List<string> args, string name, string def)
        {
            int i = args.IndexOf(name);
            if (i < 0) return def;
            string v = args[i + 1];
            args.RemoveRange(i, 2);
            return v;
        }

        static bool Flag(List<string> args, string name)
        {
            int i = args.IndexOf(name);
            if (i < 0) return false;
            args.RemoveAt(i);
            return true;
        }

        // --find <template> [regionKey | x y w h] [--rgb] [--method sqdiff] [--conf 0.8] [--img file] [--comp 1]
        static int Find(string[] a)
        {
            var args = new List<string>(a);
            var img = Source(args);
            bool rgb = Flag(args, "--rgb");
            string meth = Opt(args, "--method", "ccoeff");
            double conf = double.Parse(Opt(args, "--conf", "0.8"));
            double comp = double.Parse(Opt(args, "--comp", "1"));
            string name = args[1];
            Rect region = Rect.Full;
            if (args.Count >= 6) region = new Rect(int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]), int.Parse(args[5]));
            else if (args.Count >= 3) region = Assets.Region(args[2]);
            else if (Assets.Reg.ContainsKey(name)) region = Assets.Region(name);
            Method m = meth == "sqdiff" ? Method.SqDiffNormed : meth == "ccorr" ? Method.CCorrNormed : Method.CCoeffNormed;
            var sw = Stopwatch.StartNew();
            var crop = img.Crop(region);
            var tpl = Assets.Variant(Assets.BaseName(name), comp, 0, 0, 0, !rgb);
            Pt where;
            double best = Matcher.BestScore(rgb ? crop : crop.ToGray(), tpl, m, out where);
            var all = Matcher.FindAll(rgb ? crop : crop.ToGray(), tpl, m, conf, 8, region.X, region.Y, 20);
            Console.WriteLine(name + " in " + region + ": best " + best.ToString("0.000") + " at (" + (where.X + region.X) + "," + (where.Y + region.Y) + ")  " + sw.ElapsedMilliseconds + " ms");
            foreach (var b in all) Console.WriteLine("  " + b);
            return 0;
        }

        // Prints which known screen markers are visible (best score of each template inside its region).
        static int Scan(string[] a)
        {
            var args = new List<string>(a);
            var img = Source(args);
            var gray = img.ToGray();
            double min = double.Parse(Opt(args, "--min", "0.85"));
            var sw = Stopwatch.StartNew();
            foreach (var kv in Assets.Reg)
            {
                string name = Assets.BaseName(kv.Key);
                if (kv.Key.EndsWith("!") || !Assets.Has(name)) continue;
                var tpl = Assets.Variant(name, 1, 0, 0, 0, true);
                var crop = gray.Crop(kv.Value);
                if (tpl.W > crop.W || tpl.H > crop.H) continue;
                Pt w;
                double s = Matcher.BestScore(crop, tpl, Method.CCoeffNormed, out w);
                if (s >= min) Console.WriteLine(kv.Key.PadRight(18) + s.ToString("0.000") + "  at (" + (w.X + kv.Value.X) + "," + (w.Y + kv.Value.Y) + ")");
            }
            Console.WriteLine("scan " + sw.ElapsedMilliseconds + " ms");
            return 0;
        }

        // --seq "click 100 200; wait 500; key esc; cap out.png"  (quick scripted exploration)
        static int Seq(string[] a)
        {
            GameWindow.Focus();
            foreach (var raw in string.Join(" ", a, 1, a.Length - 1).Split(';'))
            {
                var p = raw.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 0) continue;
                switch (p[0])
                {
                    case "click": Input.Click(int.Parse(p[1]), int.Parse(p[2])); break;
                    case "move": Input.MoveTo(int.Parse(p[1]), int.Parse(p[2])); break;
                    case "key": Input.Press(p[1], p.Length > 2 ? int.Parse(p[2]) : 1); break;
                    case "wait": Thread.Sleep(int.Parse(p[1])); break;
                    case "drag": Input.Drag(int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]), int.Parse(p[4]), p.Length > 5 ? int.Parse(p[5]) : 400); break;
                    case "scroll": Input.Scroll(int.Parse(p[1])); break;
                    case "cap":
                        {
                            var img = GameWindow.Capture();
                            img.Save(p[1]);
                            Console.WriteLine("saved " + p[1]);
                            break;
                        }
                    default: Console.WriteLine("? " + p[0]); break;
                }
            }
            return 0;
        }

        static int Bench(string[] a)
        {
            var args = new List<string>(a);
            var img = Source(args);
            var gray = img.ToGray();
            string[] names = { "winrate", "TOBATTLE", "Drive", "PackChoice", "EGObin", "encounterreward" };
            foreach (var n in names)
            {
                var r = Assets.Region(n);
                var tpl = Assets.Variant(n, 1, 0, 0, 0, true);
                var sw = Stopwatch.StartNew();
                Pt w;
                double s = Matcher.BestScore(gray.Crop(r), tpl, Method.CCoeffNormed, out w);
                Console.WriteLine(n.PadRight(16) + " region " + r + " tpl " + tpl.W + "x" + tpl.H + " -> " + s.ToString("0.000") + " in " + sw.ElapsedMilliseconds + " ms");
            }
            {
                var sw = Stopwatch.StartNew();
                var tpl = Assets.Variant("Drive", 1, 0, 0, 0, true);
                var all = Matcher.FindAll(gray, tpl, Method.CCoeffNormed, 0.8, 8, 0, 0, 10);
                Console.WriteLine("full-screen Drive search: " + all.Count + " hits in " + sw.ElapsedMilliseconds + " ms");
                foreach (var b in all) Console.WriteLine("  " + b);
            }
            foreach (bool pw in new[] { true, false })
            {
                GameWindow.UsePrintWindow = pw;
                GameWindow.Capture();
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < 10; i++) GameWindow.Capture();
                Console.WriteLine("capture " + (pw ? "PrintWindow" : "screen") + " avg " + (sw.ElapsedMilliseconds / 10) + " ms (fg=" + GameWindow.IsForeground + ")");
            }
            return 0;
        }
    }
}
