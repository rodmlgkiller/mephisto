using System;
using System.Collections.Generic;
using System.IO;

namespace Mephisto
{
    // Template images (assets\ui\**.png, addressed by file name like Charge-Grinder's PTH) and named regions (REG).
    public static class Assets
    {
        static Dictionary<string, string> paths;
        static readonly Dictionary<string, Img> cache = new Dictionary<string, Img>();
        static readonly object gate = new object();

        public static string Root { get { return Path.Combine(Paths.App, "assets", "ui"); } }

        static void Index()
        {
            if (paths != null) return;
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(Root))
            {
                foreach (var f in Directory.GetFiles(Root, "*.png", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileNameWithoutExtension(f);
                    if (!d.ContainsKey(name)) d[name] = f;
                }
            }
            // user overrides (assets\custom\*.png) replace the bundled templates with the same name
            string custom = Path.Combine(Paths.App, "assets", "custom");
            if (Directory.Exists(custom))
                foreach (var f in Directory.GetFiles(custom, "*.png", SearchOption.AllDirectories))
                    d[Path.GetFileNameWithoutExtension(f)] = f;
            paths = d;
        }

        public static bool Has(string name)
        {
            lock (gate) { Index(); return paths.ContainsKey(BaseName(name)); }
        }

        public static IEnumerable<string> Names { get { lock (gate) { Index(); return new List<string>(paths.Keys); } } }

        // Registers a template learned at run time (e.g. a gift icon of the E.G.O Gift Search).
        public static void Add(string name, string file)
        {
            lock (gate)
            {
                Index();
                paths[name] = file;
                var stale = new List<string>();
                foreach (var k in cache.Keys) if (k == name || k.StartsWith(name + "|")) stale.Add(k);
                foreach (var k in stale) cache.Remove(k);
            }
        }

        public static string PathOf(string name)
        {
            lock (gate)
            {
                Index();
                string p;
                if (!paths.TryGetValue(BaseName(name), out p))
                    throw new InvalidOperationException("Falta la imagen «" + BaseName(name) + "» en la carpeta «assets» de Mephisto: descomprime otra vez el ZIP entero");
                return p;
            }
        }

        // "Confirm.0" uses the image "Confirm" (the suffix only selects another region), as in Charge-Grinder.
        public static string BaseName(string key)
        {
            int dot = key.IndexOf('.');
            return dot > 0 ? key.Substring(0, dot) : key;
        }

        public static Img Get(string name)
        {
            lock (gate)
            {
                Img img;
                if (cache.TryGetValue(name, out img)) return img;
                img = Img.Load(PathOf(name));
                cache[name] = img;
                return img;
            }
        }

        // Template variant: scale / vertical squash / horizontal stretch / perspective, then gray if asked.
        public static Img Variant(string name, double comp, double vcomp, double hcomp, double distort, bool gray)
        {
            string key = name + "|" + comp + "|" + vcomp + "|" + hcomp + "|" + distort + "|" + gray;
            lock (gate)
            {
                Img img;
                if (cache.TryGetValue(key, out img)) return img;
                img = Get(name);
                if (comp != 1) img = img.Resize((int)(img.W * comp), (int)(img.H * comp));
                if (vcomp > 0 && vcomp != 1) img = img.Resize(img.W, (int)(img.H * vcomp));
                if (hcomp > 0 && hcomp != 1) img = img.Resize((int)(img.W * hcomp), img.H);
                if (distort != 0) img = img.Distort(distort);
                if (gray) img = img.ToGray();
                cache[key] = img;
                return img;
            }
        }

        public static void Reload() { lock (gate) { paths = null; cache.Clear(); } }

