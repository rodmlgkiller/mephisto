using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Mephisto
{
    // "E.G.O Gift Search": with "Activate Gift Search" ON, after the starting gifts the game lets you buy up to 3 gifts
    // with Starlight (tabs per keyword + Keywordless). Names come from OCR of the "Selected E.G.O Gift" panel; an icon
    // found once is saved (assets\custom\search\<tab>\search_<name>.png) and found directly the next time.
    public static class GiftSearch
    {
        static readonly Rect TitleArea = new Rect(150, 30, 450, 90);
        static readonly Rect Grid = new Rect(130, 345, 1040, 590);
        static readonly Rect Panel = new Rect(1385, 315, 410, 480);
        static readonly Pt SelectButton = new Pt(1650, 862), RefuseButton = new Pt(1383, 862);
        public static readonly string[] Tabs = { "Burn", "Bleed", "Tremor", "Rupture", "Sinking", "Poise", "Charge", "Slash", "Pierce", "Blunt", "Keywordless" };
        const int Keywordless = 10;

        static Pt TabPos(int i) { return new Pt(170 + 93 * i, 284); }

        public static bool Visible(Bot bot) { return bot.Has("gift_search_title", TitleArea, Look.Gray(0.85)); }

        public static string TemplateName(string gift) { return "search_" + Text.Norm(gift); }

        // Tab of a gift whose icon is already known (folder name of its template), -1 otherwise.
        static int KnownTab(string gift)
        {
            string name = TemplateName(gift);
            if (!Assets.Has(name)) return -1;
            string dir = Path.GetFileName(Path.GetDirectoryName(Assets.PathOf(name)));
            return Array.FindIndex(Tabs, t => t.Equals(dir, StringComparison.OrdinalIgnoreCase));
        }

        // Buys the wanted gifts (max 3) or refuses the search. Returns the gifts obtained.
        public static List<string> Run(Bot bot, IList<string> wanted, string keyword)
        {
            var missing = wanted.Select(w => w.Trim()).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
            var got = new List<string>();
            bot.Report("Búsqueda de regalos E.G.O");
            bot.Sleep(600);
            // 1) icons already known: straight to their tab
            foreach (var gift in missing.ToList())
            {
                int tab = KnownTab(gift);
                if (tab < 0) continue;
                OpenTab(bot, tab);
                if (FindAndSelect(bot, gift)) { missing.Remove(gift); got.Add(gift); }
            }
            // 2) unknown icons: try the icons of Keywordless and the run's keyword (then the others) reading each name
            if (missing.Count > 0)
            {
                var order = new List<int> { Keywordless };
                int k = Array.FindIndex(Tabs, t => t.Equals(keyword ?? "", StringComparison.OrdinalIgnoreCase));
                if (k >= 0 && k != Keywordless) order.Add(k);
                for (int i = 0; i < Keywordless; i++) if (!order.Contains(i)) order.Add(i);
                foreach (int tab in order)
                {
                    if (missing.Count == 0) break;
                    OpenTab(bot, tab);
                    ScanTab(bot, tab, missing, got);
                }
            }
            foreach (var m in missing) Log.Warn("  búsqueda: no encuentro \"" + m + "\"");
            if (got.Count == 0) { Refuse(bot); return got; }
            Buy(bot, got);
            return got;
        }

        static void OpenTab(Bot bot, int tab)
        {
            bot.Click(TabPos(tab));
            bot.Sleep(700);
            bot.Invalidate();
        }

        // Known icon on this tab (scrolling down if needed): select it and check its name in the panel.
        static bool FindAndSelect(Bot bot, string gift)
        {
            for (int page = 0; page < 6; page++)
            {
                var b = bot.Find(TemplateName(gift), Grid, Look.Color(0.9));
                if (b.HasValue)
                {
                    var before = PanelLines(bot);
                    if (before.Any(l => Text.Similarity(l, gift) >= 0.85)) return true; // already selected
                    bot.Click(b.Value.Center);
                    bot.Sleep(400);
                    bot.Invalidate();
                    if (PanelLines(bot).Any(l => Text.Similarity(l, gift) >= 0.85))
                    {
                        Log.Info("  búsqueda: " + gift);
                        return true;
                    }
                    Log.Warn("  búsqueda: el icono de \"" + gift + "\" no la selecciona (¿ya la tienes?)");
                    return false;
                }
                if (!ScrollGrid(bot)) break;
            }
            return false;
        }

        // Clicks each icon of the open tab once; keeps the wanted ones (learning their icon), unselects the rest.
        static void ScanTab(Bot bot, int tab, List<string> missing, List<string> got)
        {
            bot.Report("Búsqueda: mirando " + Tabs[tab]);
            var tried = new List<Img>();
            for (int page = 0; page < 8 && missing.Count > 0; page++)
            {
                foreach (var p in IconCells(bot))
                {
                    if (missing.Count == 0) return;
                    var sig = bot.Frame.Crop(new Rect(p.X - 24, p.Y - 24, 48, 48)).ToGray().Resize(12, 12);
                    if (tried.Any(t => Similar(t, sig))) continue;
                    tried.Add(sig);
                    var before = PanelLines(bot);
                    bot.Click(p);
                    bot.Sleep(350);
                    bot.Invalidate();
                    var added = PanelLines(bot).Where(l => !before.Any(o => Text.Similarity(o, l) >= 0.9)).ToList();
                    if (added.Count == 0) continue; // owned, locked or an empty cell
                    string hit = missing.FirstOrDefault(w => added.Any(l => Text.Similarity(l, w) >= 0.85));
                    if (hit != null)
                    {
                        Learn(bot, hit, tab, p);
                        missing.Remove(hit);
                        got.Add(hit);
                        Log.Info("  búsqueda: " + hit + " (" + Tabs[tab] + ")");
                    }
                    else
                    {
                        bot.Click(p); // not wanted: unselect it
                        bot.Sleep(300);
                        bot.Invalidate();
                    }
                }
                if (!ScrollGrid(bot)) break;
            }
        }

        // Icon centres on the grid: rows from the frames' bottom edge, the 8 fixed columns, cells with a tier mark.
        internal static List<Pt> IconCells(Bot bot)
        {
            var frames = bot.FindAll("search_frame", Grid, Look.Gray(0.75), 60);
            var rows = new List<int>();
            // rows are ~118 px apart; the strip also half-matches a bit lower inside the frame: keep the best per row
            foreach (var f in frames.OrderByDescending(f => f.Score))
                if (!rows.Any(r => Math.Abs(r - f.Y) <= 60)) rows.Add(f.Y);
            var cells = new List<Pt>();
            foreach (int r in rows)
                for (int c = 0; c < 8; c++)
                {
                    var p = new Pt(197 + 125 * c, r - 33);
                    if (p.Y - 50 < Grid.Y || p.Y + 50 > Grid.Y + Grid.H) continue;
                    if (TierMark(bot.Frame, p)) cells.Add(p);
                }
            return cells;
        }

        // The orange tier bars at the top left of every gift icon.
        static bool TierMark(Img img, Pt center)
        {
            int n = 0;
            for (int y = center.Y - 50; y < center.Y - 18; y++)
                for (int x = center.X - 48; x < center.X - 18; x++)
                {
                    if (x < 0 || y < 0 || x >= img.W || y >= img.H) continue;
                    int i = (y * img.W + x) * 3;
                    int b = img.D[i], g = img.D[i + 1], r = img.D[i + 2];
                    if (r > 200 && g > 110 && g < 200 && b < 90) n++;
                }
            return n >= 25;
        }

        static bool Similar(Img a, Img b)
        {
            double d = 0;
            for (int i = 0; i < a.D.Length && i < b.D.Length; i++) d += Math.Abs(a.D[i] - b.D[i]);
            return d / a.D.Length < 6;
        }

        static List<string> PanelLines(Bot bot)
        {
            return bot.Read(Panel, 1.6).Select(l => l.Text).Where(t => Text.Norm(t).Length >= 4).ToList();
        }

        // Scrolls the grid one step; false when it no longer moves (end of the list).
        static bool ScrollGrid(Bot bot)
        {
            var before = bot.Gray.Crop(Grid).Resize(104, 59);
            bot.MoveTo(650, 640);
            bot.Scroll(-4);
            bot.Sleep(700);
            bot.Invalidate();
            var after = bot.Gray.Crop(Grid).Resize(104, 59);
            double d = 0;
            for (int i = 0; i < before.D.Length; i++) d += Math.Abs(before.D[i] - after.D[i]);
            return d / before.D.Length > 3;
        }

        static void Learn(Bot bot, string gift, int tab, Pt p)
        {
            try
            {
                string dir = Path.Combine(Paths.App, "assets", "custom", "search", Tabs[tab]);
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, TemplateName(gift) + ".png");
                bot.Frame.Crop(new Rect(p.X - 30, p.Y - 30, 60, 60)).Save(file);
                Assets.Add(TemplateName(gift), file);
            }
            catch (Exception e) { Log.Warn("  no pude guardar el icono de \"" + gift + "\": " + e.Message); }
        }

        // "Select N/3" → "Consume N Starlight to search and obtain these E.G.O Gifts?" → ✓ Confirm → "E.G.O Gift GET!"
        static void Buy(Bot bot, List<string> got)
        {
            bot.Click(SelectButton);
            if (!bot.WaitFor("ConfirmInvert", 4))
            {
                bot.DebugShot("gift_search_select");
                Log.Warn("  búsqueda: el juego no pidió confirmación (¿Starlight insuficiente?): la rechazo");
                Refuse(bot);
                return;
            }
            string text = bot.ReadText(new Rect(560, 440, 800, 160), 1.5).ToLowerInvariant();
            if (text.Contains("lunacy"))
            {
                bot.DebugShot("gift_search_lunacy");
                bot.Click(778, 744); // Cancel
                bot.Sleep(500);
                Refuse(bot);
                return;
            }
            bot.ClickStable("ConfirmInvert");
            Game.WaitConnecting(bot, 20);
            Log.Info("  búsqueda de regalos: " + string.Join(", ", got) + " (pagado con Starlight)");
            bot.WaitWhile(() => Visible(bot) || bot.Has("Confirm"), 10, () => { if (bot.Has("Confirm")) bot.Press("space"); }, 0.6);
        }

        static void Refuse(Bot bot)
        {
            Log.Info("  búsqueda de regalos: rechazada");
            bot.Click(RefuseButton);
            bot.Sleep(800);
            if (bot.Has("ConfirmInvert")) bot.ClickStable("ConfirmInvert");
            bot.WaitWhile(() => Visible(bot) || bot.Has("Confirm"), 8, () => { if (bot.Has("Confirm")) bot.Press("space"); }, 0.6);
        }
    }
}
