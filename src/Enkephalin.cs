using System;
using System.Collections.Generic;
using System.Linq;

namespace Mephisto
{
    // Enkephalin bar ("3 / 139") and Enkephalin Modules (the green coin): reading and converting.
    // The bottom-left resource panel shows both on the lobby, Drive and Luxcavation screens.
    public static class Enkephalin
    {
        static readonly Rect PanelArea = new Rect(150, 920, 800, 100);
        // "Charge Enkephalin" window: tabs Modules / Use Lunacy / Use Boxes, then the content panel
        static readonly Pt ModulesTab = new Pt(757, 339), MaxButton = new Pt(1208, 496), CancelButton = new Pt(778, 801);
        static readonly Rect Content = new Rect(660, 375, 600, 330);   // below the tabs: must be about modules, never Lunacy
        static readonly Rect Note = new Rect(600, 705, 720, 60);       // red "Insufficient Enkephalin."
        static readonly Rect Amount = new Rect(950, 460, 160, 75);     // modules that will be made

        static Box? Icon(Bot bot) { return bot.Find("module_icon", PanelArea, Look.Color(0.85)); }

        // Modules owned, or -1 when the panel is not visible / unreadable.
        public static int ReadModules(Bot bot)
        {
            var icon = Icon(bot);
            if (!icon.HasValue) return -1;
            var r = new Rect(icon.Value.X + 44, icon.Value.Y - 2, 84, 46);
            // OCR reads "8" as "B" and sometimes drops a digit; a stylized "4" is not read at all (then -1, which callers
            // treat as unknown). Three scales: keep the value most reads agree on, on a tie the longest
            var reads = new List<int>();
            foreach (double s in new[] { 2.0, 2.5, 3.0 })
            {
                int v = Text.ParseNumber(bot.ReadText(r, s).Replace(" ", "")); // "15B" = 158
                if (v >= 0) reads.Add(v);
            }
            if (reads.Count == 0) return -1;
            return reads.GroupBy(v => v).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key.ToString().Length).First().Key;
        }

        // Current Enkephalin (left number of "x / max"), or -1. Small beige digits: OCR is only a hint (logs).
        public static int ReadBar(Bot bot)
        {
            var icon = Icon(bot);
            if (!icon.HasValue) return -1;
            var r = new Rect(icon.Value.X - 150, icon.Value.Y + 52, 300, 38);
            foreach (var t in new[] { Ocr.ReadText(bot.Frame, r, 4, 80), Ocr.ReadText(bot.Frame, r, 3, 80) })
            {
                int slash = t.IndexOf('/');
                if (slash <= 0) continue;
                int cur = Text.FirstInt(t.Substring(0, slash)), max = Text.FirstInt(t.Substring(slash + 1));
                if (cur >= 0 && max >= 100 && cur <= max * 3) return cur;
            }
            return -1;
        }

        static bool PopupOpen(Bot bot) { return bot.Has("ConfirmInvert", Assets.Region("ConfirmInvert.1")); }

        static void Close(Bot bot)
        {
            // Cancel, not Esc twice: a second Esc on the lobby asks to quit the game
            if (PopupOpen(bot)) bot.Click(CancelButton);
            bot.WaitWhile(() => PopupOpen(bot), 3);
            if (PopupOpen(bot)) bot.Press("esc");
            bot.Sleep(400);
        }

        // Converts all the Enkephalin into modules (Charge-Grinder's check_enkephalin, but whenever a module fits).
        public static string Convert(Bot bot)
        {
            if (!Icon(bot).HasValue) Game.GoToDrive(bot);
            var icon = Icon(bot);
            if (!icon.HasValue) throw new InvalidOperationException("No veo el panel de Enkephalin");
            int before = ReadModules(bot), bar = ReadBar(bot);
            var c = icon.Value.Center;
            if (!bot.ClickVerify(new Pt(c.X - 9, c.Y + 44), () => PopupOpen(bot), 2, 3))
                throw new InvalidOperationException("No se abrió la ventana «Charge Enkephalin»");
            bot.Sleep(400);
            bot.Click(ModulesTab);   // never the Use Lunacy tab
            bot.Sleep(500);
            bot.Click(MaxButton);
            bot.Sleep(600);
            bot.Invalidate();
            string content = bot.ReadText(Content, 1.5).ToLowerInvariant();
            if (!content.Contains("module") || content.Contains("lunacy"))
            {
                bot.DebugShot("enkephalin_popup");
                Close(bot);
                throw new InvalidOperationException("La ventana de Enkephalin no muestra la pestaña Modules: cancelado para no gastar Lunacy");
            }
            if (bot.ReadText(Note, 2).ToLowerInvariant().Contains("insufficient"))
            {
                Close(bot);
                return "No hay Enkephalin suficiente para un módulo" + (bar >= 0 ? " (" + bar + ")" : "") + "; módulos: " + before;
            }
            int make = Text.ParseNumber(bot.ReadText(Amount, 2));
            var ok = bot.FindStable("ConfirmInvert", Assets.Region("ConfirmInvert.1"));
            if (!ok.HasValue) { Close(bot); throw new InvalidOperationException("No encuentro el botón Confirm"); }
            bot.Click(ok.Value.Center);
            Game.WaitConnecting(bot, 20);
            bot.Sleep(600);
            if (PopupOpen(bot)) Close(bot);
            bot.Sleep(500);
            int after = ReadModules(bot);
            return "Enkephalin convertida" + (make > 0 ? " (" + make + " módulos)" : "") +
                (before >= 0 && after >= 0 ? ": módulos " + before + " → " + after : "");
        }
    }
}
