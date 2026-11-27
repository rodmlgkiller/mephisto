using System;

namespace Mephisto
{
    // The game's UI style (2026-11 update): lobby ↻ button → PREVIEW → "Change UI Style" → MODE Default / Dark →
    // "✓ Change" (applied at once, no popup) → ← back. Mephisto's templates are of the Default style: with Dark the
    // bottom bar, frames and buttons look different. With Settings.FixUiStyle a run switches Dark to Default when it
    // finds it, and the Runner puts Dark back when the run ends.
    public static class UiStyle
    {
        static readonly Pt ChangeSkinButton = new Pt(1430, 186), StyleTab = new Pt(155, 215),
            DefaultMode = new Pt(1635, 150), DarkMode = new Pt(1635, 280), ChangeButton = new Pt(1765, 1015),
            BackButton = new Pt(66, 70), DarkWindowTab = new Pt(1236, 990);

        // Bottom bar (lobby, Drive, Sinners...): plain "Sinners" text only exists in the Dark style.
        public static bool IsDark(Bot bot) { return bot.Has("ui_dark_sinners"); }

        // Default style bottom bar.
        public static bool IsDefault(Bot bot) { return bot.Has("Drive") || bot.Has("Window"); }

        // Called where a screen with the bottom bar is expected: switches Dark to Default if allowed, else explains.
        public static void Check(Bot bot)
        {
            if (!IsDark(bot)) return;
            if (!bot.FixUiStyle)
                throw new InvalidOperationException("La interfaz del juego está en estilo «Dark» y Mephisto solo reconoce el estilo «Default». " +
                    "Cámbialo (botón ↻ del vestíbulo → Change UI Style) o activa en Opciones «Estilo «Dark» del juego: pasar a «Default» mientras juega».");
            Log.Info("  la interfaz está en estilo Dark: la paso a Default mientras juego (al terminar la dejo como estaba)");
            Switch(bot, false);
            bot.UiStyleSwitched = true;
        }

        // At the end of a run: back to Dark if this run changed it.
        public static void Restore(Bot bot)
        {
            bot.UiStyleSwitched = false;
            Game.GoToDrive(bot);
            Switch(bot, true);
            Log.Info("  estilo de la interfaz devuelto a Dark");
        }

        // mcli --uistyle: the same switch the runs use
        public static void Set(Bot bot, bool dark) { Switch(bot, dark); }

        static void Switch(Bot bot, bool toDark)
        {
            string what = toDark ? "Dark" : "Default";
            bot.Report("Cambiando el estilo de la interfaz a " + what);
            bool open = false;
            for (int attempt = 0; attempt < 3 && !open; attempt++)
            {
                // the ↻ "change skin" button only exists in the Window (lobby)
                bot.Invalidate();
                var w = bot.Find("Window");
                if (w.HasValue) bot.Click(w.Value.Center);
                else if (IsDark(bot)) bot.Click(DarkWindowTab);
                bot.Sleep(2500);
                bot.Click(ChangeSkinButton);
                open = bot.WaitFor("ui_preview", 6);
            }
            if (!open)
            {
                bot.DebugShot("ui_style");
                throw new InvalidOperationException("No se abrió la pantalla para cambiar el estilo de la interfaz");
            }
            bot.Sleep(800);
            bot.Click(StyleTab);                 // the PREVIEW may open on the BGM or Loading Art tab
            bot.Sleep(700);
            bot.Click(toDark ? DarkMode : DefaultMode);
            bot.Sleep(900);
            bot.Click(ChangeButton);             // disabled if that mode is already in use: harmless
            bot.Sleep(1500);
            if (bot.Has("ConfirmInvert")) { bot.ClickStable("ConfirmInvert"); bot.Sleep(1000); }
            Game.WaitConnecting(bot, 15);
            bot.Click(BackButton);
            bot.WaitWhile(() => bot.Has("ui_preview"), 6, null, 0.3);
            Func<bool> done = () => toDark ? IsDark(bot) : IsDefault(bot);
            if (!bot.WaitUntil(done, 8, null, 0.4))
            {
                bot.DebugShot("ui_style");
                throw new InvalidOperationException("No pude cambiar el estilo de la interfaz a " + what);
            }
        }
    }
}
