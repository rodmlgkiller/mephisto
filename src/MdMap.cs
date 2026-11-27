using System;
using System.Collections.Generic;
using System.Linq;

namespace Mephisto
{
    // Mirror Dungeon map movement (port of Charge-Grinder's move.py).
    public sealed class MdMap
    {
        readonly Bot bot;
        readonly MdRun run;
        int keyErrors;
        static readonly Random rng = new Random();

        // average seconds each node costs (events are free)
        static readonly Dictionary<string, int> Cost = new Dictionary<string, int>
        {
            { "Event", 0 }, { "Normal", 52 }, { "Miniboss", 67 }, { "Risky", 87 }, { "Focused", 77 }
        };
        static readonly double[] VList = { 0.8, 0.9, 1 };
        static readonly double[] DList = { 0, -0.1, -0.19 };
        static readonly string[] Keys = { "w", "d", "s" };

        public MdMap(Bot bot, MdRun run)
        {
            this.bot = bot;
            this.run = run;
        }

        // ---- node classification on a cropped region ----
        bool LocHas(Img img, string tpl, double conf, double vcomp, double distort, double comp = 1)
        {
            var region = new Rect(0, 0, img.W, img.H);
            var o = new Look { Conf = conf, VComp = vcomp, Distort = distort, Comp = comp };
            return bot.FindAll(tpl, region, o, 1, img).Count > 0;
        }

        bool IsBoss(Rect region)
        {
            var crop = bot.Frame.Crop(region);
            var red = crop.InRange(new[] { 0, 0, 180 }, new[] { 50, 50, 255 });
            for (int i = 0; i < 2; i++)
                if (bot.FindAll("boss" + i, new Rect(0, 0, red.W, red.H), Look.Gray(0.6), 1, red).Count > 0) return true;
            return false;
        }

        bool IsRisky(Img img, double v, double d)
        {
            if (LocHas(img, "risk0", 0.8, v, d)) return true;
            for (int j = 0; j < 2; j++) if (LocHas(img, "risk1", 0.8, v, d, 1 - 0.14 * j)) return true;
            for (int j = 0; j < 2; j++) if (LocHas(img, "risk2", 0.8, 0, 0, 1 - 0.14 * j)) return true;
            return false;
        }

        bool IsFocused(Img img, double v, double d)
        {
            for (int j = 0; j < 2; j++) if (LocHas(img, "focus" + j, 0.85, v, d)) return true;
            for (int j = 0; j < 2; j++) if (LocHas(img, "focus" + (j + 2), 0.85, 0, 0)) return true;
            return false;
        }

        bool IsEvent(Img img, double v, double d)
        {
            for (int j = 0; j < 2; j++) if (LocHas(img, "event" + j, 0.85, v, d)) return true;
            return LocHas(img, "event2", 0.9, 0, 0);
        }

        string NodeAt(Rect region, double v, double d)
        {
            var img = bot.Frame.Crop(region);
            if (bot.Has("coin", region, Look.Color(0.9)))
            {
                if (bot.Has("gift", region, Look.Color(0.9)))
                {
                    if (IsRisky(img, v, d)) return "Risky";
                    if (IsFocused(img, v, d)) return "Focused";
                    return "Miniboss";
                }
                return "Normal";
            }
            if (IsEvent(img, v, d)) return "Event";
            return null;
        }

        string NodeName(Rect region, double v)
        {
            if (IsBoss(region)) return "Boss";
            var n = NodeAt(region, v, 0);
            if (n != null) return n;
            var img = bot.Frame.Crop(region);
            if (LocHas(img, "shop0", 0.8, v, 0) || LocHas(img, "shop1", 0.8, 0, 0)) return "Shop";
            return "Unknown";
        }

        // ---- view alignment ----
        void Position(int shift)
        {
            int x = rng.Next(1500, 1701), y = rng.Next(300, 501);
            bot.Drag(x, y, x - 295, y + 100 + shift * 320, 410);
            bot.Sleep(250);
        }

        Dictionary<int, Rect> Directions(bool aligned)
        {
            var res = new Dictionary<int, Rect>();
            string[] names = { "_up", "_forward", "_down" };
            var reg = Assets.Region(aligned ? "directions" : "directions_init");
            int rx = aligned ? 634 : 914, ry = aligned ? 80 : 0;
            for (int i = 0; i < 3; i++)
                if (bot.Has(names[i], reg, Look.Gray(0.85))) res[i] = new Rect(rx, ry + i * 310, 282, 275);
            return res;
        }

