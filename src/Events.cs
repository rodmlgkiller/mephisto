using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Mephisto
{
    // Abnormality / choice events (port of Charge-Grinder's event.py).
    public static class Events
    {
        static readonly string[] Probs = { "VeryHigh", "High", "Normal", "Low", "VeryLow" };
        static readonly string[] Favorites = { "choice_chicken", "choice_factory" };

        static bool ChoiceMade(Bot bot)
        {
            Game.WaitConnecting(bot, 20);
            return bot.WaitWhile(() => bot.Has("choices"), 1.5, null, 0.1);
        }

        // keyword: the team's keyword (e.g. "Burn") to prefer E.G.O choices of that keyword.
        public static bool Handle(Bot bot, string keyword)
        {
            if (!bot.Has("event")) return false;
            bot.Report("Evento");
            var sw = Stopwatch.StartNew();
            var textEgo = Assets.Region("textEGO");
            while (sw.Elapsed.TotalSeconds < 100)
            {
                bot.Invalidate();
                bot.ClickIf("skip");
                bot.Press("space");

                if (bot.Has("choices"))
                {
                    bot.Sleep(100);
                    if (bot.ClickIf("textNew", textEgo) && ChoiceMade(bot)) continue;
                    if (bot.ClickIf("textLvl", textEgo) && ChoiceMade(bot)) continue;
                    bool fav = false;
                    foreach (var f in Favorites)
                        if (bot.ClickIf(f, textEgo)) { fav = true; break; }
                    if (fav && ChoiceMade(bot)) continue;

                    var egos = bot.FindAll("textEGO", textEgo, Look.Gray(0.85));
                    if (egos.Count > 0)
                    {
                        var affinity = new List<Box>();
                        if (!string.IsNullOrEmpty(keyword))
                        {
                            string choiceTpl = keyword.ToLowerInvariant() + "_choice";
                            if (Assets.Has(choiceTpl)) affinity = bot.FindAll(choiceTpl, textEgo, Look.Gray(0.85));
                        }
                        var win = bot.Find("textWIN", textEgo, Look.Gray(0.85));
                        var filtered = egos.Where(b => !win.HasValue || Math.Abs(b.Y - win.Value.Y) > 80).ToList();
                        var priority = filtered.Where(b => affinity.Any(a => Math.Abs(b.Y - a.Y) < 80)).OrderBy(b => b.Y).ToList();
                        if (priority.Count > 0) { bot.Click(priority[0].Center); if (ChoiceMade(bot)) continue; }
                        if (filtered.Count > 0) { bot.Click(filtered.OrderBy(b => b.Y).First().Center); if (ChoiceMade(bot)) continue; }
                        else { bot.Click(1356, 498); if (ChoiceMade(bot)) continue; }
                    }
                    bool made = false;
                    foreach (int y in new[] { 316, 520, 730 })
                    {
                        bot.Click(1348, y);
                        if (ChoiceMade(bot)) { made = true; break; }
                    }
                    if (!made && !ChoiceMade(bot)) throw new InvalidOperationException("No pude elegir una opción del evento");
                }

                bot.ClickIf("Proceed");
                bot.ClickIf("CommenceBattle");
                bot.ClickIf("Commence");

                if (bot.Has("check"))
                {
                    // skill check: pick the sinner with the best odds, then commence
                    foreach (var p in Probs)
                    {
                        if (bot.ClickIf(p, Assets.Region("probs")))
                        {
                            bot.Sleep(300);
                            var c = bot.Find("Commence");
                            if (c.HasValue) bot.Click(c.Value.Center);
                            bot.Sleep(2000);
                            break;
                        }
                    }
                }

                if (bot.ClickIf("Continue"))
                {
                    Game.WaitConnecting(bot, 20);
                    return true;
                }
                if (!bot.Has("event")) return true;
            }
            return false;
        }
    }
}
