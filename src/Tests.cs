using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Mephisto
{
    // Offline checks against real screenshots in the tests\ folder: mcli --test
    public static class Tests
    {
        static int pass, fail;

        static void Check(string name, bool ok, string detail)
        {
            if (ok) pass++; else fail++;
            Console.WriteLine((ok ? "  PASS " : "  FAIL ") + name + (detail != null ? "  [" + detail + "]" : ""));
        }

        static Bot On(string file)
        {
            var bot = new Bot { StopOnMouseMove = false };
            bot.UseFrame(Img.Load(Path.Combine(Paths.App, "tests", file)));
            return bot;
        }

        public static int Run(string[] a)
        {
            pass = fail = 0;
            string dir = Path.Combine(Paths.App, "tests");
            if (!Directory.Exists(dir)) { Console.WriteLine("no tests folder"); return 2; }

            Console.WriteLine("Templates referenced by the code:");
            foreach (var n in new[] { "Drive", "MD", "Lux", "Exp", "Start", "enterInvert", "ConfirmTeam", "enterBonus", "starlight", "refuse",
                "giftSearchOn", "startGift", "resume", "Claim", "ClaimInvert", "ConfirmInvert", "GiveUp", "victory", "defeat", "bonus", "bonus_off",
                "out_of_fuel", "suicide", "forfeit", "TOBATTLE", "winrate", "winrate_on", "pause", "ego_warning", "RetryStage", "Confirm_retry",
                "Confirm_alt", "selected", "backup", "event", "choices", "check", "skip", "Proceed", "Commence", "CommenceBattle", "Continue",
                "textEGO", "textNew", "textLvl", "textWIN", "encounterreward", "Confirm", "Cancel", "EGObin", "Owned", "trials", "select2", "select3",
                "Move", "Danteh", "enter", "0", "_up", "_forward", "_down", "up", "down", "coin", "gift", "boss0", "boss1", "risk0", "risk1", "risk2",
                "focus0", "focus1", "focus2", "focus3", "event0", "event1", "event2", "shop0", "shop1", "PackChoice", "PackPull", "hardDifficulty",
                "lvl1", "lvl5", "shop", "supershop", "return", "connecting", "loading", "ServerError", "EventEffect", "EnterDoor", "EnterSmall",
                "Window", "Settings", "PassMissions", "Daily", "collect", "card0", "card4", "tier1", "tier4",
                "lux_daily_bonus", "consec_label", "consec_label2", "consec_min", "consec_plus", "consec_max", "level_select", "thread_enter_on", "lux_back" })
                if (!Assets.Has(n)) Check("template " + n, false, "missing");
            foreach (var k in MdData.KeywordNames)
            {
                if (!Assets.Has(k)) Check("keyword icon " + k, false, "missing");
                foreach (var g in MdData.Keyword(k).Buy) if (!Assets.Has(g)) Check("gift " + g, false, "missing");
            }
            Console.WriteLine("  (all present unless listed)");

            Console.WriteLine("Screen identification:");
            var expect = new Dictionary<string, Screen>
            {
                { "lobby.png", Screen.Lobby }, { "drive.png", Screen.Drive }, { "lux_exp.png", Screen.Lux }, { "lux_thread.png", Screen.Lux },
                { "level_select.png", Screen.LevelSelect }, { "formation.png", Screen.Formation }, { "md_entry.png", Screen.MdEntry },
                { "victory.png", Screen.Victory },
                // 2026-11 update: lower Drive buttons, "Under construction" below Mirror Dungeons
                { "drive_2026_11.png", Screen.Drive }, { "drive_2026_11b.png", Screen.Drive }, { "lobby_2026_11.png", Screen.Lobby }, { "lux_2026_11.png", Screen.Lux },
            };
            foreach (var kv in expect)
            {
                if (!File.Exists(Path.Combine(dir, kv.Key))) continue;
                var s = Game.Identify(On(kv.Key));
                Check(kv.Key + " -> " + kv.Value, s == kv.Value, s.ToString());
            }
            if (File.Exists(Path.Combine(dir, "battle.png")))
            {
                var s = Game.Identify(On("battle.png"));
                Check("battle.png -> Battle", s == Screen.Battle, s.ToString());
            }

            Console.WriteLine("Drive buttons and UI style (2026-11):");
            foreach (var f in new[] { "drive_2026_11.png", "drive_2026_11b.png", "drive_dark.png", "drive.png" })
            {
                if (!File.Exists(Path.Combine(dir, f))) continue;
                var b = On(f);
                var lux = Game.DriveLux(b);
                var md = Game.DriveMd(b);
                Check(f + ": Luxcavation and Mirror Dungeons buttons", lux.HasValue && md.HasValue && lux.Value.Center.Y < md.Value.Center.Y,
                    (lux.HasValue ? lux.Value.ToString() : "no lux") + " " + (md.HasValue ? md.Value.ToString() : "no md"));
            }
            foreach (var kv in new Dictionary<string, bool> { { "lobby_dark.png", true }, { "drive_dark.png", true }, { "lobby_2026_11.png", false },
                { "drive_2026_11.png", false }, { "lobby.png", false }, { "drive.png", false } })
            {
                if (!File.Exists(Path.Combine(dir, kv.Key))) continue;
                var b = On(kv.Key);
                bool dark = UiStyle.IsDark(b), def = UiStyle.IsDefault(b);
                Check(kv.Key + (kv.Value ? " is Dark" : " is Default"), dark == kv.Value && def == !kv.Value, "dark=" + dark + " default=" + def);
            }
            foreach (var kv in new Dictionary<string, bool> { { "ui_style_preview.png", true }, { "lobby_dark.png", false }, { "lobby_2026_11.png", false } })
            {
                if (!File.Exists(Path.Combine(dir, kv.Key))) continue;
                Check(kv.Key + (kv.Value ? " shows" : " does not show") + " the style PREVIEW", On(kv.Key).Has("ui_preview") == kv.Value, null);
            }
            if (File.Exists(Path.Combine(dir, "lobby_dark.png")))
                Check("dark lobby is not taken for the Drive menu", Game.Identify(On("lobby_dark.png")) != Screen.Drive, Game.Identify(On("lobby_dark.png")).ToString());

            Console.WriteLine("Mirror Dungeon start (MD8):");
            if (File.Exists(Path.Combine(dir, "start_gift_off.png")))
            {
                var off = On("start_gift_off.png");
                Check("start gift: search toggle OFF", off.Has("giftSearch") && !off.Has("giftSearchOn"), null);
                Check("start gift: refuse button", off.Has("refuse"), null);
                Check("start gift: not the search screen", !GiftSearch.Visible(off), null);
                var on = On("start_gift_on.png");
                Check("start gift: search toggle ON", on.Has("giftSearchOn") && !on.Has("giftSearch"), null);
            }
            if (File.Exists(Path.Combine(dir, "gift_search_keywordless.png")))
            {
                var kl = On("gift_search_keywordless.png");
                Check("gift search screen", GiftSearch.Visible(kl) && kl.Has("startGift"), null);
                var web = kl.Find(GiftSearch.TemplateName("Spiderweb Entangled in Red"), new Rect(130, 345, 1040, 590), Look.Color(0.9));
                Check("spiderweb icon", web.HasValue && Math.Abs(web.Value.Center.X - 1070) < 10 && Math.Abs(web.Value.Center.Y - 822) < 10,
                    web.HasValue ? web.Value.ToString() : "none");
                var cells = GiftSearch.IconCells(kl);
                Check("keywordless icons (4 full rows)", cells.Count >= 28 && cells.Count <= 34, cells.Count + " cells, rows " + string.Join(",", cells.Select(c => c.Y).Distinct()));
                var bl = On("gift_search_bleed.png");
                Check("spiderweb not in the Bleed tab", !bl.Has(GiftSearch.TemplateName("Spiderweb Entangled in Red"), new Rect(130, 345, 1040, 590), Look.Color(0.9)), null);
                var bc = GiftSearch.IconCells(bl);
                Check("bleed icons", bc.Count >= 14, bc.Count + " cells, rows " + string.Join(",", bc.Select(c => c.Y).Distinct()));
            }
            if (File.Exists(Path.Combine(dir, "pack_hard.png")))
            {
                var pk = On("pack_hard.png");
                Check("pack screen (MD8)", pk.Has("PackChoice"), null);
                Check("pack screen shows Hard", pk.Has("hardDifficulty"), null);
            }
            if (File.Exists(Path.Combine(dir, "graces.png")))
                Check("graces screen", On("graces.png").Has("enterBonus"), null);

            Console.WriteLine("Mirror Dungeon shop (MD8):");
            if (File.Exists(Path.Combine(dir, "shop_md8.png")))
            {
                var sh = On("shop_md8.png");
                Check("shop screen", sh.Has("shop"), null);
                int bal = new MdShop(sh, null).Balance();
                Check("balance 1495", bal == 1495, bal.ToString());
                int rw = MdShop.DigitWidth(sh.Frame, new Rect(1497, 232, 70, 26)), kw = MdShop.DigitWidth(sh.Frame, new Rect(1707, 232, 70, 26));
                Check("free refresh (lone 0)", rw > 0 && rw <= 16, rw + " px");
                Check("keyword refresh is not free (90)", kw > 16, kw + " px");
                var s3 = sh.Find("ryoshu_s3", Assets.Region("buy_s3"), Look.Gray(0.85));
                Check("Ryoshu skill offer", s3.HasValue && Math.Abs(s3.Value.Center.X - 936) < 40, s3.HasValue ? s3.Value.ToString() : "none");
                Check("skill slot not bought yet", !sh.Has("purchased"), null);
                var after = On("shop_md8_after.png");
                int bal2 = new MdShop(after, null).Balance();
                Check("balance after Skill 3 = 1375", bal2 == 1375, bal2.ToString());
                Check("skill slot bought", after.Has("purchased"), null);
                Check("replace panel", On("shop_replace_skill.png").Has("replace"), null);
            }

            Console.WriteLine("Enkephalin modules:");
            // a wrong number would limit the batches; "unreadable" (-1) is safe (the stylized 4 of "146" is never read)
            foreach (var kv in new Dictionary<string, int> { { "lobby.png", 158 }, { "lobby_146.png", 146 }, { "lux_thread.png", 158 } })
            {
                if (!File.Exists(Path.Combine(dir, kv.Key))) continue;
                int m = Enkephalin.ReadModules(On(kv.Key));
                Check(kv.Key + " modules " + kv.Value + " (or unreadable)", m == kv.Value || (m == -1 && kv.Value == 146), m.ToString());
            }

            Console.WriteLine("Mirror Dungeon rewards (MD8):");
            foreach (var kv in new Dictionary<string, string> { { "bonus_on3.png", "111" }, { "bonus_on2.png", "110" }, { "bonus_on1.png", "100" }, { "bonus_off.png", "000" } })
            {
                if (!File.Exists(Path.Combine(dir, kv.Key))) continue;
                var b = On(kv.Key);
                string got = "";
                for (int i = 0; i < 3; i++) got += MdRun.BonusOn(b.Frame, i) ? "1" : "0";
                Check(kv.Key + " switches " + kv.Value, got == kv.Value, got);
                Check(kv.Key + " reward popup", b.Has("md_claim", new Rect(300, 700, 1400, 250), Look.Gray(0.9)), null);
            }
            if (File.Exists(Path.Combine(dir, "md_pending_rewards.png")))
            {
                var pr = On("md_pending_rewards.png");
                var cl = pr.Find("md_claim", new Rect(300, 700, 1400, 250), Look.Gray(0.9));
                var row = cl.HasValue ? new Rect(400, cl.Value.Center.Y - 34, 1120, 68) : new Rect(300, 700, 1400, 250);
                var toList = pr.Read(row, 1.5).FirstOrDefault(x => Text.ContainsScore(x.Text, "To List") >= 0.8);
                Check("pending rewards: To List button by OCR", toList != null && Math.Abs(toList.Box.Center.X - 960) < 40, toList != null ? toList.ToString() : "none");
                Check("pass level up popup by OCR", On("pass_level_up.png").FindText(new Rect(700, 340, 520, 80), "Pass Level Up", 0.6) != null, null);
                Check("will you enter popup", On("md_will_enter.png").Has("enterInvert"), null);
            }

            Console.WriteLine("Thread luxcavation:");
            {
                var bot = On("lux_thread.png");
                var e = Lux.FindThreadEnter(bot);
                Check("open thread card found", e.HasValue && Math.Abs(e.Value.Center.X - 556) < 20, e.HasValue ? e.Value.ToString() : "none");
                var lbl = bot.Find("consec_label2", new Rect(380, 300, 1500, 80), Look.Gray(0.85));
                Check("thread card consecutive label", lbl.HasValue, lbl.HasValue ? lbl.Value.ToString() : "none");
            }
            {
                var bot = On("level_select.png");
                var rows = Lux.ReadLevelRows(bot);
                string got = string.Join(",", rows.Select(r => r.Item1 + "@" + r.Item2.Y));
                Check("level rows 40,50,60", rows.Select(r => r.Item1).SequenceEqual(new[] { 40, 50, 60 }), got);
                var lbl = bot.Find("consec_label2", new Rect(700, 230, 560, 90), Look.Gray(0.85));
                Check("popup consecutive label", lbl.HasValue, lbl.HasValue ? lbl.Value.ToString() : "none");
                if (lbl.HasValue) Check("popup reads x1", Game.ReadConsecutive(bot, lbl.Value) == 1, Game.ReadConsecutive(bot, lbl.Value).ToString());
            }
            if (File.Exists(Path.Combine(dir, "level_select_x2.png")))
            {
                var bot = On("level_select_x2.png");
                var lbl = bot.Find("consec_label2", new Rect(700, 230, 560, 90), Look.Gray(0.85));
                Check("popup x2 label", lbl.HasValue, null);
                if (lbl.HasValue) Check("popup reads x2", Game.ReadConsecutive(bot, lbl.Value) == 2, Game.ReadConsecutive(bot, lbl.Value).ToString());
                var band = new Rect(lbl.Value.X - 120, lbl.Value.Y + 18, 520, 80);
                Check("popup + button", bot.Has("consec_plus", band, Look.Color(0.85)), null);
                Check("popup 1« button", bot.Has("consec_min", band, Look.Color(0.8)), null);
                Check("popup »10 button", bot.Has("consec_max", band, Look.Color(0.8)), null);
            }

            Console.WriteLine("EXP luxcavation:");
            {
                var bot = On("lux_exp.png");
                var labels = bot.FindAll("consec_label", new Rect(380, 330, 1520, 80), Look.Gray(0.85));
                Check("3 stage cards", labels.Count == 3, labels.Count.ToString());
                var enters = bot.FindAll("EnterDoor", new Rect(417, 667, 1428, 95), Look.Color(0.85));
                Check("3 enter buttons", enters.Count == 3, enters.Count.ToString());
                if (labels.Count == 3)
                {
                    labels.Sort((x, y) => x.X.CompareTo(y.X));
                    var nums = labels.Select(l => Lux.StageNumber(bot, l)).ToList();
                    Check("stage numbers 8,9,10", nums.SequenceEqual(new[] { 8, 9, 10 }), string.Join(",", nums));
                    Check("card x1", Game.ReadConsecutive(bot, labels[2]) == 1, Game.ReadConsecutive(bot, labels[2]).ToString());
                }
                bool thread = bot.Has("lux_daily_bonus", new Rect(700, 25, 330, 70), Look.Gray(0.85));
                Check("EXP tab is not thread tab", !thread, null);
            }
            {
                var bot = On("lux_exp_consec_open.png");
                var labels = bot.FindAll("consec_label", new Rect(380, 330, 1520, 80), Look.Gray(0.85));
                var right = labels.OrderBy(l => l.X).LastOrDefault();
                var band = new Rect(right.X - 120, right.Y + 18, 520, 80);
                Check("EXP dropdown + visible", bot.Has("consec_plus", band, Look.Color(0.85)), null);
            }

            Console.WriteLine("Formation / teams:");
            {
                var bot = On("formation.png");
                string name = bot.ReadText(Game.TeamName);
                Check("current team name", Text.Similarity(name, "The Index") >= 0.8, name);
                var lines = bot.Read(Game.TeamList);
                Check("team list has TREMOR", lines.Any(l => Text.Similarity(l.Text, "TREMOR") >= 0.8), string.Join("|", lines.Select(l => l.Text)));
                Check("3 selected sinners", bot.FindAll("selected", Rect.Full, Look.Gray(0.9)).Count == 3, null);
            }

            Console.WriteLine("Pack names (OCR as seen in real runs):");
            var packCases = new[]
            {
                new[] { "Hell's Chicken", "HellsChicken" }, new[] { "TO be Pierced", "TobePierced" },
                new[] { "ON TI-E Express", "MurderontheWARPExpress" }, new[] { "KATRE' atred", "HatredandDespair" },
                new[] { "torefront Campot\\", "" }, new[] { "Emotional Indolence", "EmotionalIndolence" },
            };
            foreach (var c in packCases)
            {
                string got = MdRun.MatchPack(c[0]) ?? "";
                Check("pack \"" + c[0] + "\" -> " + (c[1] == "" ? "(unknown)" : c[1]), got == c[1], got);
            }

            Console.WriteLine("Numbers:");
            Check("parse Lvqo", Text.ParseNumber("qo") == 40, Text.ParseNumber("qo").ToString());
            Check("parse LVGO", Text.ParseNumber("GO") == 60, Text.ParseNumber("GO").ToString());
            Check("parse x I", Text.ParseNumber(" I") == 1, Text.ParseNumber(" I").ToString());

            Console.WriteLine(pass + " passed, " + fail + " failed");
            return fail == 0 ? 0 : 1;
        }
    }
}
