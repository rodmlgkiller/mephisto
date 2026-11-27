using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Mephisto
{
    // "Start with Windows": a value under HKCU\...\Run that opens Mephisto hidden in the tray.
    public static class Autostart
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "Mephisto";

        public static bool Enabled
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(Key))
                        return k != null && k.GetValue(Name) != null;
                }
                catch { return false; }
            }
        }

        public static void Set(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (on) k.SetValue(Name, "\"" + Application.ExecutablePath + "\" --tray");
                else if (k.GetValue(Name) != null) k.DeleteValue(Name);
            }
        }
    }

    // A form that shows without taking the focus (offscreen previews for mcli --uishot).
    public class PreviewForm : Form
    {
        protected override bool ShowWithoutActivation { get { return true; } }
    }

    // "Run a preset on open": a countdown on top of everything; the preset runs unless it is cancelled.
    public class StartupPrompt : Form
    {
        readonly Label countLabel;
        readonly Timer timer = new Timer { Interval = 1000 };
        int left;
        public bool Preview;   // --uishot: no countdown, no focus
        protected override bool ShowWithoutActivation { get { return Preview || base.ShowWithoutActivation; } }

        public StartupPrompt(string preset, int seconds, bool gameOpen)
        {
            left = Math.Max(1, seconds);
            Text = "Mephisto";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = true; TopMost = true;
            BackColor = Theme.Panel; ForeColor = Theme.Text; Font = Theme.Base;
            ClientSize = new Size(540, 236);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var title = Theme.Label("Ejecución automática al abrir Mephisto", false, Theme.Header);
            title.ForeColor = Theme.Gold;
            title.Location = new Point(18, 14);
            var msg = new Label
            {
                AutoSize = false, Location = new Point(20, 52), Size = new Size(500, 54), ForeColor = Theme.Text,
                Text = gameOpen
                    ? "Mephisto va a ejecutar el preset «" + preset + "» en Limbus Company."
                    : "Mephisto va a abrir Limbus Company desde Steam, llegar al lobby y ejecutar el preset «" + preset + "»."
            };
            countLabel = new Label { AutoSize = false, Location = new Point(20, 110), Size = new Size(500, 28), ForeColor = Theme.Gold, Font = Theme.Bold };
            var hint = Theme.Label("Si usas el PC mientras juega se pausa, y sigue solo tras 1 minuto sin tocarlo.", true, Theme.Small);
            hint.Location = new Point(20, 142);
            var go = Theme.Button("▶  Ejecutar ya", Theme.Gold, 160);
            go.Location = new Point(ClientSize.Width - 352, 180);
            go.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            var cancel = Theme.Button("✖  Cancelar", Theme.Red, 160);
            cancel.Location = new Point(ClientSize.Width - 180, 180);
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            CancelButton = (IButtonControl)cancel; // Esc cancels; an accidental Enter lands on Cancel too
            Controls.AddRange(new Control[] { title, msg, countLabel, hint, go, cancel });
            ActiveControl = cancel;
            UpdateCount();
            timer.Tick += (s, e) =>
            {
                left--;
                if (left > 0) { UpdateCount(); return; }
                timer.Stop();
                DialogResult = DialogResult.OK;
                Close();
            };
        }

        void UpdateCount() { countLabel.Text = "Empieza en " + left + " s…"; }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (Preview) return;
            timer.Start();
            Activate();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Stop();
            timer.Dispose();
            base.OnFormClosed(e);
        }
    }

    // Edits the list of scheduled runs.
    public class ScheduleForm : Form
    {
        readonly List<Schedule> list;
        readonly ListBox box;
        readonly Panel editor;
        readonly List<string> presets;
        bool loading;

        public ScheduleForm(List<Schedule> schedules)
        {
            list = schedules.Select(s => Json.Deserialize<Schedule>(Json.Serialize(s))).ToList();
            presets = PresetStore.List();
            Text = "Programar ejecuciones";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            BackColor = Theme.Panel; ForeColor = Theme.Text; Font = Theme.Base;
            ClientSize = new Size(760, 470);

            var title = Theme.Label("Tareas programadas", false, Theme.Header);
            title.ForeColor = Theme.Gold;
            title.Location = new Point(16, 12);
            var help = Theme.Label("Mephisto tiene que estar abierto (puede estar en la bandeja) y el PC encendido a esa hora.", true, Theme.Small);
            help.Location = new Point(18, 42);

            box = new ListBox
            {
                Location = new Point(16, 70), Size = new Size(330, 330), BackColor = Theme.Input, ForeColor = Theme.Text,
                BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 46, IntegralHeight = false
            };
            box.DrawItem += DrawItem;
            box.SelectedIndexChanged += (s, e) => BuildEditor();

            var add = Theme.Button("+ Añadir", Theme.Gold, 110);
            add.Location = new Point(16, 410);
            add.Click += (s, e) =>
            {
                var sc = new Schedule { Preset = presets.FirstOrDefault() ?? "" };
                list.Add(sc);
                Refill(list.Count - 1);
            };
            var del = Theme.Button("Quitar", Theme.Red, 110);
            del.Location = new Point(134, 410);
            del.Click += (s, e) =>
            {
                int i = box.SelectedIndex;
                if (i < 0) return;
                list.RemoveAt(i);
                Refill(Math.Min(i, list.Count - 1));
            };

            editor = new Panel { Location = new Point(362, 70), Size = new Size(380, 330), BackColor = Theme.Panel };

            var ok = Theme.Button("Guardar", Theme.Gold, 120);
            ok.Location = new Point(ClientSize.Width - 268, 410);
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            var cancel = Theme.Button("Cancelar", Theme.Border, 120);
            cancel.Location = new Point(ClientSize.Width - 140, 410);
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

            Controls.AddRange(new Control[] { title, help, box, add, del, editor, ok, cancel });
            Refill(list.Count > 0 ? 0 : -1);
        }

        public List<Schedule> Result { get { return list; } }

        void Refill(int select)
        {
            box.Items.Clear();
            foreach (var s in list) box.Items.Add(s.Preset);
            if (select >= 0 && select < box.Items.Count) box.SelectedIndex = select;
            else BuildEditor();
        }

        void DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= list.Count) return;
            var s = list[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var r = e.Bounds;
            using (var b = new SolidBrush(sel ? Theme.Panel2 : Theme.Input)) e.Graphics.FillRectangle(b, r);
            using (var b = new SolidBrush(s.Enabled ? Theme.Gold : Theme.Border)) e.Graphics.FillRectangle(b, r.X, r.Y + 4, 4, r.Height - 8);
            TextRenderer.DrawText(e.Graphics, s.Time + "  " + s.Preset + (s.Enabled ? "" : "  (desactivada)"), Theme.Bold,
                new Rectangle(r.X + 12, r.Y + 4, r.Width - 16, 20), s.Enabled ? Theme.Text : Theme.Muted, TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(e.Graphics, s.Describe(), Theme.Small, new Rectangle(r.X + 12, r.Y + 24, r.Width - 16, 18), Theme.Muted, TextFormatFlags.EndEllipsis);
        }

        void BuildEditor()
        {
            editor.Controls.Clear();
            int i = box.SelectedIndex;
            if (i < 0 || i >= list.Count)
            {
                var l = Theme.Label("Añade una tarea con «+ Añadir».", true);
                l.Location = new Point(4, 4);
                editor.Controls.Add(l);
                return;
            }
            var s = list[i];
            loading = true;
            int y = 0;
            Func<string, Label> label = t => { var l = Theme.Label(t, true); l.Location = new Point(0, y); editor.Controls.Add(l); y += 22; return l; };

            var en = new CheckBox { Text = "Activada", Checked = s.Enabled, ForeColor = Theme.Text, Location = new Point(0, y), AutoSize = true };
            en.CheckedChanged += (o, e) => { s.Enabled = en.Checked; Changed(); };
            editor.Controls.Add(en); y += 30;

            label("Preset");
            var preset = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(0, y), Width = 300 };
            Theme.StyleInput(preset);
            preset.Items.AddRange(presets.Cast<object>().ToArray());
            preset.SelectedItem = presets.FirstOrDefault(p => p == s.Preset);
            preset.SelectedIndexChanged += (o, e) => { s.Preset = (string)preset.SelectedItem; Changed(); };
            editor.Controls.Add(preset); y += 36;

            label("Hora (24 h)");
            var time = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true, Location = new Point(0, y), Width = 100 };
            time.Value = DateTime.Today + s.TimeOfDay;
            time.ValueChanged += (o, e) => { s.Time = time.Value.ToString("HH:mm"); Changed(); };
            editor.Controls.Add(time); y += 36;

            label("Días");
            for (int d = 0; d < 7; d++)
            {
                int dd = d;
                var cb = new CheckBox { Text = Schedule.DayNames[d], Checked = s.DayOn(d), ForeColor = Theme.Text, Location = new Point(d * 48, y), Width = 46 };
                cb.CheckedChanged += (o, e) =>
                {
                    var arr = (s.Days ?? "0000000").PadRight(7, '0').ToCharArray();
                    arr[dd] = cb.Checked ? '1' : '0';
                    s.Days = new string(arr, 0, 7);
                    Changed();
                };
                editor.Controls.Add(cb);
            }
            y += 34;

            var launch = new CheckBox { Text = "Abrir Limbus desde Steam si está cerrado", Checked = s.LaunchGame, ForeColor = Theme.Text, Location = new Point(0, y), AutoSize = true };
            launch.CheckedChanged += (o, e) => { s.LaunchGame = launch.Checked; Changed(); };
            editor.Controls.Add(launch); y += 28;
            var close = new CheckBox { Text = "Cerrar Limbus al terminar", Checked = s.CloseGame, ForeColor = Theme.Text, Location = new Point(0, y), AutoSize = true };
            close.CheckedChanged += (o, e) => { s.CloseGame = close.Checked; Changed(); };
            editor.Controls.Add(close); y += 34;

            var note = Theme.Label("Si te pones a usar el PC mientras juega, se pausa y\nsigue solo cuando lleves 1 minuto sin tocarlo.", true, Theme.Small);
            note.Location = new Point(0, y);
            editor.Controls.Add(note);
            loading = false;
        }

        void Changed()
        {
            if (loading) return;
            box.Invalidate();
        }
    }
}
