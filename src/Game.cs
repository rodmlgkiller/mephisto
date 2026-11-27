using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Mephisto
{
    public enum Screen { Unknown, Lobby, Drive, Lux, LevelSelect, Formation, Battle, Victory, Defeat, MdEntry, Loading, Connecting }

    // Shared game knowledge: screen detection, navigation, popups, teams, battles.
    public static class Game
    {
        public static readonly Rect BackArrow = new Rect(40, 20, 240, 110);
        public static readonly Rect TeamList = new Rect(110, 440, 180, 370);
        public static readonly Rect TeamName = new Rect(330, 165, 380, 45);

        // ---------------- screen detection ----------------
        public static Screen Identify(Bot bot)
        {
            if (bot.Has("connecting")) return Screen.Connecting;
            if (bot.Has("loading")) return Screen.Loading;
            if (bot.Has("victory")) return Screen.Victory;
            if (bot.Has("defeat")) return Screen.Defeat;
            if (bot.Has("winrate") || bot.Has("pause", Look.Gray(0.9))) return Screen.Battle;
            if (bot.Has("TOBATTLE")) return Screen.Formation;
            if (bot.Has("level_select", new Rect(760, 140, 400, 90))) return Screen.LevelSelect;
            if (bot.Has("Exp")) return Screen.Lux;
            if (bot.Has("Start", Look.Gray(0.88)) && bot.Has("lux_back", BackArrow, Look.Gray(0.8))) return Screen.MdEntry;
            if (AtDrive(bot)) return Screen.Drive;
            if (bot.Has("Drive")) return Screen.Lobby;
            return Screen.Unknown;
        }

        // Drive menu buttons. Since the 2026-11 update they are lower (an event panel on the left, then
        // "Under construction" / "Schemacraft" below Mirror Dungeons); 2026-11-26 the Mirror Dungeons text went to two
        // lines (drive_md2). Every known look is tried, the old tall layout ("Lux"/"MD") too in case it comes back.
        public static Box? DriveLux(Bot bot) { return bot.Find("drive_lux") ?? bot.Find("Lux"); }
        public static Box? DriveMd(Bot bot) { return bot.Find("drive_md2") ?? bot.Find("drive_md") ?? bot.Find("MD"); }
        // Either button is enough: when one changes look, the steps that use the other one keep working.
        public static bool AtDrive(Bot bot) { return DriveLux(bot).HasValue || DriveMd(bot).HasValue; }

        public static void WaitLoading(Bot bot, double timeoutSec = 60)
        {
            // Charge-Grinder's loading_halt + connection()
            bot.WaitUntil(() => bot.Has("loading") || bot.Has("connecting"), 1.5, null, 0.1);
            bot.WaitWhile(() => bot.Has("loading") || bot.Has("connecting"), timeoutSec, null, 0.3);
        }

        public static void WaitConnecting(Bot bot, double timeoutSec = 60)
        {
            bot.WaitWhile(() => bot.Has("connecting"), timeoutSec, null, 0.3);
        }

        // Server error / effect popups that can appear anywhere.
        public static bool HandleCommonPopups(Bot bot)
        {
            if (bot.Has("ServerError"))
            {
                Log.Warn("Error de servidor: reintentando");
                for (int i = 0; i < 3 && bot.Has("ServerError"); i++)
                {
                    bot.Sleep(6000);
                    bot.Click(1100, 700);
                    bot.Sleep(1000);
                }
                bot.Sleep(5000);
                bot.ClickIf("ServerError");
                return true;
            }
            if (bot.Has("EventEffect"))
            {
                bot.Click(773, 521);
                bot.Sleep(200);
                bot.Click(967, 774);
                return true;
            }
            return false;
        }

        // ---------------- navigation ----------------
        // Gets to the Drive menu (Luxcavation / Mirror Dungeons) from the lobby or any sub screen.
        public static void GoToDrive(Bot bot)
        {
            int unknown = 0, driveTries = 0;
            for (int attempt = 0; attempt < 25; attempt++)
            {
                bot.Invalidate();
                // the Dark UI style: switch it (Settings.FixUiStyle) or stop with an explanation
                if (UiStyle.IsDark(bot)) { UiStyle.Check(bot); continue; }
                var s = Identify(bot);
                bot.Report("Navegando: " + s);
                switch (s)
                {
                    case Screen.Drive:
                        return;
                    case Screen.Lobby:
                        if (bot.ClickVerify(bot.Find("Drive").Value.Center, () => AtDrive(bot), 2, 4)) break;
                        // the Drive tab opens but none of its buttons is recognised: a game update changed them
                        if (++driveTries >= 2)
                        {
                            bot.DebugShot("drive_unknown");
                            throw new InvalidOperationException("No reconozco los botones del menú Drive (Luxcavation / Mirror Dungeons): " +
                                "probablemente una actualización del juego los ha cambiado (captura en la carpeta debug)");
                        }
                        break;
                    case Screen.Lux:
                    case Screen.MdEntry:
                    case Screen.Formation:
                        ClickBack(bot);
                        break;
                    case Screen.LevelSelect:
                        bot.Press("esc");
                        bot.Sleep(800);
                        break;
                    case Screen.Victory:
                        ConfirmResults(bot);
                        break;
                    case Screen.Defeat:
                        ConfirmResults(bot);
                        break;
                    case Screen.Battle:
                        throw new InvalidOperationException("Hay un combate en curso; termínalo antes de empezar");
                    case Screen.Loading:
                    case Screen.Connecting:
                        WaitLoading(bot);
                        break;
                    default:
                        if (HandleCommonPopups(bot)) break;
                        unknown++;
                        if (unknown == 1) bot.DebugShot("nav_unknown");
                        if (unknown > 12) throw new InvalidOperationException("No reconozco la pantalla actual del juego (ver carpeta debug)");
                        // a popup or an unknown sub menu: Esc usually closes it
                        bot.Press("esc");
                        bot.Sleep(900);
                        break;
                }
            }
            throw new InvalidOperationException("No se pudo llegar al menú Drive");
        }

        public static void ClickBack(Bot bot)
        {
            var b = bot.Find("lux_back", BackArrow, Look.Gray(0.8));
            if (b.HasValue) bot.ClickUntilChanged(b.Value.Center, new Rect(0, 120, 1920, 800), 2, 3);
            else bot.Press("esc");
            bot.Sleep(600);
        }

        public static void GoToLux(Bot bot)
        {
            if (Identify(bot) == Screen.Lux) return;
            GoToDrive(bot);
            var lux = DriveLux(bot);
            if (!lux.HasValue) throw new InvalidOperationException("No encuentro el botón de Luxcavation");
            if (!bot.ClickVerify(lux.Value.Center, () => bot.Has("Exp"), 3, 5))
                throw new InvalidOperationException("No se abrió Luxcavation");
            bot.Sleep(600);
        }

        // ---------------- results screens ----------------
        public static void ConfirmResults(Bot bot)
        {
            // Victory/defeat panel: "Confirm" bottom right
            var line = bot.FindText(new Rect(1540, 790, 340, 140), "Confirm", 0.75);
            Pt p = line != null ? line.Box.Center : new Pt(1690, 855);
            bot.ClickVerify(p, () => !bot.Has("victory") && !bot.Has("defeat"), 3, 4);
            WaitLoading(bot, 30);
            bot.Sleep(800);
        }

        // ---------------- teams ----------------
        // Selects a team by name on a formation / team selection screen (OCR of the TEAMS list).
        public static bool SelectTeam(Bot bot, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            if (Text.Similarity(bot.ReadText(TeamName), name) >= 0.8) { Log.Info("  equipo \"" + name + "\" ya seleccionado"); return true; }
            bot.MoveTo(196, 620);
            // to the top of the list
            for (int i = 0; i < 4; i++) { bot.Scroll(10); bot.Sleep(120); }
            bot.Sleep(400);
            string lastPage = null;
            for (int page = 0; page < 12; page++)
            {
                var lines = bot.Read(TeamList, 2.0);
                string pageText = string.Join("|", lines.Select(l => l.Text));
                OcrLine best = null;
                double bs = 0.78;
                foreach (var l in lines)
                {
                    double s = Text.Similarity(l.Text, name);
                    if (s > bs) { bs = s; best = l; }
                }
                if (best != null)
                {
                    bot.Click(new Pt(196, best.Box.Center.Y));
                    bot.Sleep(900);
                    string now = bot.ReadText(TeamName);
                    if (Text.Similarity(now, name) >= 0.7 || Text.ContainsScore(now, name) >= 0.8)
                    {
                        Log.Info("  equipo seleccionado: " + now);
                        return true;
                    }
                    Log.Warn("  pulsé \"" + best.Text + "\" pero el equipo actual es \"" + now + "\"");
                    return true;
                }
                if (pageText == lastPage) break;
                lastPage = pageText;
                bot.MoveTo(196, 620);
                bot.Scroll(-3);
                bot.Sleep(500);
            }
            Log.Warn("  no encontré el equipo \"" + name + "\" en la lista; uso el seleccionado");
            return false;
        }

        // ---------------- formation ----------------
        static readonly Rect PortraitArea = new Rect(330, 200, 1230, 620);

        // Leaves exactly `names` selected (deploy order = list order). Fallen (grey) sinners are skipped.
        // Returns how many ended up selected.
        public static int SelectSinners(Bot bot, List<string> names)
        {
            var wanted = names.Select(n => Array.IndexOf(Assets.SinnerNames, n)).Where(i => i >= 0).ToList();
            if (wanted.Count == 0) return -1;
            Func<List<Pt>> selected = () => bot.FindAll("selected", PortraitArea, Look.Gray(0.9), 14).Select(b => b.Center).ToList();
            var sel = selected();
            var alive = wanted.Where(i => bot.Frame.Crop(Assets.SinnerRect(i)).MeanSaturation() >= 20).ToList();
            bool sameSet = sel.Count == alive.Count && alive.All(i => sel.Any(p => Assets.SinnerRect(i).Contains(p)));
            if (sameSet) return sel.Count;
            if (sel.Count > 0)
            {
                // "Clear Selection" asks for confirmation
                bot.ClickVerify(new Pt(1713, 712), () => bot.Has("Confirm_alt"), 2, 2);
                bot.Sleep(210);
                bot.ClickStable("Confirm_alt", null, 2);
                bot.Sleep(500);
            }
            foreach (int i in alive)
            {
                bot.Click(Assets.SinnerRect(i).Center, 4);
                bot.Sleep(150);
            }
            bot.Sleep(300);
            int count = selected().Count;
            Log.Info("  sinners elegidos: " + string.Join(", ", alive.Select(i => SinnerPicker.Labels[i])) + " (" + count + " desplegados)");
            return count;
        }
        // Selects more sinners (grid order, skipping fallen ones) until `want` are deployed. 0 = leave as is.
        public static void FillSinners(Bot bot, int want)
        {
            if (want <= 0) return;
            Func<List<Pt>> selected = () => bot.FindAll("selected", new Rect(330, 200, 1230, 620), Look.Gray(0.9), 14).Select(b => b.Center).ToList();
            var sel = selected();
            if (sel.Count >= want) return;
            int before = sel.Count;
            for (int i = 0; i < 12 && sel.Count < want; i++)
            {
                var r = Assets.SinnerRect(i);
                if (sel.Any(p => r.Contains(p))) continue;
                if (bot.Frame.Crop(r).MeanSaturation() < 20) continue; // fallen (grey portrait)
                bot.Click(r.Center, 4);
                bot.Sleep(350);
                var now = selected();
                if (now.Count <= sel.Count)
                {
                    // the game did not take it (deploy limit reached or the click opened something): stop
                    if (!bot.Has("TOBATTLE")) bot.Press("esc");
                    break;
                }
                sel = now;
            }
            if (sel.Count > before) Log.Info("  sinners desplegados: " + before + " → " + sel.Count);
        }

        // ---------------- consecutive battle selector ----------------
        // label = the "Consecutive Battle" text box; opens the dropdown, sets n (1..10) and closes it.
        public static bool SetConsecutive(Bot bot, Box label, int n)
        {
            n = Math.Max(1, Math.Min(10, n));
            if (ReadConsecutive(bot, label) == n) return true;
            var band = new Rect(label.X - 120, label.Y + 18, 520, 80);
            Func<bool> open = () => bot.Has("consec_plus", band, Look.Color(0.85));
            // the ▲/▼ arrow at the right end of the "Consecutive Battle x N" header
            Pt toggle = new Pt(label.X + label.W + 95, label.Y + label.H / 2);
            if (!open() && !bot.ClickVerify(toggle, open, 2, 2))
            {
                Log.Warn("  no se abrió el selector de combates consecutivos");
                return false;
            }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                var plus = bot.Find("consec_plus", band, Look.Color(0.85));
                var min = bot.Find("consec_min", band, Look.Color(0.8));
                if (!plus.HasValue) break;
                if (n == 10)
                {
                    var max = bot.Find("consec_max", band, Look.Color(0.8));
                    if (max.HasValue) bot.Click(max.Value.Center, 2);
                    else for (int i = 0; i < 10; i++) { bot.Click(plus.Value.Center, 2); bot.Sleep(120); }
                }
                else
                {
                    if (min.HasValue) bot.Click(min.Value.Center, 2);
                    bot.Sleep(250);
                    for (int i = 1; i < n; i++) { bot.Click(plus.Value.Center, 2); bot.Sleep(180); }
                }
                bot.Sleep(400);
                int v = ReadConsecutive(bot, label);
                if (v == n || v < 0)
                {
                    if (v < 0) Log.Warn("  no pude leer el número de combates; supongo " + n);
                    break;
                }
                Log.Warn("  el selector marca " + v + " en vez de " + n + "; reintento");
            }
            // close the dropdown
            bot.ClickVerify(toggle, () => !open(), 2, 2);
            bot.Sleep(300);
            return true;
        }

        // Reads "Consecutive Battle x N" next to the label (-1 if unreadable).
        public static int ReadConsecutive(Bot bot, Box label)
        {
            string t = bot.ReadText(new Rect(label.X, label.Y - 4, label.W + 80, label.H + 8), 2.5);
            int i = t.ToLowerInvariant().LastIndexOf('x');
            string tail = i >= 0 ? t.Substring(i + 1) : t;
            return Text.ParseNumber(tail);
        }

        // ---------------- battle ----------------
        // Win-rate battle loop. Returns true on victory. Leaves the results screen confirmed when lux=true.
        // Every deployed sinner uses their defensive skill (Guard/Evade/Counter) this turn: Charge-Grinder's
        // defense_skill + chain(is_defense): click the defense slot under each sinner, then drag the chain along that row
        // from the left gear to the right one, which starts the turn. False if the skill bar could not be measured.
        public static bool DefenseTurn(Bot bot)
        {
            // the skill bar fades in under the "TURN n" banner: wait until both gears are found at the same place twice
            Box? gs = null, ge = null;
            Pt lastA = new Pt(-1, -1), lastB = new Pt(-1, -1);
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < 5)
            {
                bot.Invalidate();
                gs = bot.Find("gear", new Rect(0, 761, 900, 179), Look.Gray(0.6));
                ge = bot.Find("gear2", new Rect(350, 730, 1570, 232), Look.Gray(0.6));
                bool ok = gs.HasValue && ge.HasValue && ge.Value.Center.X > gs.Value.Center.X + 200;
                if (ok && Math.Abs(gs.Value.Center.X - lastA.X) <= 3 && Math.Abs(ge.Value.Center.X - lastB.X) <= 3) break;
                if (ok) { lastA = gs.Value.Center; lastB = ge.Value.Center; }
                else { lastA = new Pt(-1, -1); lastB = new Pt(-1, -1); }
                bot.Sleep(300);
            }
            if (!gs.HasValue || !ge.HasValue || ge.Value.Center.X <= gs.Value.Center.X + 200)
            {
                bot.DebugShot("defense_gears");
                Log.Warn("  no encuentro los engranajes de la barra de skills: Win Rate");
                return false;
            }
            Pt a = gs.Value.Center, b = ge.Value.Center;
            int length = b.X - a.X;
            int sinners = (int)Math.Round((length - (131 + 122)) / 120.0) + 1;
            for (int i = 0; i < sinners; i++) { bot.Click(a.X + 131 + i * 120, a.Y + 142, 0); bot.Sleep(80); }
            int slots = (int)Math.Round((length - 140) / 115.0);
            bot.MoveTo(a.X, a.Y);
            bot.MouseDown();
            try
            {
                int x = a.X + 75, y = a.Y + 46;
                for (int i = 0; i < slots; i++) { bot.MoveTo(x + 68, y + 80); x += 115; }
                bot.MoveTo(x + 91, y);
            }
            finally { bot.MouseUp(); }
            bot.Sleep(600);
            return true;
        }

        // turnPlan: called when the skill bar shows (turn number from 0); true = it chose the skills itself, so no Win Rate this turn.
        public static bool FightWinrate(Bot bot, bool lux, Func<bool> exitCheck = null, double stuckSec = 90, Func<bool> onRetryStage = null,
            Func<int, bool> turnPlan = null)
        {
            var idle = Stopwatch.StartNew();
            int turns = 0;
            Img lastThumb = null;
            var sinceTurn = Stopwatch.StartNew();
            int blocked = 0;
            var sinceDismiss = Stopwatch.StartNew();
            while (true)
            {
                bot.Invalidate();
                bool progress = false;
                if (bot.Has("victory"))
                {
                    Log.Info("  victoria (" + turns + " turnos)");
                    if (lux) { bot.Sleep(1200); ConfirmResults(bot); }
                    return true;
                }
                if (bot.Has("defeat"))
                {
                    Log.Warn("  derrota");
                    bot.DebugShot("defeat");
                    if (lux) { bot.Sleep(1200); ConfirmResults(bot); }
                    return false;
                }
                if (exitCheck != null && exitCheck()) return true;
                if (bot.Has("winrate"))
                {
                    bot.Report("Combate: turno " + (turns + 1));
                    bool planned = false;
                    if (turnPlan != null && blocked == 0)
                    {
                        try { planned = turnPlan(turns); }
                        catch (StopException) { throw; }
                        catch (Exception e) { Log.Warn("  turno especial: " + e.Message); }
                        bot.Invalidate();
                    }
                    if (planned)
                    {
                        // the chain drag normally starts the turn; Enter starts it with the chosen skills otherwise
                        if (bot.Has("winrate")) { bot.Press("enter"); bot.WaitUntil(() => !bot.Has("winrate"), 3, null, 0.2); }
                        if (!bot.Has("winrate"))
                        {
                            turns++;
                            sinceTurn.Restart();
                            idle.Restart();
                            continue;
                        }
                        Log.Warn("  el turno especial no empezó: uso Win Rate");
                    }
                    bot.Press("p");
                    bot.Sleep(500);
                    if (!bot.Has("winrate_on", Assets.Region("winrate"), Look.Gray(0.9).With(Method.SqDiffNormed)))
                    {
                        // the shortcut did not toggle win rate: press it once more
                        bot.Press("p");
                        bot.Sleep(400);
                    }
                    bot.Press("enter");
                    // the turn starts when the skill bar (and its Win Rate button) goes away
                    if (bot.WaitUntil(() => !bot.Has("winrate"), 3, null, 0.2))
                    {
                        turns++;
                        blocked = 0;
                        sinceTurn.Restart();
                    }
                    else
                    {
                        // a battle message ("COULD THOSE RAGGED UMBRELLAS...") blocks the skills until the screen is clicked
                        blocked++;
                        if (blocked == 1) Log.Info("  un mensaje del combate bloquea el turno: clic en la pantalla");
                        if (blocked == 2) bot.DebugShot("battle_blocked");
                        DismissBattleMessage(bot, blocked);
                        if (blocked > 10) throw new InvalidOperationException("No consigo empezar el turno (ver carpeta debug)");
                    }
                    progress = true;
                }
                if (bot.Has("ego_warning"))
                {
                    // hold to skip the corrosion warning
                    bot.MouseDown();
                    bot.WaitWhile(() => bot.Has("ego_warning"), 6, null, 0.2);
                    bot.MouseUp();
                    progress = true;
                }
                if (bot.Has("event", Look.Color(0.9)))
                {
                    Events.Handle(bot, "");
                    progress = true;
                }
                if (bot.Has("RetryStage"))
                {
                    Log.Warn("  combate perdido (Retry Stage)");
                    if (onRetryStage == null || !onRetryStage()) return false;
                    progress = true;
                }
                if (bot.Has("connecting") || bot.Has("loading") || bot.Has("pause", Look.Gray(0.9))) progress = true;
                if (HandleCommonPopups(bot)) progress = true;
                // animations (E.G.O, clashes) keep the screen moving: that is progress too
                var thumb = bot.Gray.Resize(96, 54);
                if (lastThumb != null)
                {
                    double diff = 0;
                    for (int i = 0; i < thumb.D.Length; i++) diff += Math.Abs(thumb.D[i] - lastThumb.D[i]);
                    if (diff / thumb.D.Length > 3) progress = true;
                }
                lastThumb = thumb;
                // a message can also stop the battle while no skill bar is shown: click the sky now and then
                if (sinceTurn.Elapsed.TotalSeconds > 60 && sinceDismiss.Elapsed.TotalSeconds > 20 && !bot.Has("winrate"))
                {
                    DismissBattleMessage(bot, 1);
                    sinceDismiss.Restart();
                }
                if (sinceTurn.Elapsed.TotalSeconds > 420)
                {
                    bot.DebugShot("battle_no_turn");
                    throw new InvalidOperationException("Combate sin turnos jugables durante 7 minutos");
                }
                if (progress) idle.Restart();
                else if (idle.Elapsed.TotalSeconds > 15 && idle.Elapsed.TotalSeconds < 16.5)
                {
                    // nothing recognised for a while: a message may be waiting for a click
                    DismissBattleMessage(bot, 1);
                }
                else if (idle.Elapsed.TotalSeconds > stuckSec)
                {
                    bot.DebugShot("battle_stuck");
                    throw new InvalidOperationException("El combate parece atascado (" + (int)stuckSec + " s sin reconocer nada)");
                }
                bot.Sleep(250);
            }
        }

        // Clicks an empty part of the battlefield (the sky, above the units and below the top buttons);
        // later attempts also try Space and another spot.
        static void DismissBattleMessage(Bot bot, int attempt)
        {
            switch (attempt % 4)
            {
                case 1: bot.Click(960, 170, 6); break;
                case 2: bot.Click(960, 170, 6); bot.Sleep(300); bot.Press("space"); break;
                case 3: bot.Click(1240, 200, 6); break;
                default: bot.Click(700, 200, 6); break;
            }
            bot.Sleep(700);
        }

        // ---------------- launching the game (scheduled runs) ----------------
        public const string SteamAppId = "1973530";

        public static void LaunchGame(Bot bot)
        {
            Log.Info("Abriendo Limbus Company desde Steam...");
            bot.Report("Abriendo Limbus Company...");
            try { Process.Start("steam://rungameid/" + SteamAppId); }
            catch (Exception e) { throw new StopException("No pude pedir a Steam que abra el juego: " + e.Message); }
            var sw = Stopwatch.StartNew();
            while (!GameWindow.Exists)
            {
                if (bot.State == RunState.Stopping) throw new StopException("Detenido por el usuario");
                // right after turning the PC on Steam may still be starting, logging in or updating
                if (sw.Elapsed.TotalMinutes > 10) throw new StopException("Limbus Company no se abrió en 10 minutos");
                System.Threading.Thread.Sleep(2000);
            }
            Log.Info("  ventana del juego abierta (" + (int)sw.Elapsed.TotalSeconds + " s)");
            System.Threading.Thread.Sleep(8000);
            GameWindow.Focus();
            System.Threading.Thread.Sleep(1500);
        }

        // From the title screen to the lobby: click to start, accept downloads and close notices.
        public static void ReachLobby(Bot bot, int minutes)
        {
            var sw = Stopwatch.StartNew();
            int clicks = 0;
            while (sw.Elapsed.TotalMinutes < minutes)
            {
                bot.Invalidate();
                var s = Identify(bot);
                if (s == Screen.Lobby || s == Screen.Drive || UiStyle.IsDark(bot)) { Log.Info("  en el lobby (" + (int)sw.Elapsed.TotalSeconds + " s)"); return; }
                if (s == Screen.Loading || s == Screen.Connecting) { WaitLoading(bot, 120); continue; }
                if (s != Screen.Unknown) { GoToDrive(bot); return; }
                bot.Report("Llegando al lobby...");
                var lines = bot.Read(Rect.Full, 1.0);
                string all = string.Join(" ", lines.Select(l => l.Text)).ToLowerInvariant();
                OcrLine button = null;
                if (all.Contains("quit") || all.Contains("exit the game") || all.Contains("end the game"))
                    button = lines.FirstOrDefault(l => Text.ContainsScore(l.Text, "Cancel") >= 0.85);   // never quit
                else
                    foreach (var w in new[] { "Download", "Confirm", "Close", "OK", "Skip", "Claim" })
                    {
                        button = lines.FirstOrDefault(l => Text.Norm(l.Text) == Text.Norm(w) || Text.ContainsScore(l.Text, w) >= 0.9 && l.Text.Length <= w.Length + 4);
                        if (button != null) break;
                    }
                if (button != null)
                {
                    Log.Info("  pulso \"" + button.Text + "\"");
                    bot.Click(button.Box.Center);
                }
                else
                {
                    // title screen: click anywhere to start
                    clicks++;
                    bot.Click(960, 860, 30);
                    if (clicks % 6 == 0) bot.DebugShot("reach_lobby");
                }
                bot.Sleep(3000);
            }
            bot.DebugShot("reach_lobby_timeout");
            throw new InvalidOperationException("No llegué al lobby tras abrir el juego (ver carpeta debug)");
        }

        // ---------------- module safety ----------------
        // After pressing Enter/To Battle: if the game asks to buy modules or spend Lunacy, cancel and stop.
        public static void GuardPurchasePopup(Bot bot)
        {
            bot.Invalidate();
            // loading screens show tips that may mention Enkephalin: only look at real popups
            if (bot.Has("loading") || bot.Has("connecting") || bot.Has("winrate") || bot.Has("pause", Look.Gray(0.9))) return;
            var text = bot.ReadText(new Rect(450, 250, 1020, 560), 1.5).ToLowerInvariant();
            if (text.Contains("lunacy") || text.Contains("purchase") || text.Contains("not enough") || text.Contains("insufficient")
                || text.Contains("recharge") || text.Contains("enkephalin") || text.Contains("buy "))
            {
                bot.DebugShot("purchase_popup");
                bot.Press("esc");
                bot.Sleep(600);
                bot.Press("esc");
                throw new InvalidOperationException("No hay suficientes módulos de Enkephalin (no se gasta Lunacy)");
            }
        }

        // ---------------- pass missions ----------------
        public static string ClaimRewards(Bot bot)
        {
            GoToDrive(bot);
            var win = bot.Find("Window");
            if (win.HasValue) bot.ClickVerify(win.Value.Center, () => bot.Has("Settings"), 2, 4);
            if (!bot.Has("Settings")) throw new InvalidOperationException("No pude abrir la ventana principal");
            // Limbus Pass banner
            if (!bot.ClickVerify(new Pt(1621, 352), () => bot.Has("PassMissions"), 2, 5))
                throw new InvalidOperationException("No se abrió el Limbus Pass");
            bot.ClickThen("PassMissions", "Daily", 2, 4);
            int claimed = 0;
            for (int tab = 0; tab < 2; tab++)
            {
                if (tab == 1)
                {
                    var weekly = bot.FindText(new Rect(250, 250, 400, 600), "Weekly", 0.8);
                    if (weekly == null) break;
                    bot.Click(weekly.Box.Center);
                    bot.Sleep(1000);
                }
                for (int i = 0; i < 12; i++)
                {
                    var c = bot.Find("collect", Look.Color(0.9));
                    if (!c.HasValue) break;
                    bot.Click(c.Value.Center);
                    WaitConnecting(bot, 20);
                    bot.Sleep(900);
                    if (bot.Has("Confirm")) { bot.Press("space"); bot.Sleep(500); }
                    claimed++;
                }
            }
            bot.Press("esc");
            bot.Sleep(800);
            return claimed + " recompensas recogidas";
        }
    }
}
