using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Mephisto
{
    // 12 sinner buttons; clicking adds the sinner at the end of the deploy order (the badge shows its
    // position), clicking again removes it. Order matters: the game deploys them in that order.
    public class SinnerPicker : Control
    {
        public static readonly string[] Labels = { "Yi Sang", "Faust", "Don Quixote", "Ryōshū", "Meursault", "Hong Lu", "Heathcliff", "Ishmael", "Rodion", "Sinclair", "Outis", "Gregor" };
        readonly List<string> order = new List<string>();   // keys from Assets.SinnerNames
        int hover = -1;
        public event Action<string> Changed;                  // csv in deploy order
        public int MaxSelected = 12;

        public SinnerPicker(string csv)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            foreach (var n in MdData.SplitNames(csv))
            {
                string k = n.ToUpperInvariant().Replace(" ", "").Replace("-", "");
                if (Array.IndexOf(Assets.SinnerNames, k) >= 0 && !order.Contains(k)) order.Add(k);
            }
            Height = 3 * 34 + 8;
            Cursor = Cursors.Hand;
            BackColor = Theme.Panel;
        }

        public string Csv { get { return string.Join(",", order); } }

        Rectangle Cell(int i)
        {
            int cols = 4, w = (Width - 6 * (cols - 1)) / cols;
            return new Rectangle((i % cols) * (w + 6), (i / cols) * 36, w, 30);
        }

        int HitTest(Point p)
        {
            for (int i = 0; i < 12; i++) if (Cell(i).Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e) { int h = HitTest(e.Location); if (h != hover) { hover = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            int i = HitTest(e.Location);
            if (i < 0) return;
            string k = Assets.SinnerNames[i];
            if (order.Contains(k)) order.Remove(k);
            else if (order.Count < MaxSelected) order.Add(k);
            Invalidate();
            var h = Changed;
            if (h != null) h(Csv);
            base.OnMouseClick(e);
        }

        public void Set(IEnumerable<string> keys)
        {
            order.Clear();
            order.AddRange(keys.Where(k => Array.IndexOf(Assets.SinnerNames, k) >= 0).Distinct());
            Invalidate();
            var h = Changed;
            if (h != null) h(Csv);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            for (int i = 0; i < 12; i++)
            {
                var r = Cell(i);
                int pos = order.IndexOf(Assets.SinnerNames[i]);
                bool on = pos >= 0;
                var bg = on ? FlatButton.Blend(Theme.Panel2, Theme.Gold, 0.25) : i == hover ? FlatButton.Blend(Theme.Panel2, Theme.Gold, 0.1) : Theme.Input;
                using (var path = FlatButton.Round(r, 4))
                {
                    using (var b = new SolidBrush(bg)) g.FillPath(b, path);
                    using (var p = new Pen(on ? Theme.Gold : Theme.Border)) g.DrawPath(p, path);
                }
                var textRect = new Rectangle(r.X + (on ? 24 : 6), r.Y, r.Width - (on ? 26 : 8), r.Height);
                TextRenderer.DrawText(g, Labels[i], Theme.Small, textRect, on ? Theme.Text : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                if (on)
                {
                    var badge = new Rectangle(r.X + 4, r.Y + 6, 18, 18);
                    using (var b = new SolidBrush(Theme.Gold)) g.FillEllipse(b, badge);
                    TextRenderer.DrawText(g, (pos + 1).ToString(), Theme.Small, badge, Theme.Back, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }
        }
    }

    // Gift icons that toggle on click (gold frame = chosen). Used for "buy these gifts in shops".
    public class GiftPicker : Control
    {
        readonly List<string> ids;
        readonly List<string> chosen = new List<string>();
        readonly ToolTip tip = new ToolTip();
        int hover = -1;
        const int Cell = 46, Gap = 6;
        public event Action<string> Changed;

        public GiftPicker(IEnumerable<string> gifts, string csv)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            ids = gifts.Where(Assets.Has).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var n in MdData.SplitNames(csv)) if (ids.Contains(n, StringComparer.OrdinalIgnoreCase)) chosen.Add(n);
            Cursor = Cursors.Hand;
            BackColor = Theme.Panel;
            Height = Cell + 4;
        }

        public string Csv { get { return string.Join(",", chosen); } }

        int Cols { get { return Math.Max(1, (Width + Gap) / (Cell + Gap)); } }

        protected override void OnResize(EventArgs e)
        {
            int rows = Math.Max(1, (ids.Count + Cols - 1) / Cols);
            int h = rows * (Cell + Gap);
            if (Height != h) Height = h;
            base.OnResize(e);
        }

        Rectangle CellRect(int i) { return new Rectangle((i % Cols) * (Cell + Gap), (i / Cols) * (Cell + Gap), Cell, Cell); }

        int HitTest(Point p) { for (int i = 0; i < ids.Count; i++) if (CellRect(i).Contains(p)) return i; return -1; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h != hover) { hover = h; Invalidate(); tip.SetToolTip(this, h >= 0 ? ids[h] : ""); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            int i = HitTest(e.Location);
            if (i < 0) return;
            string id = ids[i];
            int at = chosen.FindIndex(c => c.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) chosen.RemoveAt(at); else chosen.Add(id);
            Invalidate();
            var h = Changed;
            if (h != null) h(Csv);
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            for (int i = 0; i < ids.Count; i++)
            {
                var r = CellRect(i);
                bool on = chosen.Any(c => c.Equals(ids[i], StringComparison.OrdinalIgnoreCase));
                var img = GiftIcons.Get(ids[i]);
                if (img != null) g.DrawImage(img, r);
                if (!on)
                    using (var b = new SolidBrush(Color.FromArgb(i == hover ? 70 : 130, Theme.Back))) g.FillRectangle(b, r);
                using (var p = new Pen(on ? Theme.Gold : i == hover ? Theme.Muted : Theme.Border, on ? 3 : 1))
                    g.DrawRectangle(p, r.X + 1, r.Y + 1, r.Width - 3, r.Height - 3);
            }
        }
    }

    // Fusion recipes as rows (tick + ingredient icons → result icon). Only ticked recipes are ever fused.
    public class RecipeList : Control
    {
        readonly List<Recipe> recipes;
        readonly List<string> chosen = new List<string>();
        int hover = -1;
        const int RowH = 40, IconSize = 34;
        public event Action<string> Changed;

        public RecipeList(IEnumerable<Recipe> list, string csv)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            recipes = list.ToList();
            foreach (var n in MdData.SplitNames(csv)) if (recipes.Any(r => r.Result.Equals(n, StringComparison.OrdinalIgnoreCase))) chosen.Add(n);
            Height = Math.Max(1, recipes.Count) * RowH;
            Cursor = Cursors.Hand;
            BackColor = Theme.Panel;
        }

        public string Csv { get { return string.Join(",", chosen); } }

        protected override void OnMouseMove(MouseEventArgs e) { int h = e.Y / RowH; if (h >= recipes.Count) h = -1; if (h != hover) { hover = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            int i = e.Y / RowH;
            if (i < 0 || i >= recipes.Count) return;
            string id = recipes[i].Result;
            int at = chosen.FindIndex(c => c.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) chosen.RemoveAt(at); else chosen.Add(id);
            Invalidate();
            var h = Changed;
            if (h != null) h(Csv);
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < recipes.Count; i++)
            {
                var rc = recipes[i];
                int y = i * RowH;
                bool on = chosen.Any(c => c.Equals(rc.Result, StringComparison.OrdinalIgnoreCase));
                if (i == hover) using (var b = new SolidBrush(Theme.Panel2)) g.FillRectangle(b, 0, y, Width, RowH - 2);
                var box = new Rectangle(4, y + (RowH - 18) / 2, 18, 18);
                using (var p = new Pen(on ? Theme.Gold : Theme.Border, 2)) g.DrawRectangle(p, box);
                if (on) using (var p = new Pen(Theme.Gold, 3)) g.DrawLines(p, new[] { new Point(box.X + 4, box.Y + 9), new Point(box.X + 8, box.Y + 14), new Point(box.X + 15, box.Y + 4) });
                int x = 30;
                for (int k = 0; k < rc.Parts.Length; k++)
                {
                    DrawIcon(g, rc.Parts[k], x, y + 3);
                    x += IconSize + 2;
                    if (k < rc.Parts.Length - 1) { TextRenderer.DrawText(g, "+", Theme.Small, new Rectangle(x, y, 12, RowH), Theme.Muted, TextFormatFlags.VerticalCenter); x += 12; }
                }
                TextRenderer.DrawText(g, "→", Theme.Bold, new Rectangle(x, y, 20, RowH), Theme.Gold, TextFormatFlags.VerticalCenter);
                x += 22;
                DrawIcon(g, rc.Result, x, y + 3);
                x += IconSize + 6;
                TextRenderer.DrawText(g, rc.Result + (rc.Hard ? " (Difícil)" : ""), Theme.Small, new Rectangle(x, y, Math.Max(10, Width - x), RowH),
                    on ? Theme.Text : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
        }

        static void DrawIcon(Graphics g, string id, int x, int y)
        {
            var img = GiftIcons.Get(id);
            var r = new Rectangle(x, y, IconSize, IconSize);
            if (img != null) g.DrawImage(img, r);
            else using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, r);
        }
    }

    // A small icon strip for a fusion recipe: ingredients + "→" + result (icons from the gift templates).
    public static class GiftIcons
    {
        static readonly Dictionary<string, Image> cache = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);

        public static Image Get(string name)
        {
            Image img;
            if (cache.TryGetValue(name, out img)) return img;
            try
            {
                if (Assets.Has(name))
                    using (var fs = new FileStream(Assets.PathOf(name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        img = new Bitmap(Image.FromStream(fs));
            }
            catch { img = null; }
            cache[name] = img;
            return img;
        }
    }
}
