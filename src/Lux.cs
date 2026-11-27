using System;
using System.Collections.Generic;
using System.Linq;

namespace Mephisto
{
    // Thread and EXP Luxcavation with the "Consecutive Battle xN" system (one fight, N times the rewards and cost).
    public static class Lux
    {
        static readonly Pt ExpTab = new Pt(215, 395);
        static readonly Pt ThreadTab = new Pt(215, 497);
        static readonly Rect ThreadCards = new Rect(380, 650, 1500, 150);
        static readonly Rect LevelRows = new Rect(600, 330, 720, 480);
        static readonly Rect LevelEnters = new Rect(1140, 320, 190, 490);
        static readonly Rect ExpLabels = new Rect(380, 330, 1520, 80);
        static readonly Rect ExpEnters = new Rect(417, 667, 1428, 95);

        // ---------------- Thread ----------------
        public static string RunThread(Bot bot, StepConfig s)
        {
            int total = Math.Max(1, s.Count), done = 0;
            int per = Math.Max(1, Math.Min(10, s.PerEntry <= 0 ? 10 : s.PerEntry));
            while (done < total)
            {
                int batch = Math.Min(per, total - done);
                bot.Report("Thread " + done + "/" + total + " → entrando ×" + batch);
                Game.GoToLux(bot);
                OpenTab(bot, true);
                batch = Affordable(bot, batch, s.SkipBattle ? 4 : 2);
                if (batch == 0) return done > 0 ? done + " recompensas de Hilo (sin módulos para más)" : "saltado: no hay módulos suficientes";

                var enter = FindThreadEnter(bot);
                if (!enter.HasValue)
                {
                    // today's card may be further right
                    for (int i = 0; i < 2 && !enter.HasValue; i++)
                    {
                        bot.Click(1850, 537);
                        bot.Sleep(900);
                        enter = FindThreadEnter(bot);
                    }
                }
                if (!enter.HasValue) throw new InvalidOperationException("No hay ninguna Luxcavation de Hilo abierta hoy");

                Pt target = enter.Value.Center;
                if (s.SkipBattle) target = new Pt(target.X, target.Y + 50); // "Skip Battle" sits right below "Enter"
                if (!bot.ClickVerify(target, () => bot.Has("level_select", new Rect(760, 140, 400, 90)), 2, 4))
                {
                    Game.GuardPurchasePopup(bot);
                    throw new InvalidOperationException("No se abrió la selección de nivel");
                }
                bot.Sleep(500);

                var label = bot.Find("consec_label2", new Rect(700, 230, 560, 90), Look.Gray(0.85));
                if (label.HasValue) Game.SetConsecutive(bot, label.Value, batch);
                else if (batch > 1)
                {
                    Log.Warn("  no encuentro el selector de combates consecutivos; se hará ×1");
                    batch = 1;
                }

                int level;
                try { level = ChooseThreadLevel(bot, s.Level); }
                catch (InvalidOperationException e)
                {
                    if (s.Level == 0 || !bot.Has("level_select", new Rect(760, 140, 400, 90))) throw;
                    Log.Warn("  " + e.Message + ": uso el nivel más alto disponible");
                    level = ChooseThreadLevel(bot, 0);
                }
                Log.Info("  Thread Lv" + (level > 0 ? level.ToString() : "?") + " ×" + batch);

                bool win = s.SkipBattle ? FinishSkip(bot) : FightFromFormation(bot, s);
                if (!win) throw new InvalidOperationException("Derrota en la Luxcavation de Hilo" + (done > 0 ? " (hechos " + done + ")" : ""));
                done += batch;
                Log.Info("  Thread: " + done + "/" + total);
            }
            return done + " recompensas de Hilo";
        }

        internal static Box? FindThreadEnter(Bot bot)
        {
            // the open card has a bright Enter button; closed days are grey (told apart by SQDIFF in color)
            return bot.Find("thread_enter_on", ThreadCards, Look.Color(0.9).With(Method.SqDiffNormed));
        }