        // ---------------- regions (1920x1080), from Charge-Grinder's paths.py ----------------
        public static readonly Dictionary<string, Rect> Reg = new Dictionary<string, Rect>(StringComparer.Ordinal)
        {
            // lobby / MD start
            { "Drive", new Rect(1413, 909, 116, 94) },
            { "MD", new Rect(528, 354, 279, 196) },
            { "Start", new Rect(1473, 657, 315, 161) },
            { "resume", new Rect(794, 567, 336, 63) },
            { "enterInvert", new Rect(943, 669, 382, 106) },
            { "ConfirmTeam", new Rect(1593, 830, 234, 90) },
            { "enterBonus", new Rect(1702, 957, 166, 85) },
            { "starlight", new Rect(1069, 515, 55, 55) },
            { "refuse", new Rect(1181, 818, 295, 124) },
            { "giftSearch", new Rect(1640, 207, 70, 60) },
            { "giftSearchOn", new Rect(1640, 207, 70, 60) },
            { "startGift", new Rect(1265, 220, 312, 70) },
            { "Claim", new Rect(1540, 831, 299, 132) },
            { "ConfirmInvert", new Rect(987, 704, 318, 71) },
            { "ClaimInvert", new Rect(1165, 790, 300, 56) },
            { "victory", new Rect(1426, 116, 366, 184) },
            { "defeat", new Rect(1426, 116, 366, 184) },
            { "GiveUp", new Rect(420, 790, 330, 54) },
            { "Confirm.0", new Rect(816, 657, 471, 197) },
            { "ServerError", new Rect(651, 640, 309, 124) },
            { "EventEffect", new Rect(710, 215, 507, 81) },
            { "bonus", new Rect(763, 348, 151, 59) },
            { "bonus_off", new Rect(763, 348, 151, 59) },
            { "hardbonus", new Rect(916, 348, 151, 59) },
            { "ConfirmInvert.1", new Rect(987, 704, 318, 130) },
            { "infinite_off", new Rect(1690, 500, 45, 30) },
            { "out_of_fuel", new Rect(750, 150, 424, 66) },
            { "money!", new Rect(1490, 45, 80, 40) },
            { "gifts!", new Rect(1173, 324, 129, 125) },
            { "selected!", new Rect(1682, 855, 30, 42) },

            // battle
            { "TOBATTLE", new Rect(1586, 820, 254, 118) },
            { "winrate", new Rect(350, 730, 1570, 232) },
            { "pause", new Rect(1724, 16, 83, 84) },
            { "Confirm_alt", new Rect(960, 689, 350, 100) },
            { "teams", new Rect(96, 441, 180, 350) },
            { "current_team", new Rect(330, 165, 200, 50) },
            { "arrow", new Rect(189, 443, 16, 15) },
            { "skip_yap", new Rect(740, 450, 470, 200) },
            { "ego_warning", new Rect(1250, 880, 670, 200) },
            { "ego_usage", new Rect(1850, 1020, 70, 60) },
            { "RetryStage", new Rect(937, 476, 170, 46) },
            { "Confirm_retry", new Rect(829, 763, 278, 53) },

            // events
            { "textEGO", new Rect(1031, 254, 713, 516) },
            { "event", new Rect(444, 30, 158, 140) },
            { "check", new Rect(1265, 434, 430, 87) },
            { "choices", new Rect(1036, 152, 199, 77) },
            { "skip", new Rect(1539, 906, 316, 126) },
            { "Proceed", new Rect(1539, 906, 316, 126) },
            { "Commence", new Rect(1539, 906, 316, 126) },
            { "Continue", new Rect(1539, 906, 316, 126) },
            { "CommenceBattle", new Rect(1539, 906, 316, 126) },
            { "probs", new Rect(42, 900, 1271, 50) },

            // rewards
            { "encounterreward", new Rect(412, 165, 771, 72) },
            { "Confirm", new Rect(791, 745, 336, 104) },
            { "Cancel", new Rect(660, 650, 278, 92) },
            { "EGObin", new Rect(87, 49, 90, 90) },
            { "EGO", new Rect(0, 309, 1920, 115) },
            { "Owned", new Rect(0, 216, 1725, 50) },
            { "Card", new Rect(219, 283, 1531, 242) },
            { "Confirm.1", new Rect(1118, 754, 189, 70) },
            { "trials", new Rect(0, 615, 1920, 55) },
            { "buffs", new Rect(0, 664, 1920, 52) },
            { "adversity", new Rect(50, 58, 320, 70) },
            { "projection", new Rect(0, 713, 1920, 100) },
            { "selectCount", new Rect(1790, 843, 30, 45) },
            { "rewardCount!", new Rect(1494, 181, 23, 42) },
            { "selectCount!", new Rect(1745, 975, 32, 44) },

            // map
            { "Move", new Rect(1805, 107, 84, 86) },
            { "Danteh", new Rect(654, 335, 100, 90) },
            { "enter", new Rect(1537, 739, 310, 141) },
            { "alldead", new Rect(261, 1019, 1391, 41) },
            { "suicide", new Rect(756, 233, 437, 121) },
            { "forfeit", new Rect(740, 547, 151, 208) },
            { "directions", new Rect(482, 130, 200, 800) },
            { "directions_init", new Rect(800, 130, 200, 800) },
            { "secretEncounter", new Rect(1595, 767, 183, 100) },
            { "skipEncounter", new Rect(1379, 763, 195, 110) },

            // packs
            { "lvl", new Rect(950, 151, 40, 52) },
            { "PackChoice", new Rect(1757, 126, 115, 116) },
            { "PackPull", new Rect(40, 440, 440, 200) },
            { "hardDifficulty", new Rect(893, 207, 115, 44) },

            // shop
            { "shop", new Rect(332, 158, 121, 55) },
            { "supershop", new Rect(275, 158, 220, 55) },
            { "sell", new Rect(776, 118, 127, 70) },
            { "return", new Rect(1569, 920, 260, 100) },
            { "select", new Rect(1569, 920, 260, 100) },
            { "Confirm_retry.0", new Rect(987, 704, 318, 71) },
            { "no_hp", new Rect(70, 985, 1400, 50) },
            { "purchase", new Rect(972, 679, 288, 91) },
            { "power", new Rect(990, 832, 393, 91) },
            { "Confirm.2", new Rect(990, 832, 393, 91) },
            { "buy_shelf", new Rect(809, 300, 942, 402) },
            { "notSelected", new Rect(1209, 435, 153, 140) },
            { "fusion_available", new Rect(928, 304, 300, 82) },
            { "fuse_shelf_top", new Rect(920, 364, 790, 150) },
            { "fuse_shelf_peak", new Rect(920, 304, 790, 150) },
            { "gifts_owned", new Rect(920, 304, 790, 210) },
            { "fuse_shelf", new Rect(920, 295, 790, 482) },
            { "fuse_shelf_low", new Rect(920, 591, 790, 150) },
            { "keywordSel", new Rect(832, 119, 469, 58) },
            { "keywordRef", new Rect(678, 162, 340, 53) },
            { "fuse", new Rect(754, 117, 161, 81) },
            { "scroll", new Rect(1647, 321, 64, 81) },
            { "scroll.0", new Rect(1647, 662, 64, 81) },
            { "scroll_full", new Rect(1647, 321, 64, 422) },
            { "buy_s3", new Rect(880, 494, 620, 38) },
            { "replace", new Rect(280, 165, 530, 80) },
            { "purchased", new Rect(860, 317, 150, 50) },
            { "purchased_sup!", new Rect(1090, 317, 385, 50) },
            { "affinity!", new Rect(368, 327, 1160, 442) },
            { "forecast!", new Rect(280, 257, 540, 334) },

            // common
            { "connecting", new Rect(1548, 66, 293, 74) },
            { "loading", new Rect(1577, 408, 302, 91) },

            // luxcavation
            { "Lux", new Rect(523, 145, 301, 212) },
            { "Exp", new Rect(68, 319, 289, 135) },
            { "Window", new Rect(1160, 900, 148, 127) },
            // UI style (2026-11): Dark bottom bar marker, PREVIEW title of the style screen, new Drive buttons
            { "ui_dark_sinners", new Rect(1150, 990, 760, 80) },
            { "ui_preview", new Rect(100, 30, 250, 85) },
            { "drive_lux", new Rect(500, 100, 330, 700) },
            { "drive_md", new Rect(500, 100, 330, 700) },
            { "drive_md2", new Rect(500, 100, 330, 700) },
            { "Settings", new Rect(1726, 116, 150, 150) },
            { "PassMissions", new Rect(459, 57, 198, 56) },
            { "Daily", new Rect(372, 328, 70, 115) },
            { "collect", new Rect(974, 266, 80, 600) },
            { "pick!", new Rect(417, 667, 1428, 95) },
            { "thd!", new Rect(1152, 324, 163, 462) },
        };

        public static Rect Region(string key)
        {
            Rect r;
            if (Reg.TryGetValue(key, out r)) return r;
            return Rect.Full;
        }

        // Sinner portraits on the team selection screen.
        public static readonly string[] SinnerNames =
        {
            "YISANG", "FAUST", "DONQUIXOTE", "RYOSHU", "MEURSAULT", "HONGLU",
            "HEATHCLIFF", "ISHMAEL", "RODION", "SINCLAIR", "OUTIS", "GREGOR"
        };

        public static Rect SinnerRect(int i)
        {
            int col = i % 6, row = i / 6;
            int[] xs = { 350, 549, 747, 946, 1144, 1343 };
            return new Rect(xs[col], row == 0 ? 227 : 523, 188, 270);
        }
    }
}
