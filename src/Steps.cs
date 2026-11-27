using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Mephisto
{
    // One step of a sequence. A single class for every kind keeps the preset JSON simple and editable.
    public sealed class StepConfig
    {
        public string Kind { get; set; }          // "md", "thread", "exp", "rewards", "wait"
        public bool Enabled { get; set; }
        public string Team { get; set; }          // team name in the game's TEAMS list ("" = keep the selected one)
        public int Count { get; set; }            // MD: runs to complete. Lux: battles (rewards) in total.

        // Luxcavation
        public int Level { get; set; }            // thread: 20/30/40/50/60, exp: stage number; 0 = highest available
        public bool SkipBattle { get; set; }      // "Skip Battle" (double cost, +50% rewards, no fight)
        public int PerEntry { get; set; }         // consecutive battles per entry (1..10)

        // Mirror Dungeon
        public bool Hard { get; set; }
        public string Keyword { get; set; }       // E.G.O gift keyword (Burn, Bleed, Tremor, Rupture, Sinking, Poise, Charge, Slash, Pierce, Blunt)
        public string Graces { get; set; }        // starting buffs, 10 digits 0-3 (level bought), e.g. "1111000000"
        public bool WeeklyBonus { get; set; }     // old presets: claim with the weekly bonus (now RewardMode = "bonus")
        public string RewardMode { get; set; }    // end of a run: "claim" (5 modules), "bonus" (with weekly bonus, else leave pending),
                                                  // "bonusclaim" (weekly bonus if any, else plain claim), "window" (leave pending), "giveup"
        public int BonusCount { get; set; }       // weekly bonuses to switch on when claiming with bonus (1-3)
        public string PackPriority { get; set; }  // comma separated pack names to prefer
        public string PackAvoid { get; set; }     // comma separated pack names to avoid
        public bool AvoidDefaults { get; set; }   // also avoid the built-in list of slow/dangerous packs
        public string Sinners { get; set; }       // comma separated sinners to deploy in battles ("" = the game's selection)
        public bool RetryFailed { get; set; }     // a failed run does not count; keep going until Count clears
        public bool SkipShop { get; set; }        // leave shops without buying
        public string CardOrder { get; set; }     // encounter reward priority, card indexes 0-4 (Charge-Grinder order)
        public bool ConvertStarlight { get; set; } // convert the Starlight left after buying graces into Cost
        public string GiftSearch { get; set; }    // E.G.O Gift Search at the start: gifts bought with Starlight (names, comma separated, max 3; "" = off)
        public bool HosMode { get; set; }         // Ryōshū "House of Spiders" strategy: defensive turns, no healing/revives, Ryōshū's Skill 3 first
        public bool ShopBuy { get; set; }         // shops: buy E.G.O gifts of the keyword
        public string ShopGifts { get; set; }     // shops: also buy these gifts by name (icons Mephisto knows), comma separated
        public string ShopSkills { get; set; }    // shops: sinners whose Skill 3 replacement is bought, in priority order
        public string FuseRecipes { get; set; }   // shops: fusion recipes the player allows (result ids); "" = never fuse
        public int ShopKeepCost { get; set; }     // shops: never spend below this Cost

        // Battles (MD and Luxcavation)
        public int Deploy { get; set; }           // select more sinners until this many are deployed (0 = keep the team's selection)

        // Wait
        public int Minutes { get; set; }

        public StepConfig()
        {
            Kind = "thread"; Enabled = true; Team = ""; Count = 1;
            Level = 0; PerEntry = 10;
            Keyword = "Burn"; Graces = "1111000000"; PackPriority = ""; PackAvoid = ""; AvoidDefaults = true;
            Sinners = ""; RetryFailed = true; CardOrder = "10234";
            GiftSearch = ""; ShopBuy = true; ShopGifts = ""; ShopSkills = ""; FuseRecipes = ""; BonusCount = 1;
            Minutes = 5; Deploy = 6;
        }

        public const string Spiderweb = "Spiderweb Entangled in Red";

        // Ryōshū's "House of Spiders" strategy: Spiderweb Entangled in Red from the E.G.O Gift Search, everyone defends
        // the first turns, nobody is healed or revived, Ryōshū's Skill 3 in shops; Gregor and Meursault never deploy.
        public void ApplyHouseOfSpiders()
        {
            HosMode = true;
            var gifts = new List<string>(MdData.SplitNames(GiftSearch));
            if (!gifts.Any(g => g.Equals(Spiderweb, StringComparison.OrdinalIgnoreCase))) gifts.Insert(0, Spiderweb);
            GiftSearch = string.Join(", ", gifts.Take(3));
            Sinners = "RYOSHU,YISANG,FAUST,DONQUIXOTE,HONGLU,HEATHCLIFF,ISHMAEL,RODION,SINCLAIR,OUTIS";
            if (string.IsNullOrWhiteSpace(ShopSkills)) ShopSkills = "RYOSHU";
        }

        public static StepConfig Make(string kind)
        {
            var s = new StepConfig { Kind = kind };
            if (kind == "md") s.Count = 1;
            if (kind == "thread") s.Count = 3;
            if (kind == "exp") s.Count = 1;
            if (kind == "mdclaim") { s.RewardMode = "bonus"; s.BonusCount = 1; }
            return s;
        }

        public StepConfig Clone() { return Json.Deserialize<StepConfig>(Json.Serialize(this)); }

        [System.Web.Script.Serialization.ScriptIgnore]
        public string KindName
        {
            get
            {
                switch (Kind)
                {
                    case "md": return "Mirror Dungeon";
                    case "thread": return "Luxcavation de Hilo (Thread)";
                    case "exp": return "Luxcavation de EXP";
                    case "rewards": return "Misiones del Limbus Pass";
                    case "enkephalin": return "Convertir Enkephalin en módulos";
                    case "mdclaim": return "Recompensas pendientes de MD";
                    case "wait": return "Esperar";
                    default: return Kind;
                }
            }
        }

        [System.Web.Script.Serialization.ScriptIgnore]
        public string EffectiveRewardMode
        {
            get
            {
                if (RewardMode == "claim" || RewardMode == "bonus" || RewardMode == "bonusclaim" || RewardMode == "window" || RewardMode == "giveup") return RewardMode;
                return WeeklyBonus ? "bonus" : "claim";
            }
        }

        public static string RewardModeText(string mode)
        {
            switch (mode)
            {
                case "bonus": return "reclama con bonus semanal (si no queda, pendientes)";
                case "bonusclaim": return "reclama, con bonus semanal si queda";
                case "window": return "deja recompensas pendientes";
                case "giveup": return "renuncia a las recompensas";
                default: return "reclama recompensas";
            }
        }

        // Enkephalin modules this step spends (estimate; MD weekly bonus not counted).
        [System.Web.Script.Serialization.ScriptIgnore]
        public int ModuleCost
        {
            get
            {
                if (!Enabled) return 0;
                if (Kind == "thread") return 2 * Count * (SkipBattle ? 2 : 1);
                if (Kind == "exp") return (Level > 0 && Level <= 3 ? 2 : 3) * Count * (SkipBattle ? 2 : 1);
                if (Kind == "md") return EffectiveRewardMode == "window" || EffectiveRewardMode == "giveup" ? 0 : 5 * Count;
                if (Kind == "mdclaim") return 5; // "✓ Claim" costs 5 (Normal)
                return 0;
            }
        }

        [System.Web.Script.Serialization.ScriptIgnore]
        public string Summary
        {
            get
            {
                var sb = new StringBuilder();
                switch (Kind)
                {
                    case "md":
                        sb.Append(Count).Append(Count == 1 ? " partida" : " partidas").Append(Hard ? " · Difícil" : " · Normal");
                        sb.Append(" · ").Append(Keyword);
                        sb.Append(" · ").Append(RewardModeText(EffectiveRewardMode));
                        if (HosMode) sb.Append(" · Ryōshū HoS");
                        if (!string.IsNullOrWhiteSpace(GiftSearch)) sb.Append(" · busca ").Append(MdData.SplitNames(GiftSearch).Count).Append(" regalo(s)");
                        break;
                    case "thread":
                        sb.Append("×").Append(Count).Append(" · ").Append(Level == 0 ? "nivel máximo" : "Lv" + Level);
                        sb.Append(" · ≈").Append(2 * Count * (SkipBattle ? 2 : 1)).Append(" módulos");
                        if (SkipBattle) sb.Append(" · saltar combate");
                        break;
                    case "exp":
                        sb.Append("×").Append(Count).Append(" · ").Append(Level == 0 ? "etapa máxima" : "etapa " + Level);
                        sb.Append(" · ≈").Append((Level > 0 && Level <= 3 ? 2 : 3) * Count * (SkipBattle ? 2 : 1)).Append(" módulos");
                        if (SkipBattle) sb.Append(" · saltar combate");
                        break;
                    case "rewards":
                        sb.Append("misiones diarias/semanales y pase");
                        break;
                    case "enkephalin":
                        sb.Append("toda la Enkephalin acumulada");
                        break;
                    case "mdclaim":
                        sb.Append(RewardModeText(EffectiveRewardMode));
                        if (EffectiveRewardMode == "bonus" || EffectiveRewardMode == "bonusclaim") sb.Append(" · ").Append(Math.Max(1, BonusCount)).Append(" bonus");
                        break;
                    case "wait":
                        sb.Append(Minutes).Append(" min");
                        break;
                }
                if (!string.IsNullOrEmpty(Team) && (Kind == "md" || Kind == "thread" || Kind == "exp")) sb.Append(" · equipo ").Append(Team);
                return sb.ToString();
            }
        }
    }

    public sealed class Preset
    {
        public string Name { get; set; }
        public List<StepConfig> Steps { get; set; }
        public bool StopOnError { get; set; }     // stop the whole sequence if a step fails
        public bool CloseGameAtEnd { get; set; }
        public bool ConvertEnkephalin { get; set; } // turn the Enkephalin bar into modules before the first step

        public Preset() { Name = "Nuevo"; Steps = new List<StepConfig>(); StopOnError = false; }

        public Preset Clone() { return Json.Deserialize<Preset>(Json.Serialize(this)); }
    }

    public static class PresetStore
    {
        static string FileOf(string name)
        {
            var bad = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (char c in name) sb.Append(bad.Contains(c) ? '_' : c);
            return Path.Combine(Paths.Presets, sb.ToString().Trim() + ".json");
        }

        public static List<string> List()
        {
            var names = new List<string>();
            foreach (var f in Directory.GetFiles(Paths.Presets, "*.json"))
            {
                try
                {
                    var p = Json.Deserialize<Preset>(File.ReadAllText(f, Encoding.UTF8));
                    names.Add(string.IsNullOrEmpty(p.Name) ? Path.GetFileNameWithoutExtension(f) : p.Name);
                }
                catch { }
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        public static Preset Load(string name)
        {
            string f = FileOf(name);
            if (!File.Exists(f)) return null;
            var p = Json.Deserialize<Preset>(File.ReadAllText(f, Encoding.UTF8));
            if (p.Steps == null) p.Steps = new List<StepConfig>();
            if (string.IsNullOrEmpty(p.Name)) p.Name = name;
            return p;
        }

        public static void Save(Preset p)
        {
            File.WriteAllText(FileOf(p.Name), Json.Serialize(p), new UTF8Encoding(false));
        }

        public static void Delete(string name)
        {
            string f = FileOf(name);
            if (File.Exists(f)) File.Delete(f);
        }

        public static bool Exists(string name) { return File.Exists(FileOf(name)); }

        // First start: an example preset like the one the user described.
        public static void EnsureExamples()
        {
            if (Directory.GetFiles(Paths.Presets, "*.json").Length > 0) return;
            var daily = new Preset { Name = "Rutina diaria" };
            daily.Steps.Add(StepConfig.Make("md"));
            daily.Steps.Add(StepConfig.Make("thread"));
            daily.Steps.Add(StepConfig.Make("exp"));
            Save(daily);
            var lux = new Preset { Name = "Solo Luxcavation" };
            lux.Steps.Add(StepConfig.Make("thread"));
            lux.Steps.Add(StepConfig.Make("exp"));
            Save(lux);
            Save(HouseOfSpidersExample());
            var claim = new Preset { Name = "Recompensas MD con bonus" };
            claim.Steps.Add(StepConfig.Make("mdclaim"));
            Save(claim);
        }

        public static Preset HouseOfSpidersExample()
        {
            var p = new Preset { Name = "Ryōshū (House of Spiders)" };
            var md = StepConfig.Make("md");
            md.ApplyHouseOfSpiders();
            p.Steps.Add(md);
            return p;
        }
    }

    public sealed class Settings
    {
        public string LastPreset { get; set; }
        public bool ShowHud { get; set; }
        public bool PauseOnMouseMove { get; set; }
        public bool SaveDebugShots { get; set; }
        public int StartDelaySeconds { get; set; }
        public bool KeepAwake { get; set; }
        public bool StartWithWindows { get; set; }   // HKCU Run entry, starts hidden in the tray
        public bool CloseToTray { get; set; }        // closing the window keeps Mephisto (and its schedules) running
        public List<Schedule> Schedules { get; set; }
        public bool FixUiStyle { get; set; }         // the game's Dark UI style: switch to Default during a run, back to Dark after
        public bool RunOnOpen { get; set; }          // opening Mephisto runs a preset after a countdown that can be cancelled
        public string OpenPreset { get; set; }       // preset to run on open ("" = the last one selected)
        public int OpenDelaySec { get; set; }        // countdown of the confirmation popup
        public bool OpenOncePerDay { get; set; }     // not again the same day (restarting the PC)
        public string OpenLastRun { get; set; }      // "yyyy-MM-dd" of the last run on open

        public Settings()
        {
            ShowHud = true; PauseOnMouseMove = true; SaveDebugShots = true; StartDelaySeconds = 3; KeepAwake = true; LastPreset = "";
            CloseToTray = true; Schedules = new List<Schedule>();
            OpenPreset = ""; OpenDelaySec = 30; OpenLastRun = ""; FixUiStyle = true;
        }

        public static Settings Load()
        {
            try
            {
                if (File.Exists(Paths.Settings)) return Json.Deserialize<Settings>(File.ReadAllText(Paths.Settings, Encoding.UTF8));
            }
            catch { }
            return new Settings();
        }

        public void Save()
        {
            try { File.WriteAllText(Paths.Settings, Json.Serialize(this), new UTF8Encoding(false)); } catch { }
        }
    }

    // "Run preset X at HH:mm on these days".
    public sealed class Schedule
    {
        public bool Enabled { get; set; }
        public string Preset { get; set; }
        public string Time { get; set; }          // "HH:mm"
        public string Days { get; set; }          // 7 chars Monday..Sunday, '1' = on
        public bool LaunchGame { get; set; }      // open Limbus from Steam if it is closed
        public bool CloseGame { get; set; }       // close Limbus when the sequence ends
        public string LastRun { get; set; }       // "yyyy-MM-dd" of the last automatic run

        public Schedule() { Enabled = true; Preset = ""; Time = "04:00"; Days = "1111111"; LaunchGame = true; CloseGame = true; LastRun = ""; }

        public static readonly string[] DayNames = { "L", "M", "X", "J", "V", "S", "D" };

        // Monday = 0 .. Sunday = 6
        public static int DayIndex(DateTime d) { return ((int)d.DayOfWeek + 6) % 7; }

        public bool DayOn(int i) { return Days != null && i < Days.Length && Days[i] == '1'; }

        [System.Web.Script.Serialization.ScriptIgnore]
        public TimeSpan TimeOfDay
        {
            get
            {
                TimeSpan t;
                return TimeSpan.TryParse(Time ?? "", out t) ? t : new TimeSpan(4, 0, 0);
            }
        }

        // Due now: right day, past the time (by less than 2 hours) and not run yet today.
        public bool Due(DateTime now)
        {
            if (!Enabled || string.IsNullOrEmpty(Preset) || !DayOn(DayIndex(now))) return false;
            var at = now.Date + TimeOfDay;
            return now >= at && now < at.AddHours(2) && LastRun != now.ToString("yyyy-MM-dd");
        }

        public string Describe()
        {
            var days = Days == "1111111" ? "todos los días" : string.Join(" ", Enumerable.Range(0, 7).Where(DayOn).Select(i => DayNames[i]));
            return Time + " · " + days + " · " + Preset + (LaunchGame ? " · abre el juego" : "") + (CloseGame ? " · lo cierra" : "");
        }
    }

    // Runs a preset's steps one after another on a background thread.
    public sealed class Runner
    {
        public readonly Bot Bot = new Bot();
        Thread thread;
        public bool Busy { get { return thread != null && thread.IsAlive; } }

        public event Action<int, StepConfig> StepStarted;
        public event Action<int, StepConfig, bool, string> StepFinished;
        public event Action<string> Finished;

        public int CurrentStep = -1;
        public int TotalSteps;

        // launchGame: open Limbus from Steam first if it is closed (scheduled runs). closeGame: null = the preset option.
        public void Start(Preset preset, Settings settings, bool launchGame = false, bool? closeGameOverride = null)
        {
            if (Busy) return;
            var steps = preset.Steps.Where(s => s.Enabled).Select(s => s.Clone()).ToList();
            TotalSteps = steps.Count;
            Bot.StopOnMouseMove = settings.PauseOnMouseMove;
            Bot.SaveDebugShots = settings.SaveDebugShots;
            Bot.FixUiStyle = settings.FixUiStyle;
            Bot.UiStyleSwitched = false;
            bool stopOnError = preset.StopOnError, closeGame = closeGameOverride ?? preset.CloseGameAtEnd, convert = preset.ConvertEnkephalin;
            int delay = settings.StartDelaySeconds;
            thread = new Thread(() => Run(preset.Name, steps, stopOnError, closeGame, delay, settings.KeepAwake, launchGame, convert));
            thread.IsBackground = true;
            thread.Name = "bot";
            thread.Start();
        }

        public void Stop() { Bot.RequestStop(); }

        void Run(string name, List<StepConfig> steps, bool stopOnError, bool closeGame, int delay, bool keepAwake, bool launchGame, bool convert)
        {
            string summary;
            int ok = 0, failed = 0;
            var startedAt = DateTime.Now;
            if (keepAwake) Native.SetThreadExecutionState(Native.ES_CONTINUOUS | Native.ES_SYSTEM_REQUIRED | Native.ES_DISPLAY_REQUIRED);
            try
            {
                Log.Info("=== Secuencia \"" + name + "\" (" + steps.Count + " pasos) ===");
                bool launched = false;
                if (!GameWindow.Exists)
                {
                    if (!launchGame) throw new StopException("Abre Limbus Company antes de empezar");
                    Game.LaunchGame(Bot);
                    launched = true;
                }
                Bot.Report("Empezando en " + delay + " s...");
                Thread.Sleep(Math.Max(0, delay) * 1000);
                if (!GameWindow.Focus()) Log.Warn("No se pudo traer el juego al frente; hazlo tú y pulsa F8 si se pausa");
                Thread.Sleep(600);
                Input.ForgetCursor();
                // from the title screen to the lobby only when Mephisto opened the game (an open game may be anywhere)
                if (launched) Game.ReachLobby(Bot, 6);
                // the game's Dark UI style (seen on the bottom bar): to Default now; GoToDrive also catches it later
                if (UiStyle.IsDark(Bot)) UiStyle.Check(Bot);
                for (int i = 0; i < steps.Count; i++)
                {
                    CurrentStep = i;
                    var s = steps[i];
                    Fire(StepStarted, i, s);
                    Log.Info("--- Paso " + (i + 1) + "/" + steps.Count + ": " + s.KindName + " (" + s.Summary + ")");
                    if (convert && (s.Kind == "thread" || s.Kind == "exp" || s.Kind == "md" || s.Kind == "mdclaim"))
                    {
                        // turn the Enkephalin bar into modules before anything spends them
                        try { Log.Info("  " + Enkephalin.Convert(Bot)); }
                        catch (StopException) { throw; }
                        catch (Exception e) { Log.Warn("  no pude convertir la Enkephalin: " + e.Message); }
                    }
                    string msg;
                    bool success;
                    try
                    {
                        msg = Steps.Run(Bot, s);
                        success = true;
                        ok++;
                    }
                    catch (StopException) { throw; }
                    catch (Exception e)
                    {
                        success = false;
                        failed++;
                        msg = e.Message;
                        Log.Error("Paso " + (i + 1) + " falló: " + e.Message);
                        Log.Write("DEBUG", e.ToString());
                        Bot.DebugShot("error");
                    }
                    var h = StepFinished;
                    if (h != null) try { h(i, s, success, msg); } catch { }
                    Log.Info((success ? "✔ " : "✖ ") + s.KindName + ": " + msg);
                    if (!success && stopOnError) throw new StopException("Secuencia detenida por error en el paso " + (i + 1));
                }
                summary = "Secuencia completada: " + ok + " correctos" + (failed > 0 ? ", " + failed + " con error" : "") + " (" + Elapsed(startedAt) + ")";
                RestoreUiStyle();
                if (closeGame && GameWindow.Exists)
                {
                    Log.Info("Cerrando el juego");
                    Native.PostMessage(GameWindow.Handle, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
                }
            }
            catch (StopException e)
            {
                summary = e.Message + " (" + ok + " pasos completados, " + Elapsed(startedAt) + ")";
                RestoreUiStyle();
            }
            catch (Exception e)
            {
                summary = "Error: " + e.Message;
                Log.Error(e.ToString());
                RestoreUiStyle();
            }
            finally
            {
                if (keepAwake) Native.SetThreadExecutionState(Native.ES_CONTINUOUS);
                CurrentStep = -1;
            }
            Log.Info("=== " + summary + " ===");
            var f = Finished;
            if (f != null) try { f(summary); } catch { }
        }

        // Puts the Dark UI style back if this run switched it to Default. Not when the user pressed Stop (they took
        // over) or the game is gone.
        void RestoreUiStyle()
        {
            if (!Bot.UiStyleSwitched) return;
            if (Bot.State == RunState.Stopping || !GameWindow.Exists)
            {
                Bot.UiStyleSwitched = false;
                Log.Warn("La interfaz del juego se quedó en estilo Default (Mephisto la cambió desde Dark); cámbiala tú si quieres");
                return;
            }
            try { UiStyle.Restore(Bot); }
            catch (StopException) { Log.Warn("No devolví el estilo Dark: ejecución detenida"); }
            catch (Exception e) { Log.Warn("No pude devolver el estilo Dark de la interfaz: " + e.Message); }
        }

        static void SendAltF4()
        {
            var inp = new Native.INPUT[4];
            ushort alt = 0x12, f4 = 0x73;
            inp[0].type = Native.INPUT_KEYBOARD; inp[0].u.ki.wVk = alt;
            inp[1].type = Native.INPUT_KEYBOARD; inp[1].u.ki.wVk = f4;
            inp[2].type = Native.INPUT_KEYBOARD; inp[2].u.ki.wVk = f4; inp[2].u.ki.dwFlags = Native.KEYEVENTF_KEYUP;
            inp[3].type = Native.INPUT_KEYBOARD; inp[3].u.ki.wVk = alt; inp[3].u.ki.dwFlags = Native.KEYEVENTF_KEYUP;
            Native.SendInput(4, inp, System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.INPUT)));
        }

        static string Elapsed(DateTime t)
        {
            var d = DateTime.Now - t;
            return d.TotalHours >= 1 ? string.Format("{0}h {1:00}m", (int)d.TotalHours, d.Minutes) : string.Format("{0}m {1:00}s", (int)d.TotalMinutes, d.Seconds);
        }

        static void Fire(Action<int, StepConfig> h, int i, StepConfig s) { if (h != null) try { h(i, s); } catch { } }
    }

    // Dispatches a step to its implementation. Returns a short result message, throws on failure.
    public static class Steps
    {
        public static string Run(Bot bot, StepConfig s)
        {
            switch (s.Kind)
            {
                case "thread": return Lux.RunThread(bot, s);
                case "exp": return Lux.RunExp(bot, s);
                case "md": return MirrorDungeon.Run(bot, s);
                case "rewards": return Game.ClaimRewards(bot);
                case "enkephalin": return Enkephalin.Convert(bot);
                case "mdclaim": return MirrorDungeon.ClaimPending(bot, s);
                case "wait":
                    {
                        int total = Math.Max(0, s.Minutes) * 60;
                        for (int i = 0; i < total; i++)
                        {
                            bot.Report("Esperando " + (total - i) / 60 + ":" + ((total - i) % 60).ToString("00"));
                            Thread.Sleep(1000);
                            if (bot.State == RunState.Stopping) throw new StopException("Detenido por el usuario");
                        }
                        return "espera terminada";
                    }
                default: throw new InvalidOperationException("Tipo de paso desconocido: " + s.Kind);
            }
        }
    }
}