        // Clicks the Enter of the wanted level (0 = highest available). Returns the level chosen.
        static int ChooseThreadLevel(Bot bot, int wanted)
        {
            bot.MoveTo(960, 600);
            if (wanted == 0)
            {
                bot.Scroll(-10);
                bot.Sleep(600);
            }
            for (int pass = 0; pass < 4; pass++)
            {
                var rows = ReadLevelRows(bot);
                Tuple<int, Pt> pick = null;
                if (wanted == 0)
                {
                    if (rows.Count > 0) pick = rows.OrderBy(r => r.Item1 < 0 ? -1 : 1).ThenBy(r => r.Item2.Y).Last();
                }
                else pick = rows.FirstOrDefault(r => r.Item1 == wanted);
                if (pick != null)
                {
                    // a single click: this button spends modules, never click it twice blindly
                    bot.Click(pick.Item2);
                    if (!bot.WaitUntil(() => !bot.Has("level_select", new Rect(760, 140, 400, 90)), 6, null, 0.2))
                    {
                        Game.GuardPurchasePopup(bot);
                        throw new InvalidOperationException("El botón Enter del nivel no respondió");
                    }
                    return pick.Item1;
                }
                // wanted level not visible: scroll towards it
                int minSeen = rows.Where(r => r.Item1 > 0).Select(r => r.Item1).DefaultIfEmpty(0).Min();
                bot.MoveTo(960, 600);
                bot.Scroll(wanted > 0 && wanted < minSeen ? 5 : -5);
                bot.Sleep(600);
            }
            throw new InvalidOperationException("No encuentro el nivel " + (wanted == 0 ? "máximo" : "Lv" + wanted) + " (¿bloqueado?)");
        }