        // Diagonal links between the three columns: ((col, row), (col+1, row'))
        List<int[]> Connections(Rect region)
        {
            var img = bot.Gray.Crop(region);
            int h = img.H, w = img.W;
            int ch = (int)(0.216 * h), cw = (int)(0.492 * w);
            var parts = new[]
            {
                img.Crop(new Rect(0, 0, cw, ch)), img.Crop(new Rect(w - cw, 0, cw, ch)),
                img.Crop(new Rect(0, h - ch, cw, ch)), img.Crop(new Rect(w - cw, h - ch, cw, ch))
            };
            var links = new List<int[]>();
            string[] dirs = { "up", "down" };
            for (int i = 0; i < 4; i++)
            {
                double best = -1; int bj = 0;
                for (int j = 0; j < 2; j++)
                {
                    var tpl = Assets.Variant(dirs[j], 1, 0, 0, 0, true);
                    Pt where;
                    double s = Matcher.BestScore(parts[i], tpl, Method.CCoeffNormed, out where);
                    if (s > best) { best = s; bj = j; }
                }
                if (best >= 0.87)
                    links.Add(new[] { i % 2, (i / 2) + 1 - bj, i % 2 + 1, (i / 2) + bj });
            }
            return links;
        }

        static int CheckConnections(List<int[]> links)
        {
            var levels = links.SelectMany(l => new[] { l[1], l[3] }).ToList();
            bool zero = levels.Contains(0), two = levels.Contains(2);
            if ((zero && two) || (!zero && !two)) return 0;
            return zero ? 1 : -1;
        }

        // Cheapest path through the visible 3x3 grid; returns the row (0..2) of the first step or -1.
        static int NextStep(string[,] nodes, int depthCount, List<int[]> extra, out string name)
        {
            name = null;
            var adj = new Dictionary<int, List<int>>();
            Func<int, int, int> key = (d, r) => d * 3 + r;
            for (int d = 0; d < depthCount; d++)
                for (int r = 0; r < 3; r++)
                    if (nodes[d, r] != null) adj[key(d, r)] = new List<int>();
            for (int d = 0; d < depthCount - 1; d++)
                for (int r = 0; r < 3; r++)
                    if (nodes[d, r] != null && nodes[d + 1, r] != null) adj[key(d, r)].Add(key(d + 1, r));
            foreach (var l in extra)
            {
                int a = l[0], b = l[1], c = l[2], e = l[3];
                if (a < 0 || a >= depthCount || c < 0 || c >= depthCount || b < 0 || b > 2 || e < 0 || e > 2) continue;
                if (nodes[a, b] == null || nodes[c, e] == null) continue;
                if (a + 1 == c) adj[key(a, b)].Add(key(c, e));
                else if (c + 1 == a) adj[key(c, e)].Add(key(a, b));
            }
            Func<int, int, double> dfs = null;
            dfs = (d, r) =>
            {
                int baseCost;
                if (!Cost.TryGetValue(nodes[d, r], out baseCost)) baseCost = 60;
                if (d == depthCount - 1) return baseCost;
                double best = double.PositiveInfinity;
                List<int> next;
                if (adj.TryGetValue(key(d, r), out next))
                    foreach (int n in next)
                    {
                        if (n / 3 != d + 1) continue;
                        double sub = dfs(n / 3, n % 3);
                        if (sub < double.PositiveInfinity) best = Math.Min(best, baseCost + sub);
                    }
                return best;
            };
            int bestRow = -1; double bestCost = double.PositiveInfinity;
            for (int r = 0; r < 3; r++)
            {
                if (nodes[0, r] == null) continue;
                double c = dfs(0, r);
                if (c < bestCost) { bestCost = c; bestRow = r; }
            }
            if (bestRow >= 0) name = nodes[0, bestRow];
            return bestRow;
        }

        // ---- entering nodes ----
        public bool Enter(double waitSec)
        {
            bool seen = waitSec > 0 ? bot.WaitFor("enter", waitSec) : bot.Has("enter");
            if (seen)
            {
                bot.Press("space");
                Game.WaitConnecting(bot, 30);
                return true;
            }
            return false;
        }

        bool InputWithFallback(string key, Action mouse)
        {
            if (keyErrors < 3)
            {
                bot.Press(key);
                if (Enter(1.2)) return true;
                keyErrors++;
            }
            mouse();
            return Enter(1.2);
        }

        bool Fallback()
        {
            foreach (var k in new[] { "d", "space" })
            {
                bot.Press(k);
                if (Enter(1.2)) return true;
            }
            var dante = bot.Find("Danteh", Rect.Full, Look.Color(0.9));
            if (!dante.HasValue) return false;
            var c = dante.Value.Center;
            bot.Click(c);
            if (Enter(1.2)) return true;
            for (int i = 0; i < 3; i++)
            {
                int x = c.X + 336, y = c.Y - 241 + i * 275;
                if (x >= 57 && x <= 1809 && y >= 110 && y <= 934)
                {
                    bot.Click(x, y);
                    if (Enter(1.2)) return true;
                }
            }
            return false;
        }

