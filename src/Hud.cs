using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Mephisto
{
    // Small always-on-top status strip over the game. Click-through, never takes focus,
    // and excluded from screen capture so the bot never sees it.
    public class Hud : Form
    {
        string line1 = "MEPHISTO", line2 = "", line3 = "F8 pausa · F10 detener";
        bool paused;
        public bool ExcludedFromCapture { get; private set; }

        public Hud()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(16, 15, 14);
            Size = new Size(620, 62);
            Opacity = 0.92;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | 0x8; // 0x8 = WS_EX_TOPMOST
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { ExcludedFromCapture = Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE); } catch { }
        }

        public void Place()
        {
            var r = GameWindow.ClientRect;
            if (r.Width <= 0) r = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            Location = new Point(r.X + (r.Width - Width) / 2, r.Y + 4);
        }

        public void SetText(string title, string status, bool isPaused, string hint)
        {
            line1 = title ?? line1;
            line2 = status ?? "";
            paused = isPaused;
            line3 = hint ?? line3;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            var accent = paused ? Theme.Red : Theme.Gold;
            using (var p = new Pen(accent, 2)) g.DrawRectangle(p, 1, 1, Width - 3, Height - 3);
            using (var b = new SolidBrush(accent)) g.FillRectangle(b, 0, 0, 6, Height);
            TextRenderer.DrawText(g, line1, Theme.Bold, new Rectangle(16, 5, Width - 24, 20), accent, TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, line2, Theme.Base, new Rectangle(16, 24, Width - 24, 18), Theme.Text, TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, line3, Theme.Small, new Rectangle(16, 42, Width - 24, 16), Theme.Muted, TextFormatFlags.EndEllipsis);
        }
    }
}
