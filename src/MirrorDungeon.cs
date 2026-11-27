using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Mephisto
{
    public static class MirrorDungeon
    {
        // "Recompensas pendientes de MD": claim the rewards left on "To Window" (e.g. once the weekly bonuses are back).
        public static string ClaimPending(Bot bot, StepConfig s)
        {
            return new MdRun(bot, s).ClaimPending();
        }

        public static string Run(Bot bot, StepConfig s)
        {
            int target = Math.Max(1, s.Count), cleared = 0, failed = 0, attempts = 0;
            while (cleared < target)
            {
                attempts++;
                bot.Report("Mirror Dungeon " + (cleared + 1) + "/" + target);
                Log.Info("  Mirror Dungeon: partida " + (cleared + 1) + "/" + target + (attempts > cleared + 1 ? " (intento " + attempts + ")" : ""));
                var run = new MdRun(bot, s);
                bool ok = run.Play();
                if (ok) cleared++;
                else
                {
                    failed++;
                    if (!s.RetryFailed) cleared++;
                    if (failed >= 3 && failed > cleared) throw new InvalidOperationException("Demasiadas partidas fallidas (" + failed + ")");
                }
            }
            return cleared + " partida(s) terminada(s)" + (failed > 0 ? ", " + failed + " fallida(s)" : "");
        }
    }

    // One Mirror Dungeon run (port of Charge-Grinder's Bot.py main loop and handlers).
    public sealed class MdRun
    {
        readonly Bot bot;
        readonly StepConfig cfg;
        readonly KeywordInfo kw;
        readonly MdMap map;
        readonly int[] graces = new int[10];
        readonly List<string> prefer, avoid;
        readonly int[] cardOrder;
        readonly List<string> sinners;
        readonly List<string> searchGifts;
        readonly MdShop shop;

        public bool Hard { get { return cfg.Hard; } }
        public bool HosMode { get { return cfg.HosMode; } }
        public StepConfig Config { get { return cfg; } }
        public KeywordInfo KeywordInfo { get { return kw; } }
        public int Floor = 1;
        public int Dead;
        public bool MoveAnimation;
        string lastFloorPack;
        bool shopVisited;   // bought in the current shop already (a failed exit returns here)
        int packRefreshUsed;

        public MdRun(Bot bot, StepConfig cfg)
        {
            this.bot = bot;
            this.cfg = cfg;
            kw = MdData.Keyword(cfg.Keyword);
            map = new MdMap(bot, this);
            string g = (cfg.Graces ?? "").Trim();
            for (int i = 0; i < 10; i++) graces[i] = i < g.Length && char.IsDigit(g[i]) ? Math.Min(3, g[i] - '0') : 0;
            prefer = MdData.SplitNames(cfg.PackPriority);
            if (prefer.Count == 0) prefer.AddRange(MdData.PreferDefault);
            avoid = MdData.SplitNames(cfg.PackAvoid);
            if (cfg.AvoidDefaults) avoid.AddRange(cfg.Hard ? MdData.AvoidHard : MdData.AvoidNormal);
            cardOrder = (cfg.CardOrder ?? "10234").Where(char.IsDigit).Select(c => c - '0').Where(c => c <= 4).ToArray();
            if (cardOrder.Length == 0) cardOrder = new[] { 1, 0, 2, 3, 4 };
            sinners = MdData.SplitNames(cfg.Sinners).Select(x => x.ToUpperInvariant().Replace(" ", "").Replace("-", "")).ToList();
            searchGifts = MdData.SplitNames(cfg.GiftSearch);
            shop = new MdShop(bot, this);
        }

        // Sinners still standing among the ones deployed (House of Spiders: Ryōshū's allies are meant to fall).
        public int SelectedCount { get { return sinners.Count > 0 ? sinners.Count : Math.Max(1, cfg.Deploy); } }

        // ================= run =================
        public bool Play()
        {
            Start();
            int errors = 0;
            var idle = Stopwatch.StartNew();
            MoveAnimation = false;
            while (true)
            {
                bot.Invalidate();
                Game.WaitConnecting(bot, 60);
                Game.HandleCommonPopups(bot);

                if (Hard && bot.Has("suicide"))
                {
                    // "Parallel Superposition": continue to floors 6-10? No.
                    Log.Info("  rechazo continuar al modo Infinity Mirror");
                    bot.Click(815, 700);
                    Game.WaitConnecting(bot, 30);
                }
                if (bot.Has("victory")) return End();
                if (bot.Has("defeat")) { Fail(); return false; }

                bool ck = false;
                try
                {
                    ck |= Pack();
                    ck |= map.Move();
                    ck |= Fight();
                    ck |= Events.Handle(bot, kw.Name);
                    ck |= GrabEgo();
                    ck |= ConfirmPopup();
                    ck |= GrabCard();
                    ck |= Shop();
                }
                catch (StopException) { throw; }
                catch (Exception e)
                {
                    Log.Warn("  " + e.Message);
                    bot.DebugShot("md_error");
                    Recover();
                    errors++;
                }

                if (!ck)
                {
                    if (AtStartScreen()) { Start(); errors = 0; idle.Restart(); continue; }
                    if (AtEndScreen()) return End();
                    if (idle.Elapsed.TotalSeconds > 30)
                    {
                        bot.DebugShot("md_stuck");
                        Log.Warn("  sin progreso en 30 s: intento recuperarme");
                        Recover();
                        errors++;
                        idle.Restart();
                    }
                }
                else idle.Restart();

                if (errors > 20) throw new InvalidOperationException("La Mirror Dungeon se quedó atascada (ver carpeta debug)");
                bot.Sleep(200);
            }
        }

        // Charge-Grinder's handle_fuckup: close whatever is open.
        void Recover()
        {
            bot.Click(1888, 901);
            bot.Press("esc");
            bot.Press("esc");
            if (bot.WaitFor("forfeit", 1)) bot.Press("esc");
        }

        public void Forfeit()
        {
            bot.Sleep(500);
            if (bot.ClickThen("forfeit", "ConfirmInvert", 3, 3))
            {
                bot.ClickStable("ConfirmInvert");
                Game.WaitConnecting(bot, 30);
            }
        }

        // ================= start =================
        // screens that only exist before the run starts ("Refuse Gift" and "Confirm" also show up mid-run)
        static readonly string[] StartKeys = { "Drive", "Start", "enterInvert", "ConfirmTeam", "enterBonus", "startGift" };

        bool AtStartScreen()
        {
            foreach (var k in StartKeys) if (bot.Has(k)) return true;
            if (Game.DriveMd(bot).HasValue || UiStyle.IsDark(bot)) return true;
            if (GiftSearch.Visible(bot)) return true;
            return bot.Has("refuse") && (bot.Has("giftSearch") || bot.Has("giftSearchOn"));
        }

        void Start()
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                bot.Invalidate();
                // the Dark UI style (lobby / Drive): to Default first, or stop with an explanation
                if (UiStyle.IsDark(bot)) { UiStyle.Check(bot); bot.Invalidate(); }
                if (RewardPopupVisible())
                {
                    // rewards of an earlier run are still waiting
                    ClearPendingRewards();
                    continue;
                }
                if (bot.ClickIf("resume")) { bot.WaitWhile(() => bot.Has("Start"), 5); bot.Invalidate(); }
                // find where we are in the start sequence
                int stage = -1;
                if (bot.Has("ConfirmTeam")) stage = 4;
                else if (bot.Has("enterBonus")) stage = 5;
                else if (GiftSearch.Visible(bot) || (bot.Has("refuse") && bot.Has("startGift"))) stage = 8; // E.G.O Gift Search (MD8)
                else if (bot.Has("refuse") && (bot.Has("giftSearch") || bot.Has("giftSearchOn"))) stage = 7; // starting gifts
                else if (bot.Has("Confirm.0") && bot.Has("enterBonus", Look.Gray(0.8))) stage = 6;
                else if (bot.Has("enterInvert")) stage = 3;
                else if (bot.Has("Start", Look.Gray(0.88))) stage = 2;
                else if (Game.AtDrive(bot)) stage = 1;
                else if (bot.Has("Drive")) stage = 0;
                if (stage < 0)
                {
                    // still in Luxcavation (an MD step right after a Lux step): back to Drive, not "already inside"
                    var screen = Game.Identify(bot);
                    if (screen == Screen.Lux || screen == Screen.LevelSelect)
                    {
                        Game.GoToDrive(bot);
                        continue;
                    }
                    Log.Info("  ya dentro de la Mirror Dungeon");
                    return;
                }
                try
                {
                    StartFrom(stage);
                    Log.Info("  dentro de la Mirror Dungeon");
                    return;
                }
                catch (StopException) { throw; }
                catch (PendingRewardsException) { throw; }
                catch (Exception e)
                {
                    Log.Warn("  inicio: " + e.Message);
                    bot.DebugShot("md_start");
                    bot.MoveTo(1509, 978);
                }
            }
            throw new InvalidOperationException("No se pudo empezar la Mirror Dungeon");
        }

        void StartFrom(int stage)
        {
            if (stage <= 0)
            {
                var d = bot.Find("Drive");
                if (d.HasValue && !bot.ClickVerify(d.Value.Center, () => Game.DriveMd(bot).HasValue, 3, 3)) throw new Exception("Drive");
            }
            if (stage <= 1)
            {
                var md = Game.DriveMd(bot);
                if (!md.HasValue || !bot.ClickVerify(md.Value.Center, () => bot.Has("Start", Look.Gray(0.88)), 3, 4)) throw new Exception("botón Mirror Dungeons");
                bot.Sleep(1400);
            }
            if (stage <= 2)
            {
                var st = bot.Find("Start", Look.Gray(0.88));
                if (!st.HasValue) throw new Exception("botón Enter de la Mirror Dungeon");
                bot.Click(st.Value.Center);
                bot.Sleep(1000);
                // rewards still waiting from an earlier run show up before "Will you enter…?"
                bot.WaitUntil(() => bot.Has("enterInvert") || bot.Has("ConfirmTeam") || RewardPopupVisible(), 5, null, 0.3);
                if (RewardPopupVisible()) ClearPendingRewards();
                if (!bot.WaitFor("enterInvert", 4) && !bot.Has("ConfirmTeam")) Game.GuardPurchasePopup(bot);
            }
            if (stage <= 3)
            {
                if (bot.ClickStable("enterInvert"))
                {
                    Game.WaitLoading(bot, 60);
                    bot.Sleep(2000);
                }
                if (!bot.WaitFor("ConfirmTeam", 8)) throw new Exception("pantalla de equipo");
            }
            if (stage <= 4)
            {
                bot.Sleep(1000);
                Game.SelectTeam(bot, cfg.Team);
                var ct = bot.Find("ConfirmTeam");
                if (!ct.HasValue) throw new Exception("Confirm del equipo");
                bot.Click(ct.Value.Center);
                bot.Sleep(600);
                bot.ClickStable("ConfirmInvert", null, 2);
                if (!bot.WaitFor("enterBonus", 20)) throw new Exception("pantalla de gracias");
                bot.Sleep(300);
                SelectGraces();
                var eb = bot.Find("enterBonus");
                if (eb.HasValue) bot.ClickVerify(eb.Value.Center, () => bot.Has("Confirm.0"), 3, 3);
            }
            if (stage <= 6)
            {
                // "Convert Starlight to Cost" comes ticked; Charge-Grinder unticks it to keep the leftover Starlight
                bool ticked = bot.Has("starlight");
                if (ticked && !cfg.ConvertStarlight) bot.ClickIf("starlight");
                else if (!ticked && cfg.ConvertStarlight && bot.Has("Confirm.0")) bot.Click(1097, 540);
                var c0 = bot.Find("Confirm.0");
                if (c0.HasValue) bot.ClickVerify(c0.Value.Center, () => bot.Has("refuse"), 3, 4);
                bot.Sleep(300);
            }
            if (stage <= 7)
            {
                SelectStartingGifts();
                // with "Activate Gift Search" ON the search screen follows the "E.G.O Gift GET!" popups
                bot.WaitUntil(() => GiftSearch.Visible(bot) || bot.Has("loading") || bot.Has("PackChoice"), searchGifts.Count > 0 ? 10 : 4,
                    () => { if (bot.Has("Confirm")) bot.Press("space"); }, 0.5);
            }
            if (stage <= 8 && GiftSearch.Visible(bot))
            {
                if (searchGifts.Count > 0) GiftSearch.Run(bot, searchGifts, kw.Name);
                else GiftSearch.Run(bot, new string[0], kw.Name); // nothing wanted: refuse
            }
            // wait for the dungeon to load (confirm leftover popups with space)
            bot.WaitWhile(() => !bot.Has("loading"), 6, () => { if (bot.Has("Confirm")) bot.Press("space"); }, 0.5);
            Game.WaitLoading(bot, 60);
            Floor = 1;
        }

        void SelectGraces()
        {
            var money = Assets.Region("money!");
            for (int i = 0; i < 10; i++)
            {
                if (graces[i] <= 0) continue;
                int x = 335 + 297 * (i % 5), y = 375 + 357 * (i / 5);
                bot.ClickUntilChanged(new Pt(x, y), money, 2, 2);
                if (graces[i] > 1)
                    bot.ClickUntilChanged(new Pt(x + 60 * (graces[i] < 3 ? -1 : 1), y + 155), money, 2, 2);
            }
        }

        void SelectStartingGifts()
        {
            // "Activate Gift Search": on only when the step wants gifts from the E.G.O Gift Search
            if (searchGifts.Count > 0) bot.ClickIf("giftSearch");
            else bot.ClickIf("giftSearchOn");
            bot.Sleep(300);
            bot.ClickUntilChanged(kw.StartPos, Assets.Region("gifts!"), 2, 2);
            bot.Sleep(300);
            var sel = Assets.Region("selected!");
            if (graces[3] > 0 || kw.StartGift == 0) bot.ClickUntilChanged(new Pt(1239, 395), sel, 2, 2);
            if (graces[3] > 0 || kw.StartGift == 1) bot.ClickUntilChanged(new Pt(1239, 549), sel, 2, 2);
            if (graces[9] > 0) bot.ClickUntilChanged(new Pt(1239, 703), sel, 2, 2);
            bot.Click(1624, 882);
            bot.Sleep(800);
        }

        // ================= end =================
        // only screens unique to the end of a run ("✓ Confirm" popups also appear in shops and events)
        static readonly string[] EndKeys = { "victory", "Claim", "ClaimInvert" };

        bool AtEndScreen()
        {
            foreach (var k in EndKeys) if (bot.Has(k)) return true;
            return RewardPopupVisible();
        }

        // "Exploration Reward" popup (MD8): Give Up Rewards / To Window / ✓ Claim (-5 modules)
        static readonly Rect RewardButtons = new Rect(300, 700, 1400, 250);

        bool RewardPopupVisible()
        {
            return bot.Has("md_towindow", RewardButtons, Look.Gray(0.9)) || bot.Has("md_claim", RewardButtons, Look.Gray(0.9));
        }

        // Drive → Mirror Dungeons → Enter: pending rewards show up first; claim them as the step says, then cancel the entry.
        public string ClaimPending()
        {
            bot.Report("Recompensas pendientes de la Mirror Dungeon");
            if (!RewardPopupVisible())
            {
                if (!bot.Has("Start", Look.Gray(0.88)))
                {
                    Game.GoToDrive(bot);
                    var md = Game.DriveMd(bot);
                    if (!md.HasValue || !bot.ClickVerify(md.Value.Center, () => bot.Has("Start", Look.Gray(0.88)), 3, 4))
                        throw new InvalidOperationException("No encuentro el botón Mirror Dungeons");
                    bot.Sleep(1400);
                }
                var st = bot.Find("Start", Look.Gray(0.88));
                if (!st.HasValue) throw new InvalidOperationException("No encuentro el Enter de la Mirror Dungeon");
                bot.Click(st.Value.Center);
                bot.WaitUntil(() => RewardPopupVisible() || bot.Has("enterInvert") || bot.Has("ConfirmTeam"), 6, null, 0.3);
            }
            string result;
            if (!RewardPopupVisible()) result = "no había recompensas pendientes";
            else
            {
                string state = HandleRewardPopup();
                result = state == "claimed" ? "recompensas reclamadas" :
                    state == "gaveup" ? "recompensas descartadas" :
                    cfg.EffectiveRewardMode == "window" ? "hay recompensas pendientes (no se reclaman en este modo)" : "siguen pendientes (no quedaba bonus semanal)";
            }
            CancelEntry();
            return result;
        }

        // After a claim the game goes on to "Will you enter…?" (maybe with "Pass Level Up" first): cancel, no new run.
        void CancelEntry()
        {
            for (int i = 0; i < 16; i++)
            {
                bot.Invalidate();
                if (bot.Has("enterInvert")) { bot.Click(778, 727); bot.Sleep(900); continue; }
                if (bot.FindText(new Rect(700, 340, 520, 80), "Pass Level Up", 0.6) != null) { bot.Click(958, 707); bot.Sleep(800); continue; }
                if (RewardPopupVisible()) { LeavePending(); continue; }
                if (bot.Has("ConfirmTeam")) { bot.Press("esc"); bot.Sleep(900); continue; } // already past the popup: back out
                if (bot.Has("Start", Look.Gray(0.88)) || bot.Has("Drive")) return;
                bot.Sleep(500);
            }
        }

        // Thrown when the rewards of an earlier run stay pending: the game will not start another run.
        sealed class PendingRewardsException : InvalidOperationException
        {
            public PendingRewardsException(string m) : base(m) { }
        }

        // Rewards of an earlier run block a new one: handle them as the step says (stop if they stay pending).
        void ClearPendingRewards()
        {
            Log.Info("  hay recompensas pendientes de una partida anterior");
            string state = HandleRewardPopup();
            if (state == "pending")
                throw new PendingRewardsException("Las recompensas de la Mirror Dungeon anterior siguen pendientes " +
                    (cfg.EffectiveRewardMode == "window" ? "(el paso dice dejarlas pendientes)" : "(no queda bonus semanal)") +
                    " y el juego no deja empezar otra partida.");
            // after claiming, the game goes on by itself ("Pass Level Up", then "Will you enter…?")
            for (int i = 0; i < 12 && !bot.Has("enterInvert") && !bot.Has("ConfirmTeam"); i++)
            {
                if (bot.FindText(new Rect(700, 340, 520, 80), "Pass Level Up", 0.6) != null) bot.Click(958, 707);
                bot.Sleep(600);
                bot.Invalidate();
            }
        }

        // MD8 reward popup: "Weekly Bonuses n/3" (n = left this week) with three ON/OFF switches. The game switches on
        // every available bonus by default (claiming then costs more: 18 instead of 6 in Hard); each switch toggles alone.
        static readonly Pt[] BonusSwitches = { new Pt(838, 378), new Pt(991, 378), new Pt(1145, 378) };

        // An ON switch is filled bright yellow.
        internal static bool BonusOn(Img f, int i)
        {
            var p = BonusSwitches[i];
            int n = 0, tot = 0;
            for (int y = p.Y - 14; y <= p.Y + 14; y += 2)
                for (int x = p.X - 55; x <= p.X + 55; x += 2)
                {
                    int k = (y * f.W + x) * 3;
                    tot++;
                    if (f.D[k + 2] > 200 && f.D[k + 1] > 190 && f.D[k] < 110) n++;
                }
            return n > tot / 3;
        }

        // Leaves exactly `want` weekly bonuses on (0 = all off). Returns how many are on: fewer than wanted when
        // no more are left this week (the switch does not turn on).
        int SetBonuses(int want)
        {
            bot.Sleep(500); // the popup slides in on chains: clicks during the animation are lost
            for (int attempt = 0; attempt < 8; attempt++)
            {
                bot.Invalidate();
                if (!RewardPopupVisible()) break;
                int wrong = -1;
                for (int i = 0; i < 3; i++) if (BonusOn(bot.Frame, i) != (i < want)) { wrong = i; break; }
                if (wrong < 0) break;
                bool was = BonusOn(bot.Frame, wrong);
                bot.Click(BonusSwitches[wrong]);
                bot.Sleep(600);
                bot.Invalidate();
                if (!RewardPopupVisible())
                {
                    // something popped up instead: close it and stop
                    bot.DebugShot("bonus_popup");
                    if (bot.Has("ConfirmInvert")) bot.ClickStable("ConfirmInvert"); else bot.Press("esc");
                    bot.Sleep(600);
                    break;
                }
                if (!was && !BonusOn(bot.Frame, wrong) && attempt >= 1) break; // will not turn on: none left
            }
            bot.Invalidate();
            int on = 0;
            if (RewardPopupVisible()) for (int i = 0; i < 3; i++) if (BonusOn(bot.Frame, i)) on++;
            Log.Info("  bonus semanales encendidos: " + on + (want > 0 && on < want ? " (pedidos " + want + ")" : ""));
            return on;
        }

        // "To Window" (end of a run) or "To List" (when entering): leave the rewards for later.
        void LeavePending()
        {
            var b = bot.FindStable("md_towindow", RewardButtons, Look.Gray(0.9));
            Pt? p = b.HasValue ? b.Value.Center : (Pt?)null;
            if (!p.HasValue)
            {
                // OCR only the button row (at the height of ✓ Claim): the whole popup reads too poorly
                var c = bot.Find("md_claim", RewardButtons, Look.Gray(0.9));
                var row = c.HasValue ? new Rect(400, c.Value.Center.Y - 34, 1120, 68) : RewardButtons;
                var l = bot.Read(row, 1.5).FirstOrDefault(x => Text.ContainsScore(x.Text, "To List") >= 0.8 || Text.ContainsScore(x.Text, "To Window") >= 0.8);
                if (l != null) p = l.Box.Center;
            }
            if (!p.HasValue) { bot.DebugShot("md_pending"); return; }
            bot.Click(p.Value);
            // "Would you like to move to the Window?"
            if (bot.WaitFor("ConfirmInvert", 4)) bot.ClickStable("ConfirmInvert");
            Game.WaitLoading(bot, 60);
        }

        // Claims, leaves pending or gives up the rewards, as the step says: "claimed", "pending" or "gaveup".
        string HandleRewardPopup()
        {
            string mode = cfg.EffectiveRewardMode;
            if (mode == "window")
            {
                Log.Info("  recompensas: las dejo pendientes");
                LeavePending();
                return "pending";
            }
            if (mode == "giveup")
            {
                Log.Info("  recompensas: renuncio a ellas");
                var b = bot.FindStable("md_giveup", RewardButtons, Look.Gray(0.9));
                if (!b.HasValue) return "pending";
                bot.Click(b.Value.Center);
                if (bot.WaitFor("ConfirmInvert", 4)) bot.ClickStable("ConfirmInvert");
                Game.WaitLoading(bot, 60);
                return "gaveup";
            }
            // plain claim: switch the default-on bonuses off (they cost more modules and are kept for later)
            int bonuses = SetBonuses(mode == "bonus" || mode == "bonusclaim" ? Math.Max(1, Math.Min(3, cfg.BonusCount)) : 0);
            if (mode == "bonus" || mode == "bonusclaim")
            {
                if (bonuses == 0 && mode == "bonus")
                {
                    Log.Info("  no queda bonus semanal: dejo las recompensas pendientes");
                    LeavePending();
                    return "pending";
                }
            }
            var claim = bot.FindStable("md_claim", RewardButtons, Look.Gray(0.9));
            if (!claim.HasValue) return "pending";
            Log.Info("  recompensas: reclamo" + (bonuses > 0 ? " con " + bonuses + " bonus semanal(es)" : "") + " — cuesta módulos (5 en Normal)");
            bot.Click(claim.Value.Center);
            bot.Sleep(1200);
            if (bot.Has("out_of_fuel"))
            {
                bot.DebugShot("out_of_fuel");
                bot.Press("esc");
                throw new StopException("No hay módulos de Enkephalin para reclamar la Mirror Dungeon (las recompensas quedan pendientes)");
            }
            Game.GuardPurchasePopup(bot);
            // "Claim the rewards?" Cancel / ✓ Confirm
            if (bot.WaitFor("ConfirmInvert", 3)) bot.ClickStable("ConfirmInvert");
            Game.WaitConnecting(bot, 30);
            return "claimed";
        }

        bool End()
        {
            Log.Info("  ¡Mirror Dungeon completada! Recompensas: " + StepConfig.RewardModeText(cfg.EffectiveRewardMode));
            bot.Report("Recompensas de la Mirror Dungeon");
            for (int attempt = 0; attempt < 25; attempt++)
            {
                bot.Invalidate();
                if (bot.Has("out_of_fuel"))
                {
                    bot.DebugShot("out_of_fuel");
                    throw new StopException("Sin Enkephalin para reclamar la recompensa de la Mirror Dungeon");
                }
                if (bot.Has("victory"))
                {
                    bot.Click(1693, 841);
                    bot.MoveTo(1710, 982);
                    bot.Sleep(800);
                    continue;
                }
                if (RewardPopupVisible())
                {
                    HandleRewardPopup();
                    continue;
                }
                if (bot.Has("Claim"))
                {
                    // "Claim Rewards" on the Exploration Complete screen opens the reward popup.
                    // One click and wait: clicking again behind the popup closes it.
                    bot.Click(bot.Find("Claim").Value.Center);
                    bot.WaitUntil(RewardPopupVisible, 5, null, 0.2);
                    continue;
                }
                if (bot.Has("ClaimInvert"))
                {
                    // older popup layout
                    HandleBonus(cfg.EffectiveRewardMode == "bonus" || cfg.EffectiveRewardMode == "bonusclaim");
                    var cb = bot.FindStable("ClaimInvert"); if (!cb.HasValue) continue; var c = cb.Value.Center;
                    bot.ClickVerify(c, () => bot.Has("ConfirmInvert") || bot.Has("out_of_fuel"), 3, 3);
                    continue;
                }
                if (bot.Has("ConfirmInvert"))
                {
                    var cb = bot.FindStable("ConfirmInvert"); if (!cb.HasValue) continue; var c = cb.Value.Center;
                    bot.ClickVerify(c, () => bot.Has("Confirm.0") || bot.Has("loading"), 3, 4);
                    continue;
                }
                if (bot.Has("Confirm.0") || bot.Has("Confirm"))
                {
                    bot.WaitWhile(() => !bot.Has("loading"), 20, () =>
                    { if (bot.Has("Confirm.0") || bot.Has("Confirm")) bot.Press("space"); }, 0.3);
                    Game.WaitLoading(bot, 60);
                    continue;
                }
                if (bot.Has("Drive")) { Log.Info("  de vuelta en el lobby"); return true; }
                Game.WaitLoading(bot, 10);
                bot.Sleep(1000);
            }
            return bot.WaitFor("Drive", 10);
        }

        void HandleBonus(bool useBonus)
        {
            bot.Sleep(500);
            if (useBonus) return; // the game ticks the weekly bonus by default
            // the game ticks the weekly bonus by default; untick it so no modules are spent
            Func<bool> gone = () =>
            {
                if (Hard) return !bot.Has("bonus", Assets.Region("hardbonus"), Look.Color(0.9)) && bot.Has("bonus_off", Assets.Region("hardbonus"), Look.Color(0.7));
                return !bot.Has("bonus", Look.Color(0.9)) && bot.Has("bonus_off", Look.Color(0.7));
            };
            if (gone()) return;
            bot.WaitWhile(() => !gone(), 6, () =>
            {
                var r = Hard ? Assets.Region("hardbonus") : Assets.Region("bonus");
                bot.ClickIf("bonus", r, Look.Color(0.9));
                bot.MoveTo(900 + new Random().Next(-100, 100), 460);
            }, 0.6);
        }

        void Fail()
        {
            Log.Warn("  Mirror Dungeon perdida: abandonando con recompensas parciales");
            for (int attempt = 0; attempt < 20; attempt++)
            {
                bot.Invalidate();
                if (bot.Has("defeat")) { bot.Click(1693, 841); bot.MoveTo(1710, 982); bot.Sleep(800); continue; }
                if (bot.Has("Claim")) { bot.ClickThen("Claim", "GiveUp", 3, 3); continue; }
                if (bot.Has("GiveUp")) { bot.ClickThen("GiveUp", "ConfirmInvert", 3, 3); continue; }
                if (bot.Has("ConfirmInvert")) { bot.ClickStable("ConfirmInvert"); Game.WaitLoading(bot, 60); continue; }
                if (bot.Has("loading")) { Game.WaitLoading(bot, 60); continue; }
                if (bot.Has("Drive")) return;
                bot.Sleep(1000);
            }
        }

        // ================= packs =================
        bool Pack()
        {
            if (!bot.Has("PackChoice")) return false;
            Floor = ReadFloor(Floor);
            if (Floor == 6 || Floor == 11) bot.Sleep(2000);
            bot.Report("Piso " + Floor + ": eligiendo pack");
            Log.Info("  Piso " + Floor);

            if (Floor <= 5 && Assets.Has("hardDifficulty"))
            {
                bool hardOn = bot.Has("hardDifficulty");
                if (hardOn != Hard) { bot.Click(1349, 64); bot.Sleep(700); }
            }
            bot.MoveTo(1617, 62);
            bot.Sleep(200);

            int cards = 5;
            Box? pull = null;
            bot.WaitUntil(() => (pull = bot.Find("PackPull")).HasValue, 4, null, 0.2);
            if (pull.HasValue) cards = 5 - Math.Min(Math.Max(pull.Value.Center.X - 21, 1) / 157, 2);
            int offset = (5 - cards) * 161;
            var regions = Enumerable.Range(0, cards).Select(i => new Rect(182 + offset + 322 * i, 280, 291, 624)).ToList();
            int refreshes = 1 + graces[2] + (graces[2] > 0 ? 1 : 0);
            packRefreshUsed = 0;

            for (int pass = 0; pass <= refreshes; pass++)
            {
                bot.Sleep(250);
                bool lastChance = pass == refreshes;
                int idx = ChoosePack(regions, lastChance);
                if (idx >= 0)
                {
                    var r = regions[idx];
                    var rnd = new Random();
                    int x = r.X + r.W / 2 + rnd.Next(-40, 41), y = r.Y + r.H / 2 + rnd.Next(-175, 176);
                    bot.Drag(x, y, x, y + 300, 310);
                    break;
                }
                // refresh the offer
                bot.Click(1617, 62);
                packRefreshUsed++;
                bot.Sleep(2000);
            }
            bot.WaitWhile(() => bot.Has("PackChoice"), 20, null, 0.1);
            if (Floor != 1) MoveAnimation = true;
            else bot.Sleep(500);
            return true;
        }

        // Reads pack names with OCR and applies prefer/avoid. -1 = refresh.
        Dictionary<int, string> ReadPackNames(List<Rect> regions)
        {
            var names = new Dictionary<int, string>();
            foreach (var line in bot.Read(new Rect(161, 630, 1632, 140), 1.5))
            {
                int idx = regions.FindIndex(r => line.Box.Center.X > r.X && line.Box.Center.X < r.X + r.W);
                if (idx < 0) continue;
                string known = MatchPack(line.Text);
                string val = known ?? line.Text;
                string prev;
                if (names.TryGetValue(idx, out prev)) names[idx] = known != null ? known : prev + " " + line.Text;
                else names[idx] = val;
            }
            return names;
        }

        int ChoosePack(List<Rect> regions, bool lastChance)
        {
            // the cards slide in: read until two reads agree (or every card has a name)
            var names = ReadPackNames(regions);
            for (int i = 0; i < 4 && names.Count < regions.Count; i++)
            {
                bot.Sleep(450);
                bot.Invalidate();
                var again = ReadPackNames(regions);
                bool stable = again.Count == names.Count && again.All(kv => names.ContainsKey(kv.Key) && names[kv.Key] == kv.Value);
                if (again.Count >= names.Count) names = again;
                if (stable) break;
            }
            Log.Info("  packs: " + string.Join(" | ", names.OrderBy(k => k.Key).Select(k => k.Value)));
            Func<string, string, bool> same = (a, b) => Text.Similarity(a, b) >= 0.8;
            foreach (var want in prefer)
            {
                foreach (var kv in names.OrderBy(k => k.Key))
                    if (same(kv.Value, want) && !avoid.Any(a => same(kv.Value, a)))
                    {
                        Log.Info("  → pack preferido: " + kv.Value);
                        lastFloorPack = kv.Value;
                        return kv.Key;
                    }
            }
            // recognised packs first, then the ones whose title could not be read properly
            var ok = names.Where(kv => !avoid.Any(a => same(kv.Value, a)))
                .OrderBy(kv => MdData.Packs.ContainsKey(kv.Value) ? 0 : 1).ThenBy(kv => kv.Key).ToList();
            // a card with no readable name is still a valid choice
            var unread = Enumerable.Range(0, regions.Count).Where(i => !names.ContainsKey(i)).ToList();
            if (ok.Count > 0)
            {
                Log.Info("  → pack: " + ok[0].Value);
                lastFloorPack = ok[0].Value;
                return ok[0].Key;
            }
            if (unread.Count > 0 && (lastChance || names.Count == 0)) { Log.Info("  → pack sin nombre legible (carta " + (unread[0] + 1) + ")"); return unread[0]; }
            if (!lastChance) { Log.Info("  todos los packs están en la lista a evitar: refresco"); return -1; }
            int pick = regions.Count > 1 ? 1 : 0;
            Log.Info("  → no queda otra: " + (names.ContainsKey(pick) ? names[pick] : "carta " + (pick + 1)));
            return pick;
        }

        // Known pack for an OCR'd title. Whole-name similarity first; then distinctive words, because the
        // stylized titles often come out half garbled ("ON TI-E Express" = Murder on the WARP Express).
        public static string MatchPack(string text)
        {
            string best = null;
            double bs = 0.8;
            foreach (var name in MdData.Packs.Keys)
            {
                double s = Text.Similarity(text, name);
                if (s > bs) { bs = s; best = name; }
            }
            if (best != null) return best;
            var words = text.Split(' ', '-', '\'', '.', ',', ':', '\\', '/')
                .Select(Text.Norm).Where(w => w.Length >= 5 && !CommonWords.Contains(w)).ToList();
            if (words.Count == 0) return null;
            int top = 0;
            var tops = new List<string>();
            foreach (var name in MdData.Packs.Keys)
            {
                string n = Text.Norm(name);
                int hits = words.Count(w => n.Contains(w) || Text.ContainsScore(n, w) >= 0.8);
                if (hits > top) { top = hits; tops.Clear(); tops.Add(name); }
                else if (hits == top && hits > 0) tops.Add(name);
            }
            return top > 0 && tops.Count == 1 ? tops[0] : null;
        }

        // Words too common in pack titles to identify one.
        static readonly HashSet<string> CommonWords = new HashSet<string> { "emotional", "thing", "things", "world" };

        int ReadFloor(int current)
        {
            int assumed = 0;
            double digitConf = 0;
            var reg = Assets.Region("lvl");
            for (int i = 1; i <= 5; i++)
            {
                string t = "lvl" + i;
                if (!Assets.Has(t)) continue;
                int n = bot.FindAll(t, reg, new Look { Conf = 0.95, Nms = 5 }).Count;
                if (n == 1)
                {
                    if (i != 1)
                    {
                        double c = bot.Score(t, reg);
                        if (c < digitConf) continue;
                        digitConf = c;
                        if (assumed != 1) assumed /= 10;
                    }
                    assumed = assumed * 10 + i;
                }
                else if (n == 2) { assumed = 11; break; }
            }
            if (assumed >= 1 && assumed <= 5) return assumed;
            if (current + 1 <= 5) return current + 1;
            return current;
        }

        // ================= battle =================
        static readonly string[] ExitIf = { "loading", "Move", "EGObin", "encounterreward", "PackChoice" };

        bool Fight()
        {
            bool toBattle = bot.Has("TOBATTLE");
            bool inBattle = bot.Has("winrate", Look.Color(0.9)) || bot.Has("pause");
            if (!toBattle && !inBattle) return false;
            if (toBattle)
            {
                bot.Report("Piso " + Floor + ": preparando combate");
                Log.Info("  combate (piso " + Floor + ")");
                if (!SelectSinners()) return false;
            }
            int retries = 0;
            // House of Spiders (Charge-Grinder's Arayashu): the first turns everyone defends/evades while Ryōshū's
            // allies fall (Spiderweb Entangled in Red stacks Offense/Defense levels per defeated ally), then Win Rate.
            Func<int, bool> plan = null;
            if (cfg.HosMode)
            {
                int alive = Math.Max(0, SelectedCount - Dead);
                int maxDefense = alive <= 1 ? 0 : Math.Min((alive + (Dead == 0 ? 1 : 0)) / 2, 5);
                if (maxDefense > 0) Log.Info("  Ryōshū (House of Spiders): " + maxDefense + " turno(s) defendiendo");
                plan = turn => turn < maxDefense && Game.DefenseTurn(bot);
            }
            Game.FightWinrate(bot, false, () => ExitIf.Any(k => bot.Has(k)), 60, () =>
            {
                retries++;
                if (retries >= 3)
                {
                    Log.Warn("  combate imposible tras 3 intentos: termino el combate");
                    bot.WaitUntil(() => bot.Has("Confirm_retry", Assets.Region("Confirm_retry"), Look.Gray(0.9).With(Method.SqDiffNormed)), 3, () => bot.Click(1200, 670), 1);
                    bot.Press("space");
                    Game.WaitLoading(bot, 60);
                    return false;
                }
                Log.Info("  reintentando el combate (" + (retries + 1) + ")");
                bot.WaitUntil(() => bot.Has("Confirm_retry", Assets.Region("Confirm_retry"), Look.Gray(0.9).With(Method.SqDiffNormed)), 3, () => bot.Click(1200, 530), 1);
                bot.Press("space");
                Game.WaitLoading(bot, 60);
                return true;
            }, plan);
            return true;
        }

        // Pre-battle formation inside the dungeon (port of Charge-Grinder's select()).
        bool SelectSinners()
        {
            var p = GameWindowCursorInCards();
            if (p) bot.MoveTo(1560 + new Random().Next(0, 170), 250 + new Random().Next(0, 370));
            bot.Sleep(200);
            if (sinners.Count > 0)
            {
                var selected = bot.FindAll("selected", Rect.Full, Look.Gray(0.9)).Select(b => b.Center).ToList();
                var backup = bot.FindAll("backup", Rect.Full, Look.Gray(0.9)).Select(b => b.Center).ToList();
                int correct = 0, correctBack = 0, deathOffset = 0;
                var toClick = new List<Pt>();
                var regions = sinners.Select(n => Array.IndexOf(Assets.SinnerNames, n)).Where(i => i >= 0).Select(i => Assets.SinnerRect(i)).ToList();
                for (int i = 0; i < regions.Count; i++)
                {
                    var r = regions[i];
                    if (selected.Any(pt => r.Contains(pt)) && i < 7 + deathOffset) { correct++; continue; }
                    if (i > 5 + deathOffset && backup.Any(pt => r.Contains(pt))) { correctBack++; continue; }
                    if (bot.Frame.Crop(r).MeanSaturation() < 20) { deathOffset++; continue; }
                    toClick.Add(r.Center);
                }
                if (regions.Count > 0 && deathOffset == regions.Count)
                {
                    Log.Warn("  todos los sinners elegidos han caído: abandono");
                    bot.Press("esc"); bot.Sleep(500); bot.Press("esc"); bot.Sleep(500);
                    Forfeit();
                    return false;
                }
                if (selected.Count > correct || backup.Count > correctBack)
                {
                    bot.ClickVerify(new Pt(1713, 712), () => bot.Has("Confirm_alt"), 2, 2);
                    bot.Sleep(210);
                    bot.ClickIf("Confirm_alt");
                    bot.Sleep(500);
                    foreach (var r in regions) { bot.Click(r.Center); bot.Sleep(100); }
                }
                else foreach (var pt in toClick) { bot.Click(pt); bot.Sleep(100); }
            }
            else
            {
                // no fixed list: keep the game's selection but deploy at least cfg.Deploy (fallen sinners are skipped)
                Game.FillSinners(bot, cfg.Deploy);
                if (bot.FindAll("selected", new Rect(330, 200, 1230, 620), Look.Gray(0.9), 14).Count == 0 && AllFallen())
                {
                    Log.Warn("  no queda ningún sinner en pie: abandono");
                    bot.Press("esc"); bot.Sleep(500); bot.Press("esc"); bot.Sleep(500);
                    Forfeit();
                    return false;
                }
            }
            // to battle: space, or the button if the key did not work
            bot.Press("space");
            if (!bot.WaitFor("loading", 3))
            {
                bot.Click(1728, 884);
                if (!bot.WaitFor("loading", 4) && bot.Has("TOBATTLE"))
                {
                    bot.DebugShot("md_to_battle");
                    Log.Warn("  no empezó el combate desde la formación");
                }
            }
            Game.WaitLoading(bot, 60);
            return true;
        }

        bool AllFallen()
        {
            for (int i = 0; i < 12; i++)
                if (bot.Frame.Crop(Assets.SinnerRect(i)).MeanSaturation() >= 20) return false;
            return true;
        }

        static bool GameWindowCursorInCards()
        {
            Native.POINT c;
            Native.GetCursorPos(out c);
            var g = GameWindow.ToGame(c.X, c.Y);
            return g.X < 1560 && g.Y < 820;
        }

        // ================= rewards =================
        bool ConfirmPopup()
        {
            if (!bot.Has("Confirm")) return false;
            bot.Press("space");
            bot.Sleep(300);
            if (bot.Has("Confirm")) bot.Press("space");
            return true;
        }

        bool GrabCard()
        {
            if (!bot.Has("encounterreward")) return false;
            bot.MoveTo(1000, 900);
            bot.ClickIf("Cancel");
            bot.Sleep(1400);
            foreach (int i in cardOrder)
            {
                var c = bot.Find("card" + i, Assets.Region("Card"));
                if (!c.HasValue) continue;
                Log.Info("  carta de recompensa " + i);
                bot.ClickUntilChanged(c.Value.Center, Assets.Region("rewardCount!"), 2, 2);
                var conf = bot.Find("Confirm.1");
                if (conf.HasValue) bot.Click(conf.Value.Center);
                Game.WaitConnecting(bot, 20);
                bot.WaitWhile(() => bot.Has("encounterreward"), 10, () => { if (bot.Has("Confirm")) bot.Click(1255, 924); }, 0.2);
                return true;
            }
            return false;
        }

        // E.G.O gift choice: preferred keyword gifts, then the keyword icon with the highest tier, then any highest tier.
        bool GrabEgo()
        {
            if (!bot.Has("EGObin")) return false;
            bot.ClickIf("Cancel");
            bot.Sleep(800);
            bot.Report("Piso " + Floor + ": eligiendo regalo E.G.O");
            var egoReg = Assets.Region("EGO");
            var ownedX = bot.FindAll("Owned", Assets.Region("Owned"), Look.Color(0.9)).Select(b => b.X + b.W).ToList();
            var image = bot.Frame.Crop(egoReg);
            int cycle = 1;
            if (Hard && bot.Has("trials")) cycle = 2;
            else if (graces[9] > 0 || graces[5] > 0)
            {
                for (int i = 2; i <= 3; i++) if (bot.Has("select" + i, Assets.Region("selectCount"))) { cycle = i; break; }
            }
            for (int k = 0; k < cycle; k++)
            {
                image = PickGift(image, egoReg, ownedX);
                bot.Sleep(100);
            }
            bot.WaitWhile(() => bot.Has("EGObin"), 2, () => bot.Press("space"), 0.5);
            return true;
        }

        Img PickGift(Img image, Rect egoReg, List<int> ownedX)
        {
            Func<Pt, bool> notOwned = p => ownedX.All(x => Math.Abs(p.X - x) >= 200);
            var full = new Rect(0, 0, image.W, image.H);
            // 1) preferred gifts of the keyword
            foreach (var g in kw.Buy)
            {
                if (!Assets.Has(g)) continue;
                var b = bot.FindAll(g, full, new Look { Conf = 0.84, Rgb = true, Comp = 0.94 }, 1, image);
                if (b.Count > 0)
                {
                    var p = new Pt(b[0].Center.X + egoReg.X, b[0].Center.Y + egoReg.Y);
                    if (notOwned(p)) { Log.Info("  regalo: " + g); return Take(image, p, egoReg); }
                }
            }
            // 2) keyword icon, highest tier
            var withKw = Assets.Has(kw.Name) ? bot.FindAll(kw.Name, full, Look.Color(0.9), 10, image)
                .Select(b => new Pt(b.Center.X + egoReg.X, b.Center.Y + egoReg.Y)).Where(notOwned).ToList() : new List<Pt>();
            for (int tier = 4; tier >= 1; tier--)
            {
                foreach (var p in withKw)
                {
                    int lx = p.X - 106 - egoReg.X;
                    var tierCrop = image.Crop(new Rect(lx, 0, 66, 42));
                    if (tierCrop.W < 10) continue;
                    if (bot.FindAll("tier" + tier, new Rect(0, 0, tierCrop.W, tierCrop.H), Look.Color(0.9), 1, tierCrop).Count > 0)
                    {
                        Log.Info("  regalo " + kw.Name + " tier " + tier);
                        return Take(image, p, egoReg);
                    }
                }
            }
            // 3) any gift, highest tier
            for (int tier = 4; tier >= 1; tier--)
            {
                var boxes = bot.FindAll("tier" + tier, full, new Look { Conf = 0.85, Rgb = true, Method = Method.SqDiffNormed, Nms = 30 }, 10, image);
                foreach (var b in boxes)
                {
                    var p = new Pt(b.Center.X + egoReg.X, b.Center.Y + egoReg.Y);
                    if (!notOwned(p)) continue;
                    Log.Info("  regalo tier " + tier);
                    return Take(image, p, egoReg);
                }
            }
            if (withKw.Count > 0) return Take(image, withKw[0], egoReg);
            // nothing recognised: the first gift
            Log.Info("  regalo: el primero");
            return Take(image, new Pt(egoReg.X + 400, egoReg.Y + egoReg.H / 2), egoReg);
        }

        Img Take(Img image, Pt p, Rect egoReg)
        {
            bot.Click(p);
            var copy = image.Clone();
            copy.FillRect(new Rect(p.X - egoReg.X - 100, 0, 200, 110), 0);
            return copy;
        }

        // ================= shop =================
        static readonly Rect ShopLeaveArea = new Rect(1500, 880, 420, 180);

        bool Shop()
        {
            if (bot.ClickIf("return")) bot.Sleep(500);
            string super;
            if (bot.Has("shop")) super = "shop";
            else if (Hard && bot.Has("supershop")) super = "supershop";
            else return false;
            bot.Report("Piso " + Floor + ": tienda");
            if (bot.Has("connecting"))
            {
                // already leaving (the game talks to the server before the map comes back)
                Game.WaitConnecting(bot, 30);
                bot.Invalidate();
                if (!bot.Has(super)) return true;
            }
            bot.Sleep(200);
            if (bot.Has("Confirm"))
            {
                bot.Press("space");
                bot.WaitWhile(() => bot.Has("Confirm"), 2);
            }
            // House of Spiders: fallen allies stay fallen (that is the point of Spiderweb Entangled in Red)
            if (Hard && !cfg.SkipShop && !cfg.HosMode && Dead > 0) HealAll();
            if (!shopVisited)
            {
                shopVisited = true;
                shop.Visit(super);
                bot.Invalidate();
            }
            // leave the shop: "Leave" then "✓ Confirm" on the "Leave the shop?" popup
            var leave = bot.Find("shop_leave", ShopLeaveArea, Look.Gray(0.85));
            if (!leave.HasValue) return false; // a panel covers the button; the next pass handles it
            bot.ClickVerify(leave.Value.Center, () => bot.Has("ConfirmInvert"), 2, 3);
            bot.WaitWhile(() => bot.Has("ConfirmInvert"), 8, () =>
            {
                // the popup slides down on chains: click only once it has stopped
                if (!bot.ClickStable("ConfirmInvert")) bot.Press("space");
            }, 1);
            // leaving can take a few seconds of "CONNECTING"
            Game.WaitConnecting(bot, 30);
            bool left = bot.WaitWhile(() => bot.Has(super), 10);
            if (left) shopVisited = false;
            Log.Info(left ? "  tienda: salgo" : "  tienda: no conseguí salir, reintento");
            return true;
        }

        void HealAll()
        {
            try
            {
                bot.ClickVerify(new Pt(293, 705), () => bot.Has("return"), 2, 3);
                bot.Click(1545, 500);
                Game.WaitConnecting(bot, 10);
                bot.Sleep(200);
            }
            finally
            {
                bot.ClickIf("return");
                bot.Sleep(300);
            }
        }
    }
}