        // (level, enter button center) for each visible row; level -1 when unreadable.
        internal static List<Tuple<int, Pt>> ReadLevelRows(Bot bot)
        {
            var enters = bot.FindAll("EnterSmall", LevelEnters, Look.Gray(0.88));
            var lines = bot.Read(LevelRows, 2.0).Where(l => Text.Norm(l.Text).StartsWith("difficulty")).ToList();
            var rows = new List<Tuple<int, Pt>>();
            foreach (var e in enters)
            {
                int lv = -1;
                foreach (var l in lines)
                {
                    if (Math.Abs(l.Box.Center.Y - e.Center.Y) > 45) continue;
                    string t = l.Text;
                    int k = t.ToLowerInvariant().LastIndexOf("lv");
                    lv = Text.ParseNumber(k >= 0 ? t.Substring(k + 2) : t);
                }
                if (lv > 0 && lv % 10 != 0) lv = -1;
                rows.Add(Tuple.Create(lv, e.Center));
            }
            // rows go up by 10: take the offset most rows agree on, which also fixes misread digits
            // ("Lv40" sometimes reads as "Lvlo" = 10)
            var votes = new Dictionary<int, int>();
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Item1 <= 0) continue;
                int b = rows[i].Item1 - 10 * i;
                int n;
                votes.TryGetValue(b, out n);
                votes[b] = n + 1;
            }
            if (votes.Count > 0)
            {
                int best = votes.OrderByDescending(kv => kv.Value).ThenByDescending(kv => kv.Key).First().Key;
                for (int i = 0; i < rows.Count; i++) rows[i] = Tuple.Create(best + 10 * i, rows[i].Item2);
            }
            return rows;
        }

        // ---------------- EXP ----------------
        public static string RunExp(Bot bot, StepConfig s)
        {
            int total = Math.Max(1, s.Count), done = 0;
            int per = Math.Max(1, Math.Min(10, s.PerEntry <= 0 ? 10 : s.PerEntry));
            while (done < total)
            {
                int batch = Math.Min(per, total - done);
                bot.Report("EXP " + done + "/" + total + " → entrando ×" + batch);
                Game.GoToLux(bot);
                OpenTab(bot, false);
                batch = Affordable(bot, batch, (s.Level > 0 && s.Level <= 3 ? 2 : 3) * (s.SkipBattle ? 2 : 1));
                if (batch == 0) return done > 0 ? done + " recompensas de EXP (sin módulos para más)" : "saltado: no hay módulos suficientes";

                Box label; Box enter; int stage;
                try { FindExpStage(bot, s.Level, out label, out enter, out stage); }
                catch (InvalidOperationException e)
                {
                    if (s.Level == 0) throw;
                    Log.Warn("  " + e.Message + ": uso la etapa más alta disponible");
                    FindExpStage(bot, 0, out label, out enter, out stage);
                }
                Game.SetConsecutive(bot, label, batch);
                Log.Info("  EXP " + (stage > 0 ? "etapa " + stage : "etapa máxima") + " ×" + batch);

                Pt target = enter.Center;
                if (s.SkipBattle) target = new Pt(target.X, target.Y + 52);
                bot.Click(target);
                bot.Sleep(1500);
                bool win = s.SkipBattle ? FinishSkip(bot) : FightFromFormation(bot, s);
                if (!win) throw new InvalidOperationException("Derrota en la Luxcavation de EXP" + (done > 0 ? " (hechos " + done + ")" : ""));
                done += batch;
                Log.Info("  EXP: " + done + "/" + total);
            }
            return done + " recompensas de EXP";
        }

        static void FindExpStage(Bot bot, int wanted, out Box label, out Box enter, out int stage)
        {
            for (int pass = 0; pass < 5; pass++)
            {
                if (pass == 0 && wanted == 0)
                {
                    // make sure the newest stages are in view
                    bot.Drag(1500, 600, 700, 600, 400);
                    bot.Sleep(700);
                }
                var labels = bot.FindAll("consec_label", ExpLabels, Look.Gray(0.85));
                var enters = bot.FindAll("EnterDoor", ExpEnters, Look.Color(0.85));
                if (labels.Count > 0 && enters.Count > 0)
                {
                    labels.Sort((a, b) => a.X.CompareTo(b.X));
                    var cards = new List<Tuple<Box, Box, int>>();
                    foreach (var l in labels)
                    {
                        var e = enters.OrderBy(x => Math.Abs(x.Center.X - (l.X + 75))).First();
                        if (Math.Abs(e.Center.X - (l.X + 75)) > 160) continue;
                        cards.Add(Tuple.Create(l, e, StageNumber(bot, l)));
                    }
                    // stages are consecutive left to right: fill unreadable numbers from a readable neighbour
                    int known = cards.FindIndex(c => c.Item3 > 0);
                    if (known >= 0)
                        for (int i = 0; i < cards.Count; i++)
                            if (cards[i].Item3 <= 0) cards[i] = Tuple.Create(cards[i].Item1, cards[i].Item2, cards[known].Item3 + (i - known));
                    if (cards.Count > 0)
                    {
                        Tuple<Box, Box, int> pick = null;
                        if (wanted == 0) pick = cards.Last();
                        else pick = cards.FirstOrDefault(c => c.Item3 == wanted);
                        if (pick != null)
                        {
                            label = pick.Item1; enter = pick.Item2; stage = pick.Item3;
                            return;
                        }
                        // scroll towards the wanted stage
                        int seenMin = cards.Where(c => c.Item3 > 0).Select(c => c.Item3).DefaultIfEmpty(99).Min();
                        if (wanted < seenMin) bot.Drag(600, 600, 1500, 600, 400);
                        else bot.Drag(1500, 600, 700, 600, 400);
                        bot.Sleep(700);
                        continue;
                    }
                }
                bot.Sleep(600);
            }
            throw new InvalidOperationException("No encuentro la etapa de EXP " + (wanted == 0 ? "máxima" : wanted.ToString()));
        }

        // Stage number from the card title ("EXP Luxcavation #10 (Pierce)", a scrolling marquee).
        internal static int StageNumber(Bot bot, Box label)
        {
            var region = new Rect(label.X - 80, label.Y - 100, 360, 70);
            for (int i = 0; i < 3; i++)
            {
                string t = bot.ReadText(region, 2.0);
                int k = t.IndexOf('#');
                if (k >= 0)
                {
                    int n = Text.FirstInt(t.Substring(k));
                    if (n > 0 && n < 40) return n;
                }
                bot.Sleep(350);
                bot.Invalidate();
            }
            return -1;
        }

        // ---------------- shared ----------------
        // How many of `wanted` battles the modules on screen pay for (wanted if the count is unreadable).
        static int Affordable(Bot bot, int wanted, int costEach)
        {
            int modules = Enkephalin.ReadModules(bot);
            if (modules < 0) return wanted;
            int can = Math.Min(wanted, modules / Math.Max(1, costEach));
            if (can < wanted) Log.Warn("  solo hay " + modules + " módulos: " + (can == 0 ? "no llega para ninguno" : "hago " + can + " en vez de " + wanted));
            return can;
        }

        static void OpenTab(Bot bot, bool thread)
        {
            Func<bool> ok = () => thread ? bot.Has("lux_daily_bonus", new Rect(700, 25, 330, 70), Look.Gray(0.85))
                                         : bot.FindAll("consec_label", ExpLabels, Look.Gray(0.85), 3).Count > 0;
            if (ok()) return;
            if (!bot.ClickVerify(thread ? ThreadTab : ExpTab, ok, 3, 4))
                throw new InvalidOperationException("No se abrió la pestaña " + (thread ? "Thread" : "EXP"));
            bot.Sleep(500);
        }

        static bool FightFromFormation(Bot bot, StepConfig s)
        {
            if (!bot.WaitFor("TOBATTLE", 10))
            {
                Game.GuardPurchasePopup(bot);
                bot.DebugShot("no_formation");
                throw new InvalidOperationException("No apareció la pantalla de formación");
            }
            bot.Sleep(600);
            Game.SelectTeam(bot, s.Team);
            var chosen = MdData.SplitNames(s.Sinners);
            if (chosen.Count > 0) Game.SelectSinners(bot, chosen);
            else Game.FillSinners(bot, s.Deploy);
            var tb = bot.Find("TOBATTLE");
            if (!tb.HasValue) throw new InvalidOperationException("No encuentro el botón To Battle");
            bot.Click(tb.Value.Center);
            if (!bot.WaitUntil(() => !bot.Has("TOBATTLE"), 6, null, 0.2))
            {
                // no purchase popup and still on the formation: the click was lost, try once more
                Game.GuardPurchasePopup(bot);
                bot.Click(tb.Value.Center);
                if (!bot.WaitUntil(() => !bot.Has("TOBATTLE"), 6, null, 0.2))
                {
                    Game.GuardPurchasePopup(bot);
                    bot.DebugShot("to_battle");
                    throw new InvalidOperationException("No empezó el combate (¿hay sinners seleccionados en el equipo?)");
                }
            }
            Game.GuardPurchasePopup(bot);
            return Game.FightWinrate(bot, true, () => bot.Has("Exp"));
        }

        // "Skip Battle": no fight, the game shows the results (possibly after a confirmation popup).
        static bool FinishSkip(Bot bot)
        {
            Game.GuardPurchasePopup(bot);
            for (int i = 0; i < 40; i++)
            {
                bot.Invalidate();
                if (bot.Has("victory")) { bot.Sleep(800); Game.ConfirmResults(bot); return true; }
                if (bot.Has("Exp") && i > 6) return true;
                var c = bot.FindText(new Rect(560, 560, 800, 340), "Confirm", 0.8);
                if (c != null) { bot.Click(c.Box.Center); bot.Sleep(1200); continue; }
                Game.WaitConnecting(bot, 10);
                bot.Sleep(500);
            }
            bot.DebugShot("skip_unknown");
            throw new InvalidOperationException("No reconozco el resultado de \"Skip Battle\"");
        }
    }
}
