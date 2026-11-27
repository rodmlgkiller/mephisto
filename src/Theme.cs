using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Mephisto
{
    // Dark Limbus-like palette and small styled controls.
    public static class Theme
    {
        public static readonly Color Back = Color.FromArgb(18, 17, 16);
        public static readonly Color Panel = Color.FromArgb(29, 27, 25);
        public static readonly Color Panel2 = Color.FromArgb(38, 35, 32);
        public static readonly Color Border = Color.FromArgb(62, 55, 46);
        public static readonly Color Text = Color.FromArgb(236, 228, 214);
        public static readonly Color Muted = Color.FromArgb(160, 150, 136);
        public static readonly Color Gold = Color.FromArgb(222, 168, 66);
        public static readonly Color GoldDark = Color.FromArgb(120, 86, 30);
        public static readonly Color Red = Color.FromArgb(196, 52, 42);
        public static readonly Color Green = Color.FromArgb(74, 170, 110);
        public static readonly Color Input = Color.FromArgb(24, 22, 21);

        public static readonly Font Base = new Font("Segoe UI", 9.5f);
        public static readonly Font Small = new Font("Segoe UI", 8.5f);
        public static readonly Font Bold = new Font("Segoe UI Semibold", 10f);
        public static readonly Font Title = new Font("Segoe UI Black", 15f);
        public static readonly Font Header = new Font("Segoe UI Semibold", 11.5f);
        public static readonly Font Mono = new Font("Consolas", 9f);

        public static Color KindColor(string kind)
        {
            switch (kind)
            {
                case "md": return Color.FromArgb(120, 104, 220);
                case "thread": return Color.FromArgb(66, 176, 120);
                case "exp": return Gold;
                case "rewards": return Color.FromArgb(80, 150, 225);
                case "enkephalin": return Color.FromArgb(214, 92, 92);
                case "mdclaim": return Color.FromArgb(170, 140, 235);
                default: return Color.FromArgb(140, 140, 140);
            }
        }

        public static string KindIcon(string kind)
        {
            switch (kind)
            {
                case "md": return "◈";
                case "thread": return "✶";
                case "exp": return "▲";
                case "rewards": return "✉";
                case "enkephalin": return "⬢";
                case "mdclaim": return "✪";
                default: return "◷";
            }
        }

        public static Button Button(string text, Color accent, int w = 0)
        {
            var b = new FlatButton { Text = text, Accent = accent };
            if (w > 0) b.Width = w;
            return b;
        }

        public static Label Label(string text, bool muted = false, Font font = null)
        {
            return new Label
            {
                Text = text, AutoSize = true, ForeColor = muted ? Muted : Text, BackColor = Color.Transparent,
                Font = font ?? Base, Margin = new Padding(0, 6, 0, 2)
            };
        }

        public static void StyleInput(Control c)
        {
            c.BackColor = Input;
            c.ForeColor = Text;
            c.Font = Base;
            var tb = c as TextBox;
            if (tb != null) tb.BorderStyle = BorderStyle.FixedSingle;
            var cb = c as ComboBox;
            if (cb != null) cb.FlatStyle = FlatStyle.Flat;
            var nu = c as NumericUpDown;
            if (nu != null) nu.BorderStyle = BorderStyle.FixedSingle;
        }
    }

    // Flat button with an accent border that lights up on hover.
    public class FlatButton : Button
    {
        public Color Accent = Theme.Gold;
        bool hover, down;

        public FlatButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Theme.Panel2;
            ForeColor = Theme.Text;
            Font = Theme.Bold;
            Height = 34;
            Width = 120;
            Cursor = Cursors.Hand;
            Margin = new Padding(3);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color bg = !Enabled ? Color.FromArgb(30, 28, 26) : down ? Blend(Theme.Panel2, Accent, 0.45) : hover ? Blend(Theme.Panel2, Accent, 0.22) : Theme.Panel2;
            using (var b = new SolidBrush(Parent != null ? Parent.BackColor : Theme.Back)) g.FillRectangle(b, ClientRectangle);
            using (var path = Round(r, 5))
            {
                using (var b = new SolidBrush(bg)) g.FillPath(b, path);
                using (var p = new Pen(Enabled ? Accent : Theme.Border, hover ? 2f : 1.2f)) g.DrawPath(p, path);
            }
            TextRenderer.DrawText(g, Text, Font, r, Enabled ? Theme.Text : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        public static Color Blend(Color a, Color b, double t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // Simple themed text prompt.
    public class PromptForm : Form
    {
        readonly TextBox box;

        public PromptForm(string title, string message, string value)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            BackColor = Theme.Panel; ForeColor = Theme.Text; Font = Theme.Base;
            ClientSize = new Size(380, 140);
            var lbl = Theme.Label(message);
            lbl.Location = new Point(16, 14);
            box = new TextBox { Text = value ?? "", Location = new Point(18, 44), Width = 344 };
            Theme.StyleInput(box);
            var ok = Theme.Button("Aceptar", Theme.Gold, 110);
            ok.Location = new Point(134, 90);
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            var cancel = Theme.Button("Cancelar", Theme.Border, 110);
            cancel.Location = new Point(252, 90);
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.AddRange(new Control[] { lbl, box, ok, cancel });
            AcceptButton = ok;
            CancelButton = cancel;
        }

        public string Value { get { return box.Text.Trim(); } }

        public static string Ask(IWin32Window owner, string title, string message, string value)
        {
            using (var f = new PromptForm(title, message, value))
                return f.ShowDialog(owner) == DialogResult.OK && f.Value.Length > 0 ? f.Value : null;
        }
    }
}