        // One movement on the map. Returns true when something was done.
        public bool Move()
        {
            if (Enter(0)) return true;
            bool isMove = bot.Has("Move");
            if (isMove && run.MoveAnimation)
            {
                bot.WaitWhile(() => bot.Has("Move"), 20, null, 0.1);
                run.MoveAnimation = false;
                isMove = bot.WaitFor("Move", 2);
                bot.Sleep(500);
            }
            if (!isMove || bot.Has("Confirm")) return false;
            if (run.Hard)
            {
                bot.Sleep(1200); // node reveal animation
                if (bot.Has("suicide")) return false;
            }
            else bot.Sleep(200);

            // "Exploring Floor N" header (keeps the floor right after resuming a run)
            foreach (var l in bot.Read(new Rect(40, 115, 520, 110), 1.5))
            {
                int k = l.Text.ToLowerInvariant().IndexOf("floor");
                if (k < 0) continue;
                int f = Text.ParseNumber(l.Text.Substring(k + 5));
                if (f >= 1 && f <= 15) run.Floor = f;
            }
            bot.Report("Piso " + run.Floor + ": eligiendo camino");
            // run fail detection: count dead sinners (red zero HP)
            run.Dead = bot.FindAll("0", Assets.Region("alldead"), new Look { Conf = 0.9, Rgb = true, Nms = 40 }).Count;
            if (run.Dead >= 12)
            {
                Log.Warn("  todos los sinners han caído: abandono la partida");
                bot.Press("esc");
                bot.Sleep(500);
                run.Forfeit();
                return false;
            }
            if (bot.Has("victory") || !bot.Has("Move")) return false;

            if (!bot.Has("Danteh", Look.Color(0.9)))
            {
                // the bus is out of view
                bot.Press("d");
                bot.Press("a");
                bot.WaitUntil(() => bot.Has("Danteh", Look.Color(0.9)), 2, () => bot.Press("a"), 0.3);
                if (!bot.Has("Danteh", Look.Color(0.9)))
                {
                    bot.Press("space");
                    return Enter(1.2);
                }
            }

            var regions = Directions(false);
            int adjust = 0;
            if (regions.Count == 0)
            {
                if (InputWithFallback("space", () => bot.Click(705, 411)) || Fallback()) { Log.Info("  nodo desconocido"); return true; }
                return false;
            }
            if (regions.Count == 1)
            {
                var kv = regions.First();
                string name = NodeName(kv.Value, VList[kv.Key]);
                if (InputWithFallback(Keys[kv.Key], () => bot.Click(kv.Value.Center))) { Log.Info("  → " + name); return true; }
                return false;
            }
            if (regions.ContainsKey(0) && regions.ContainsKey(2)) Position(0);
            else
            {
                adjust = CheckConnections(Connections(new Rect(1140, 230, 610, 370)));
                Position(adjust);
            }

            bot.Invalidate();
            regions = Directions(true);
            if (adjust != 0)
            {
                var keys = regions.Keys.Select(i => i + adjust).Where(i => i >= 0 && i <= 2).ToList();
                regions = keys.ToDictionary(k => k, k => new Rect(634, 80 + k * 310, 282, 275));
            }
            var links = Connections(new Rect(850, 340, 610, 370));
            var nodes = new string[3, 3];
            int depthCount = 3;
            for (int depth = 0; depth < 3; depth++)
            {
                var search = depth == 0 ? regions : Enumerable.Range(0, 3).ToDictionary(i => i, i => new Rect(634 + 380 * depth, 80 + i * 310, 282, 275));
                bool any = false;
                foreach (var kv in search)
                {
                    var n = NodeAt(kv.Value, VList[kv.Key], DList[depth]);
                    if (n != null) { nodes[depth, kv.Key] = n; any = true; }
                }
                if (!any) { depthCount = Math.Max(1, depth); break; }
            }
            bool first = nodes[0, 0] != null || nodes[0, 1] != null || nodes[0, 2] != null;
            if (first)
            {
                string name;
                int row = NextStep(nodes, depthCount, links, out name);
                if (row >= 0 && regions.ContainsKey(row))
                {
                    int k = row - adjust;
                    var r = regions[row];
                    if (InputWithFallback(k >= 0 && k <= 2 ? Keys[k] : "d", () => bot.Click(r.Center))) { Log.Info("  → " + name); return true; }
                }
            }
            else if (Fallback()) { Log.Info("  nodo desconocido"); return true; }
            return false;
        }
    }
}
