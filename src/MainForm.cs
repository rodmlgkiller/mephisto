using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Mephisto
{
    public class MainForm : Form
    {
        readonly Settings settings = Settings.Load();
        readonly Runner runner = new Runner();
        Preset preset;
        Hud hud;
        string autoRun;
        bool loadingEditor;
        DateTime runStarted;
        readonly Dictionary<int, string> stepMarks = new Dictionary<int, string>(); // index -> "run" / "ok" / "fail"

        ListBox presetList;
        ListBox stepList;
        Panel editor;
        TextBox logBox;
        Label gameLabel, nextLabel, statusLabel, stepsTitle, savedLabel;
        FlatButton runBtn, pauseBtn, stopBtn;
        CheckBox stopOnError, closeGame, convertEnk;
        readonly Timer timer = new Timer { Interval = 500 };
        readonly ToolTip tips = new ToolTip { AutoPopDelay = 15000, InitialDelay = 400 };

        const int HK_PAUSE = 1, HK_RUN = 2, HK_STOP = 3;

        public MainForm(string autoRunPreset = null)
        {
            autoRun = autoRunPreset;
            Text = "Mephisto — piloto automático para Limbus Company";
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            Font = Theme.Base;
            MinimumSize = new Size(1080, 700);
            Size = new Size(1240, 820);
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            PresetStore.EnsureExamples();
            Build();
            WireRunner();
            Log.Line += OnLogLine;
            timer.Tick += (s, e) => Tick();
            timer.Start();
            ReloadPresets(string.IsNullOrEmpty(autoRun) ? settings.LastPreset : autoRun);
            BuildTray();
            // "run a preset on open" (also when Windows starts Mephisto hidden in the tray): once the message loop runs
            if (settings.RunOnOpen && string.IsNullOrEmpty(autoRun))
            {
                var once = new Timer { Interval = 2500 };
                once.Tick += (s, e) => { once.Stop(); once.Dispose(); RunOnOpen(); };
                once.Start();
            }
        }

        // ======================= run on open =======================
        // Countdown popup; unless cancelled, opens Limbus if needed and runs the chosen preset (like a scheduled run).
        void RunOnOpen()
        {
            if (snapshot || IsDisposed || runner.Busy || !settings.RunOnOpen) return;
            string name = string.IsNullOrEmpty(settings.OpenPreset) ? settings.LastPreset : settings.OpenPreset;
            var p = string.IsNullOrEmpty(name) ? null : PresetStore.Load(name);
            if (p == null) { Log.Warn("Ejecución al abrir: no existe el preset \"" + name + "\""); return; }
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            if (settings.OpenOncePerDay && settings.OpenLastRun == today)
            {
                Log.Info("Ejecución al abrir: \"" + p.Name + "\" ya se hizo hoy");
                return;
            }
            DialogResult answer;
            using (var dlg = new StartupPrompt(p.Name, settings.OpenDelaySec, GameWindow.Exists))
                answer = dlg.ShowDialog();
            if (answer != DialogResult.OK) { Log.Info("Ejecución al abrir cancelada"); return; }
            if (runner.Busy) return;
            settings.OpenLastRun = today;
            settings.Save();
            Log.Info("Ejecución al abrir: \"" + p.Name + "\"");
            ReloadPresets(p.Name);
            StartRun(true, true, null);
        }

        // ======================= tray & schedules =======================
        NotifyIcon tray;
        bool exiting, startHidden;
        int scheduleTicks;

        public MainForm(string autoRunPreset, bool hidden) : this(autoRunPreset) { startHidden = hidden; }

        protected override void SetVisibleCore(bool value)
        {
            // started by Windows: stay in the tray until the user opens the window
            if (startHidden && !IsHandleCreated) { CreateHandle(); value = false; }
            base.SetVisibleCore(value);
        }

        void BuildTray()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Abrir Mephisto", null, (s, e) => ShowMain());
            menu.Items.Add("Programar ejecuciones...", null, (s, e) => { ShowMain(); ShowSchedules(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Salir", null, (s, e) => { exiting = true; Close(); });
            tray = new NotifyIcon { Icon = Icon, Text = "Mephisto", Visible = true, ContextMenuStrip = menu };
            tray.DoubleClick += (s, e) => ShowMain();
        }

        void ShowMain()
        {
            startHidden = false;
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        void ShowSchedules()
        {
            using (var f = new ScheduleForm(settings.Schedules ?? new List<Schedule>()))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                settings.Schedules = f.Result;
                settings.Save();
                if (settings.Schedules.Any(s => s.Enabled) && !Autostart.Enabled &&
                    MessageBox.Show(this, "¿Abrir Mephisto al iniciar Windows (en la bandeja) para que las tareas se ejecuten aunque no lo abras tú?",
                        "Mephisto", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    try { Autostart.Set(true); settings.StartWithWindows = true; settings.CloseToTray = true; settings.Save(); }
                    catch (Exception e) { MessageBox.Show(this, "No se pudo activar el inicio con Windows: " + e.Message, "Mephisto"); }
                }
            }
            UpdateNextLabel();
        }

        // Checked every few seconds from the UI timer.
        void CheckSchedules()
        {
            if (settings.Schedules == null || runner.Busy) return;
            var now = DateTime.Now;
            foreach (var sc in settings.Schedules)
            {
                if (!sc.Due(now)) continue;
                sc.LastRun = now.ToString("yyyy-MM-dd");
                settings.Save();
                var p = PresetStore.Load(sc.Preset);
                if (p == null) { Log.Warn("Tarea programada: no existe el preset \"" + sc.Preset + "\""); continue; }
                Log.Info("Tarea programada de las " + sc.Time + ": \"" + sc.Preset + "\"");
                if (tray != null) tray.ShowBalloonTip(5000, "Mephisto", "Empieza la tarea programada: " + sc.Preset, ToolTipIcon.Info);
                ReloadPresets(p.Name);
                StartRun(true, sc.LaunchGame, sc.CloseGame);
                return;
            }
        }

        void UpdateNextLabel()
        {
            var next = NextScheduled();
            nextLabel.Text = next == null ? "" : "Próxima tarea: " + next;
        }

        string NextScheduled()
        {
            if (settings.Schedules == null) return null;
            var now = DateTime.Now;
            DateTime best = DateTime.MaxValue;
            string what = null;
            foreach (var sc in settings.Schedules.Where(s => s.Enabled && !string.IsNullOrEmpty(s.Preset)))
                for (int d = 0; d < 8; d++)
                {
                    var day = now.Date.AddDays(d);
                    if (!sc.DayOn(Schedule.DayIndex(day))) continue;
                    var at = day + sc.TimeOfDay;
                    if (at < now && !(d == 0 && sc.Due(now))) continue;
                    if (at < best) { best = at; what = (d == 0 ? "hoy" : d == 1 ? "mañana" : at.ToString("ddd", new System.Globalization.CultureInfo("es-ES"))) + " " + sc.Time + " · " + sc.Preset; }
                    break;
                }
            return what;
        }

        // ======================= layout =======================
        void Build()
        {
            // header
            var header = new Panel { Dock = DockStyle.Top, Height = 66, BackColor = Theme.Panel };
            header.Paint += (s, e) =>
            {
                using (var b = new SolidBrush(Theme.Gold)) e.Graphics.FillRectangle(b, 0, header.Height - 2, header.Width, 2);
            };
            var title = new Label { Text = "MEPHISTO", Font = Theme.Title, ForeColor = Theme.Gold, AutoSize = true, Location = new Point(16, 8), BackColor = Color.Transparent };
            var sub = new Label { Text = "Mirror Dungeon · Luxcavation de Hilo y EXP · secuencias guardadas", ForeColor = Theme.Muted, AutoSize = true, Location = new Point(19, 40), BackColor = Color.Transparent, Font = Theme.Small };
            gameLabel = new Label { AutoSize = false, Width = 470, Height = 22, TextAlign = ContentAlignment.MiddleRight, Anchor = AnchorStyles.Top | AnchorStyles.Right, ForeColor = Theme.Muted, BackColor = Color.Transparent };
            nextLabel = new Label { AutoSize = false, Width = 470, Height = 20, TextAlign = ContentAlignment.MiddleRight, Anchor = AnchorStyles.Top | AnchorStyles.Right, ForeColor = Theme.Muted, BackColor = Color.Transparent, Font = Theme.Small };
            var optBtn = Theme.Button("⚙ Opciones", Theme.Border, 120);
            optBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            optBtn.Click += (s, e) => ShowOptions();
            var schedBtn = Theme.Button("⏰ Programar", Theme.Gold, 130);
            schedBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            schedBtn.Click += (s, e) => ShowSchedules();
            header.Controls.AddRange(new Control[] { title, sub, gameLabel, nextLabel, optBtn, schedBtn });
            header.Resize += (s, e) =>
            {
                optBtn.Location = new Point(header.Width - optBtn.Width - 14, 16);
                schedBtn.Location = new Point(optBtn.Left - schedBtn.Width - 8, 16);
                gameLabel.Location = new Point(schedBtn.Left - gameLabel.Width - 12, 10);
                nextLabel.Location = new Point(schedBtn.Left - nextLabel.Width - 12, 34);
            };

            // run bar
            var runBar = new Panel { Dock = DockStyle.Bottom, Height = 64, BackColor = Theme.Panel };
            runBtn = (FlatButton)Theme.Button("▶  EJECUTAR  (F9)", Theme.Gold, 200);
            runBtn.Height = 44; runBtn.Location = new Point(14, 10); runBtn.Font = Theme.Header;
            runBtn.Click += (s, e) => StartRun();
            pauseBtn = (FlatButton)Theme.Button("⏸  Pausa (F8)", Theme.Border, 150);
            pauseBtn.Height = 44; pauseBtn.Location = new Point(222, 10); pauseBtn.Enabled = false;
            pauseBtn.Click += (s, e) => TogglePause();
            stopBtn = (FlatButton)Theme.Button("■  Detener (F10)", Theme.Red, 160);
            stopBtn.Height = 44; stopBtn.Location = new Point(380, 10); stopBtn.Enabled = false;
            stopBtn.Click += (s, e) => runner.Stop();
            statusLabel = new Label { Location = new Point(560, 12), AutoSize = false, Height = 42, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, ForeColor = Theme.Text, Text = "Listo.", TextAlign = ContentAlignment.MiddleLeft };
            runBar.Controls.AddRange(new Control[] { runBtn, pauseBtn, stopBtn, statusLabel });
            runBar.Resize += (s, e) => statusLabel.Width = runBar.Width - statusLabel.Left - 14;

            // log
            var logPanel = new Panel { Dock = DockStyle.Bottom, Height = 128, BackColor = Theme.Back, Padding = new Padding(12, 4, 12, 6) };
            logBox = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = Theme.Input, ForeColor = Theme.Muted, Font = Theme.Mono, BorderStyle = BorderStyle.FixedSingle, WordWrap = false };
            logPanel.Controls.Add(logBox);

            // three columns
            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Theme.Back, Padding = new Padding(8) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 276));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 400));
            body.Controls.Add(BuildPresetColumn(), 0, 0);
            body.Controls.Add(BuildStepColumn(), 1, 0);
            body.Controls.Add(BuildEditorColumn(), 2, 0);

            Controls.Add(body);
            Controls.Add(logPanel);
            Controls.Add(runBar);
            Controls.Add(header);
        }

        Panel Card(string caption, out Panel content)
        {
            var card = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel, Margin = new Padding(6), Padding = new Padding(12, 40, 12, 12) };
            card.Paint += (s, e) =>
            {
                TextRenderer.DrawText(e.Graphics, caption, Theme.Header, new Point(12, 10), Theme.Gold);
                using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, card.Width - 1, card.Height - 1);
            };
            content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel };
            card.Controls.Add(content);
            return card;
        }

        Control BuildPresetColumn()
        {
            Panel c;
            var card = Card("PRESETS", out c);
            presetList = new ListBox
            {
                Dock = DockStyle.Fill, BackColor = Theme.Input, ForeColor = Theme.Text, BorderStyle = BorderStyle.None,
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 34, Font = Theme.Bold, IntegralHeight = false
            };
            presetList.DrawItem += DrawPresetItem;
            presetList.SelectedIndexChanged += (s, e) => { if (presetList.SelectedItem != null) LoadPreset((string)presetList.SelectedItem); };
            presetList.DoubleClick += (s, e) => StartRun();

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 240, FlowDirection = FlowDirection.LeftToRight, BackColor = Theme.Panel, Padding = new Padding(0, 8, 0, 0) };
            var bNew = Theme.Button("Nuevo", Theme.Gold, 110);
            bNew.Click += (s, e) => NewPreset();
            var bDup = Theme.Button("Duplicar", Theme.Border, 110);
            bDup.Click += (s, e) => DuplicatePreset();
            var bRen = Theme.Button("Renombrar", Theme.Border, 110);
            bRen.Click += (s, e) => RenamePreset();
            var bDel = Theme.Button("Borrar", Theme.Red, 110);
            bDel.Click += (s, e) => DeletePreset();
            var bLnk = Theme.Button("Acceso directo al Escritorio", Theme.Border, 226);
            bLnk.Click += (s, e) => CreateShortcut();
            tips.SetToolTip(bLnk, "Crea un icono en el Escritorio que abre Mephisto y ejecuta este preset directamente.");
            stopOnError = new CheckBox { Text = "Parar si un paso falla", ForeColor = Theme.Text, AutoSize = true, Margin = new Padding(3, 8, 3, 0) };
            closeGame = new CheckBox { Text = "Cerrar el juego al terminar", ForeColor = Theme.Text, AutoSize = true, Margin = new Padding(3, 2, 3, 0) };
            convertEnk = new CheckBox { Text = "Pasar Enkephalin a módulos", ForeColor = Theme.Text, AutoSize = true, Margin = new Padding(3, 2, 3, 0) };
            tips.SetToolTip(convertEnk, "Antes de cada Mirror Dungeon o Luxcavation pasa la Enkephalin acumulada a módulos (nunca usa Lunacy). " +
                "Si aun así no hay módulos suficientes, el paso se salta.");
            stopOnError.CheckedChanged += (s, e) => { if (!loadingEditor && preset != null) { preset.StopOnError = stopOnError.Checked; SavePreset(); } };
            closeGame.CheckedChanged += (s, e) => { if (!loadingEditor && preset != null) { preset.CloseGameAtEnd = closeGame.Checked; SavePreset(); } };
            convertEnk.CheckedChanged += (s, e) => { if (!loadingEditor && preset != null) { preset.ConvertEnkephalin = convertEnk.Checked; SavePreset(); } };
            buttons.Controls.AddRange(new Control[] { bNew, bDup, bRen, bDel, bLnk, stopOnError, closeGame, convertEnk });

            c.Controls.Add(presetList);
            c.Controls.Add(buttons);
            return card;
        }

        void DrawPresetItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var r = e.Bounds;
            using (var b = new SolidBrush(sel ? Theme.Panel2 : Theme.Input)) e.Graphics.FillRectangle(b, r);
            if (sel) using (var b = new SolidBrush(Theme.Gold)) e.Graphics.FillRectangle(b, r.X, r.Y + 4, 4, r.Height - 8);
            TextRenderer.DrawText(e.Graphics, (string)presetList.Items[e.Index], Theme.Bold, new Rectangle(r.X + 14, r.Y, r.Width - 16, r.Height),
                sel ? Theme.Gold : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        Control BuildStepColumn()
        {
            Panel c;
            var card = Card("SECUENCIA", out c);
            stepsTitle = new Label { Dock = DockStyle.Top, Height = 22, ForeColor = Theme.Muted, Font = Theme.Small };
            var add = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 84, BackColor = Theme.Panel, WrapContents = true };
            foreach (var kind in new[] { "md", "thread", "exp", "mdclaim", "rewards", "enkephalin", "wait" })
            {
                string k = kind;
                string label = k == "md" ? "+ Mirror Dungeon" : k == "thread" ? "+ Lux de Hilo" : k == "exp" ? "+ Lux de EXP" : k == "rewards" ? "+ Misiones del pase" :
                    k == "enkephalin" ? "+ Enkephalin" : k == "mdclaim" ? "+ Recompensas MD" : "+ Esperar";
                var b = Theme.Button(label, Theme.KindColor(k), k == "md" || k == "mdclaim" || k == "rewards" ? 160 : 128);
                b.Click += (s, e) => AddStep(k);
                add.Controls.Add(b);
            }
            // grow to as many rows as the buttons need at the current width
            add.Resize += (s, e) => { int h = add.GetPreferredSize(new Size(add.Width, 0)).Height; if (h > 0 && h != add.Height) add.Height = h; };
            stepList = new ListBox
            {
                Dock = DockStyle.Fill, BackColor = Theme.Input, ForeColor = Theme.Text, BorderStyle = BorderStyle.None,
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 62, IntegralHeight = false
            };
            stepList.DrawItem += DrawStepItem;
            stepList.SelectedIndexChanged += (s, e) => BuildEditor();
            stepList.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) RemoveStep(); };

            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, BackColor = Theme.Panel, Padding = new Padding(0, 6, 0, 0) };
            var up = Theme.Button("▲ Subir", Theme.Border, 92); up.Click += (s, e) => MoveStep(-1);
            var down = Theme.Button("▼ Bajar", Theme.Border, 92); down.Click += (s, e) => MoveStep(1);
            var dup = Theme.Button("Duplicar", Theme.Border, 92); dup.Click += (s, e) => DuplicateStep();
            var toggle = Theme.Button("On / Off", Theme.Border, 92); toggle.Click += (s, e) => ToggleStep();
            var del = Theme.Button("Quitar", Theme.Red, 92); del.Click += (s, e) => RemoveStep();
            row.Controls.AddRange(new Control[] { up, down, dup, toggle, del });

            c.Controls.Add(stepList);
            c.Controls.Add(row);
            c.Controls.Add(add);
            c.Controls.Add(stepsTitle);
            return card;
        }

        void DrawStepItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || preset == null || e.Index >= preset.Steps.Count) return;
            var s = preset.Steps[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var g = e.Graphics;
            var r = new Rectangle(e.Bounds.X + 2, e.Bounds.Y + 3, e.Bounds.Width - 4, e.Bounds.Height - 6);
            var kc = Theme.KindColor(s.Kind);
            using (var b = new SolidBrush(Theme.Input)) g.FillRectangle(b, e.Bounds);
            using (var b = new SolidBrush(sel ? Theme.Panel2 : Color.FromArgb(31, 29, 27))) g.FillRectangle(b, r);
            using (var b = new SolidBrush(s.Enabled ? kc : Theme.Border)) g.FillRectangle(b, r.X, r.Y, 6, r.Height);
            if (sel) using (var p = new Pen(kc)) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
            var fg = s.Enabled ? Theme.Text : Theme.Muted;
            TextRenderer.DrawText(g, Theme.KindIcon(s.Kind), Theme.Title, new Rectangle(r.X + 14, r.Y, 36, r.Height), s.Enabled ? kc : Theme.Muted, TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, (e.Index + 1) + ". " + s.KindName + (s.Enabled ? "" : "  (desactivado)"), Theme.Bold, new Rectangle(r.X + 52, r.Y + 8, r.Width - 150, 22), fg, TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, s.Summary, Theme.Small, new Rectangle(r.X + 52, r.Y + 31, r.Width - 150, 20), Theme.Muted, TextFormatFlags.EndEllipsis);
            string mark;
            if (stepMarks.TryGetValue(e.Index, out mark))
            {
                string txt = mark == "run" ? "► EN CURSO" : mark == "ok" ? "✔ HECHO" : "✖ ERROR";
                var col = mark == "run" ? Theme.Gold : mark == "ok" ? Theme.Green : Theme.Red;
                TextRenderer.DrawText(g, txt, Theme.Bold, new Rectangle(r.Right - 120, r.Y, 112, r.Height), col, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
            }
        }

        Control BuildEditorColumn()
        {
            Panel c;
            var card = Card("AJUSTES DEL PASO", out c);
            editor = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Panel };
            savedLabel = new Label { Dock = DockStyle.Bottom, Height = 20, ForeColor = Theme.Muted, Font = Theme.Small, TextAlign = ContentAlignment.MiddleRight };
            c.Controls.Add(editor);
            c.Controls.Add(savedLabel);
            return card;
        }

        // ======================= presets =======================
        void ReloadPresets(string select)
        {
            presetList.Items.Clear();
            foreach (var n in PresetStore.List()) presetList.Items.Add(n);
            int i = -1;
            if (!string.IsNullOrEmpty(select))
                for (int k = 0; k < presetList.Items.Count; k++)
                    if (string.Equals((string)presetList.Items[k], select, StringComparison.OrdinalIgnoreCase)) i = k;
            if (i < 0 && presetList.Items.Count > 0) i = 0;
            if (i >= 0) presetList.SelectedIndex = i;
            else { preset = null; RefreshSteps(); BuildEditor(); }
        }

        void LoadPreset(string name)
        {
            preset = PresetStore.Load(name) ?? new Preset { Name = name };
            settings.LastPreset = preset.Name;
            if (!snapshot) settings.Save(); // --uishot must not change the user's settings
            stepMarks.Clear();
            loadingEditor = true;
            stopOnError.Checked = preset.StopOnError;
            closeGame.Checked = preset.CloseGameAtEnd;
            convertEnk.Checked = preset.ConvertEnkephalin;
            loadingEditor = false;
            RefreshSteps();
            if (stepList.Items.Count > 0) stepList.SelectedIndex = 0;
            else BuildEditor();
        }

        void SavePreset()
        {
            if (preset == null) return;
            try
            {
                PresetStore.Save(preset);
                savedLabel.Text = "Guardado " + DateTime.Now.ToString("HH:mm:ss") + " ✔";
            }
            catch (Exception e) { savedLabel.Text = "No se pudo guardar: " + e.Message; }
        }

        void NewPreset()
        {
            string name = PromptForm.Ask(this, "Nuevo preset", "Nombre del preset:", "Mi rutina");
            if (name == null) return;
            if (PresetStore.Exists(name)) { MessageBox.Show(this, "Ya existe un preset con ese nombre.", "Mephisto"); return; }
            var p = new Preset { Name = name };
            PresetStore.Save(p);
            ReloadPresets(name);
        }

        void DuplicatePreset()
        {
            if (preset == null) return;
            string name = PromptForm.Ask(this, "Duplicar preset", "Nombre de la copia:", preset.Name + " (copia)");
            if (name == null) return;
            if (PresetStore.Exists(name)) { MessageBox.Show(this, "Ya existe un preset con ese nombre.", "Mephisto"); return; }
            var p = preset.Clone();
            p.Name = name;
            PresetStore.Save(p);
            ReloadPresets(name);
        }

        void RenamePreset()
        {
            if (preset == null) return;
            string name = PromptForm.Ask(this, "Renombrar preset", "Nuevo nombre:", preset.Name);
            if (name == null || name == preset.Name) return;
            if (PresetStore.Exists(name)) { MessageBox.Show(this, "Ya existe un preset con ese nombre.", "Mephisto"); return; }
            PresetStore.Delete(preset.Name);
            preset.Name = name;
            PresetStore.Save(preset);
            ReloadPresets(name);
        }

        void DeletePreset()
        {
            if (preset == null) return;
            if (MessageBox.Show(this, "¿Borrar el preset \"" + preset.Name + "\"?", "Mephisto", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            PresetStore.Delete(preset.Name);
            ReloadPresets(null);
        }

        void CreateShortcut()
        {
            if (preset == null) return;
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string lnk = Path.Combine(desktop, "Mephisto - " + preset.Name + ".lnk");
                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(shellType);
                object sc = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                var t = sc.GetType();
                t.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { Application.ExecutablePath });
                t.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { "--run \"" + preset.Name + "\"" });
                t.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { Paths.App });
                t.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { Application.ExecutablePath + ",0" });
                t.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { "Ejecuta el preset " + preset.Name + " con Mephisto" });
                t.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
                MessageBox.Show(this, "Acceso directo creado en el Escritorio:\n" + Path.GetFileName(lnk) +
                    "\n\nAl abrirlo, Mephisto arranca y ejecuta este preset tras la cuenta atrás. Ten el juego abierto en el lobby.", "Mephisto");
            }
            catch (Exception e) { MessageBox.Show(this, "No se pudo crear el acceso directo: " + e.Message, "Mephisto"); }
        }

        // ======================= steps =======================
        void RefreshSteps()
        {
            int sel = stepList.SelectedIndex;
            stepList.BeginUpdate();
            stepList.Items.Clear();
            if (preset != null) foreach (var s in preset.Steps) stepList.Items.Add(s.Kind);
            stepList.EndUpdate();
            if (sel >= 0 && sel < stepList.Items.Count) stepList.SelectedIndex = sel;
            stepsTitle.Text = preset == null ? "Crea un preset a la izquierda." :
                StepsTitle();
            stepList.Invalidate();
        }

        string StepsTitle()
        {
            int cost = preset.Steps.Sum(s => s.ModuleCost);
            return "\"" + preset.Name + "\" · " + preset.Steps.Count(s => s.Enabled) + " pasos activos" +
                (cost > 0 ? " · ≈" + cost + " módulos de Enkephalin" : "") + " · se ejecutan de arriba abajo";
        }

        StepConfig Selected { get { return preset != null && stepList.SelectedIndex >= 0 && stepList.SelectedIndex < preset.Steps.Count ? preset.Steps[stepList.SelectedIndex] : null; } }

        void AddStep(string kind)
        {
            if (preset == null) { NewPreset(); if (preset == null) return; }
            preset.Steps.Add(StepConfig.Make(kind));
            SavePreset();
            RefreshSteps();
            stepList.SelectedIndex = preset.Steps.Count - 1;
        }

        void MoveStep(int d)
        {
            int i = stepList.SelectedIndex;
            if (preset == null || i < 0 || i + d < 0 || i + d >= preset.Steps.Count) return;
            var s = preset.Steps[i];
            preset.Steps.RemoveAt(i);
            preset.Steps.Insert(i + d, s);
            SavePreset();
            RefreshSteps();
            stepList.SelectedIndex = i + d;
        }

        void DuplicateStep()
        {
            var s = Selected;
            if (s == null) return;
            preset.Steps.Insert(stepList.SelectedIndex + 1, s.Clone());
            SavePreset();
            RefreshSteps();
            stepList.SelectedIndex++;
        }

        void ToggleStep()
        {
            var s = Selected;
            if (s == null) return;
            s.Enabled = !s.Enabled;
            SavePreset();
            RefreshSteps();
            BuildEditor();
        }

        void RemoveStep()
        {
            var s = Selected;
            if (s == null) return;
            int i = stepList.SelectedIndex;
            preset.Steps.RemoveAt(i);
            SavePreset();
            RefreshSteps();
            if (preset.Steps.Count > 0) stepList.SelectedIndex = Math.Min(i, preset.Steps.Count - 1);
            else BuildEditor();
        }

        // ======================= step editor =======================
        int ey;

        void Changed()
        {
            if (loadingEditor || preset == null) return;
            SavePreset();
            stepList.Invalidate();
            stepsTitle.Text = StepsTitle();
        }

        void BuildEditor()
        {
            editor.SuspendLayout();
            foreach (Control old in editor.Controls.Cast<Control>().ToList()) old.Dispose();
            editor.Controls.Clear();
            editor.AutoScrollPosition = new Point(0, 0);
            ey = 4;
            var s = Selected;
            loadingEditor = true;
            if (s == null)
            {
                Note("Añade pasos con los botones de la columna central y selecciona uno para configurarlo.\n\n" +
                     "Ejemplo: Mirror Dungeon → Lux de Hilo ×3 → Lux de EXP ×1. Pulsa EJECUTAR (o F9) con el juego abierto en el lobby.");
            }
            else
            {
                var title = Theme.Label(Theme.KindIcon(s.Kind) + "  " + s.KindName, false, Theme.Header);
                title.ForeColor = Theme.KindColor(s.Kind);
                Place(title, 32);
                AddCheck("Paso activado", s.Enabled, v => { s.Enabled = v; RefreshSteps(); });
                switch (s.Kind)
                {
                    case "md": EditMd(s); break;
                    case "thread": EditThread(s); break;
                    case "exp": EditExp(s); break;
                    case "rewards":
                        Note("Abre el Limbus Pass y recoge las recompensas de las misiones diarias y semanales completadas.");
                        break;
                    case "mdclaim":
                        {
                            var cm = new[] { "bonus", "bonusclaim", "claim", "window" };
                            AddCombo("Cómo reclamarlas", new[]
                                {
                                    "Solo con bonus (si no queda, siguen pendientes)",
                                    "Con bonus si queda; si no, sin bonus",
                                    "Sin bonus (✓ Claim, 5 módulos)",
                                    "No reclamar (solo comprobar)",
                                }, new[] { 0, 1, 2, 3 }, Math.Max(0, Array.IndexOf(cm, s.EffectiveRewardMode)), v => s.RewardMode = cm[v]);
                            AddNumber("Bonus semanales a usar (1-3)", Math.Max(1, s.BonusCount), 1, 3, v => s.BonusCount = v);
                            Note("Entra en Mirror Dungeons, reclama las recompensas que dejaste con «To Window» y cancela la entrada " +
                                 "(no empieza ninguna partida). Útil para programarlo el día que se recargan los bonus semanales.");
                        }
                        break;
                    case "enkephalin":
                        Note("Convierte toda la Enkephalin acumulada en módulos (botón junto al contador de módulos del lobby → MAX → Confirm). " +
                             "Nunca usa Lunacy: si el juego pide Lunacy, cancela.\n\n" +
                             "También puedes marcar «Convertir Enkephalin antes de cada paso» en la columna de presets, " +
                             "y los pasos que no tengan módulos suficientes se saltan solos.");
                        break;
                    case "wait":
                        AddNumber("Minutos de espera", s.Minutes, 1, 600, v => s.Minutes = v);
                        Note("Útil para esperar a que se recargue el Enkephalin entre pasos. No necesita el juego en primer plano.");
                        break;
                }
            }
            loadingEditor = false;
            editor.ResumeLayout();
        }

        void EditThread(StepConfig s)
        {
            AddNumber("Combates (recompensas) en total", s.Count, 1, 99, v => s.Count = v,
                "Cuántas recompensas de Hilo quieres. Con «Consecutive Battle» el juego hace un solo combate y multiplica recompensas y coste.");
            AddCombo("Nivel de la Luxcavation", new[] { "El más alto disponible", "Lv20", "Lv30", "Lv40", "Lv50", "Lv60" }, new[] { 0, 20, 30, 40, 50, 60 }, s.Level, v => s.Level = v,
                "Por defecto el más alto que tengas abierto. Si eliges uno que no está disponible, se usa el más alto.");
            AddNumber("Máximo por entrada (Consecutive Battle)", s.PerEntry, 1, 10, v => s.PerEntry = v,
                "El juego permite hasta ×10. Ej.: 3 combates con máximo 10 → una sola entrada ×3 (coste 2×3 = 6 módulos).");
            AddText("Equipo (nombre en la lista TEAMS)", s.Team, v => s.Team = v, false,
                "Escríbelo como aparece en el juego (ej.: TREMOR). Vacío = usar el equipo que ya esté seleccionado.");
            AddSinners(s, "Sinners de ese equipo que combaten");
            AddNumber("Si no eliges ninguno: completar hasta", s.Deploy, 0, 12, v => s.Deploy = v,
                "Con la lista vacía se usa la selección del equipo; si tiene menos sinners, Mephisto añade más (en orden) hasta este número. 0 = no tocar.");
            AddCheck("Saltar combate (Skip Battle: doble coste, +50%) — experimental", s.SkipBattle, v => s.SkipBattle = v);
            Note("Solo está abierta la Luxcavation de Hilo del pecado del día. Con «Consecutive Battle ×N» se hace un único combate " +
                 "y el juego da N veces la recompensa (y cobra N veces). Los 3 bonus diarios se gastan con las primeras recompensas.");
        }

        void EditExp(StepConfig s)
        {
            AddNumber("Combates (recompensas) en total", s.Count, 1, 99, v => s.Count = v,
                "Cada recompensa cuesta 3 módulos (Canto IV+). Con ×N se hace un solo combate con N veces la recompensa.");
            var labels = new List<string> { "La más alta disponible" };
            var values = new List<int> { 0 };
            for (int i = 1; i <= 12; i++) { labels.Add("Etapa " + i); values.Add(i); }
            AddCombo("Etapa de EXP", labels.ToArray(), values.ToArray(), s.Level, v => s.Level = v,
                "Por defecto la más alta que tengas abierta hoy. Si eliges una que no está disponible, se usa la más alta.");
            AddNumber("Máximo por entrada (Consecutive Battle)", s.PerEntry, 1, 10, v => s.PerEntry = v);
            AddText("Equipo (nombre en la lista TEAMS)", s.Team, v => s.Team = v, false,
                "Vacío = usar el equipo seleccionado. Consejo: un equipo del tipo de daño del día.");
            AddSinners(s, "Sinners de ese equipo que combaten");
            AddNumber("Si no eliges ninguno: completar hasta", s.Deploy, 0, 12, v => s.Deploy = v,
                "Con la lista vacía se usa la selección del equipo; si tiene menos sinners, Mephisto añade más (en orden) hasta este número. 0 = no tocar.");
            AddCheck("Saltar combate (Skip Battle: doble coste, +50%) — experimental", s.SkipBattle, v => s.SkipBattle = v);
            Note("La etapa máxima es la más a la derecha de las que están abiertas hoy.");
        }

        static readonly string[] GraceNames =
        {
            "1. Star of the Beginning (10★) — +150 coste, +1 pack",
            "2. Cumulating Starcloud (10★) — más coste por piso",
            "3. Interstellar Travel (20★) — +1 pack, +2 refrescos",
            "4. Star-shower (20★) — +400 coste, +1 regalo inicial",
            "5. Binary Star-shop (30★) — tienda mejor",
            "6. Moon Star-shop (30★) — regalo T1 en el piso 1",
            "7. Favor of the Nebulae (40★) — niveles a identidades",
            "8. Starlight Guidance (40★) — velocidad y daño",
            "9. Chance Comet (50★) — más regalos",
            "10. Perfected Possibility (60★) — regalo T3, +1 inicial",
        };

        void EditMd(StepConfig s)
        {
            // verified in the game files (CommonLib.dll RawInput_*, Server.MirrorDungeonInputAnalytics)
            Note("⚠ Aviso: en las Mirror Dungeon el juego cuenta cuántos clics y teclas son reales y cuántos simulados " +
                 "(los de Mephisto son simulados) y prepara esas cifras para enviarlas a su servidor. Úsalo sabiendo que " +
                 "Project Moon puede ver que la partida no la jugó una persona.");
            AddNumber("Partidas completas (5 pisos cada una)", s.Count, 1, 50, v => s.Count = v);
            AddCombo("Dificultad", new[] { "Normal", "Difícil (Hard)" }, new[] { 0, 1 }, s.Hard ? 1 : 0, v => s.Hard = v == 1);
            AddText("Equipo (nombre en la lista TEAMS)", s.Team, v => s.Team = v, false, "Vacío = el equipo que el juego tenga seleccionado.");
            AddCombo("Palabra clave de los regalos E.G.O", MdData.KeywordNames, Enumerable.Range(0, MdData.KeywordNames.Length).ToArray(),
                Math.Max(0, Array.FindIndex(MdData.KeywordNames, k => k.Equals(s.Keyword, StringComparison.OrdinalIgnoreCase))),
                v => s.Keyword = MdData.KeywordNames[v], "Regalo inicial, regalos preferidos y opciones de eventos de esta palabra clave.");
            var modes = new[] { "claim", "bonusclaim", "bonus", "window", "giveup" };
            AddCombo("Al terminar, las recompensas", new[]
                {
                    "Reclamarlas (✓ Claim, cuesta 5 módulos)",
                    "Reclamarlas, con bonus semanal si queda",
                    "Solo con bonus semanal (si no queda, pendientes)",
                    "Dejarlas pendientes (volver a la Ventana)",
                    "Renunciar a ellas (Give Up Rewards)",
                }, new[] { 0, 1, 2, 3, 4 }, Math.Max(0, Array.IndexOf(modes, s.EffectiveRewardMode)), v => { s.RewardMode = modes[v]; s.WeeklyBonus = false; },
                "Pendientes: no gastas módulos ahora y el juego te las vuelve a ofrecer al entrar en Mirror Dungeons, " +
                "pero no deja empezar otra partida hasta reclamarlas (usa 1 partida por paso).");
            AddNumber("Bonus semanales a usar al reclamar (1-3)", Math.Max(1, s.BonusCount), 1, 3, v => s.BonusCount = v,
                "Cuántos interruptores de «Weekly Bonuses» encender en las opciones con bonus.");
            AddCheck("Convertir la Starlight sobrante en Coste (si no, se conserva)", s.ConvertStarlight, v => s.ConvertStarlight = v);
            AddCheck("Si una partida falla, repetir hasta completar las pedidas", s.RetryFailed, v => s.RetryFailed = v);

            Section("Estrategia de Ryōshū (House of Spiders)");
            AddCheck("Activada: todos defienden/esquivan los primeros turnos, nadie se cura ni se revive", s.HosMode, v => s.HosMode = v);
            Note("Con «Spiderweb Entangled in Red» y Blade of the House of Spiders Ryōshū en el equipo, cada aliado caído da a todos +1 nivel de " +
                 "Ataque y Defensa (máx. 10) y los caídos no se reviven. Mephisto defiende hasta 5 turnos (la mitad de los que siguen en pie) y luego usa Win Rate.");
            ButtonRow(new[] { "Aplicar estrategia completa" }, i =>
            {
                s.ApplyHouseOfSpiders();
                Changed();
                RebuildEditorLater();
            }, 230);

            Section("Gracias iniciales (Starlight)");
            ButtonRow(new[] { "Ninguna", "Recomendadas (1-4)", "Todas nivel 1" }, i =>
            {
                s.Graces = i == 0 ? "0000000000" : i == 1 ? "1111000000" : "1111111111";
                Changed();
                RebuildEditorLater();
            });
            string g = (s.Graces ?? "").PadRight(10, '0');
            for (int i = 0; i < 10; i++)
            {
                int idx = i;
                int cur = char.IsDigit(g[i]) ? Math.Min(3, g[i] - '0') : 0;
                AddCombo(GraceNames[i], new[] { "No comprar", "Nivel 1", "Nivel 2 (+)", "Nivel 3 (++)" }, new[] { 0, 1, 2, 3 }, cur, v =>
                {
                    var arr = (s.Graces ?? "").PadRight(10, '0').ToCharArray();
                    arr[idx] = (char)('0' + v);
                    s.Graces = new string(arr, 0, 10);
                }, null, true);
            }

            Section("Búsqueda de regalos E.G.O (al empezar)");
            AddText("Regalos a conseguir (máx. 3, separados por comas)", s.GiftSearch, v => s.GiftSearch = v, true,
                "Nombre en inglés tal como sale en el juego, p. ej.: Spiderweb Entangled in Red. Vacío = búsqueda desactivada.");
            Note("Mephisto activa «Activate Gift Search» y los compra con Starlight (de la que tienes guardada) antes del piso 1. " +
                 "La primera vez que busca un regalo nuevo prueba los iconos uno a uno leyendo el nombre; después recuerda su icono.");

            Section("Tiendas");
            AddCheck("Comprar regalos E.G.O de la palabra clave", s.ShopBuy, v => s.ShopBuy = v);
            AddNumber("No gastar por debajo de este Coste", s.ShopKeepCost, 0, 3000, v => s.ShopKeepCost = v,
                "El Coste que quieres conservar para las tiendas siguientes. 0 = gastar lo que haga falta.");
            Caption("Comprar también estos regalos si aparecen (clic para elegir):");
            var gifts = new GiftPicker(GiftIds(s.Keyword), s.ShopGifts);
            gifts.Changed += csv => { s.ShopGifts = csv; Changed(); };
            Place(gifts, 10);
            gifts.Width = EditorWidth;
            ey += gifts.Height + 6;
            Caption("Comprar el cambio de skill (Skill 3) para:");
            var skills = new SinnerPicker(s.ShopSkills);
            skills.Changed += csv => { s.ShopSkills = csv; Changed(); };
            Place(skills, skills.Height + 6);
            Caption("Fusiones permitidas (solo se fusiona lo que marques):");
            Caption("Se fusiona cuando tienes todos los ingredientes y aún no el resultado.", true);
            var kwName = s.Keyword ?? "";
            var recipes = new RecipeList(MdData.Recipes.OrderBy(r => r.Keyword.Equals(kwName, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(r => Array.IndexOf(MdData.KeywordNames, r.Keyword)), s.FuseRecipes);
            recipes.Changed += csv => { s.FuseRecipes = csv; Changed(); };
            Place(recipes, recipes.Height + 6);

            Section("Packs de tema");
            AddText("Preferir (separados por comas)", s.PackPriority, v => s.PackPriority = v, true,
                "Nombres en inglés tal como salen en el juego, p. ej.: The Outcast, Hell's Chicken. Vacío = los recomendados.");
            AddText("Evitar (separados por comas)", s.PackAvoid, v => s.PackAvoid = v, true);
            AddCheck("Evitar también packs lentos o peligrosos (lista incluida)", s.AvoidDefaults, v => s.AvoidDefaults = v);

            Section("Combates");
            AddSinners(s, "Sinners a desplegar en los combates (en orden)");
            AddNumber("Si no eliges ninguno: completar hasta", s.Deploy, 0, 12, v => s.Deploy = v,
                "Con la lista vacía se usa la selección del juego y, si tiene menos, se completa hasta este número (los caídos se saltan).");
            AddText("Prioridad de cartas de recompensa", s.CardOrder, v => s.CardOrder = v, false,
                "Orden de las cartas 0-4: 0 = Coste, 1 = Coste + regalo, 2 = Regalo E.G.O, 3 = Estrellas, 4 = Otros. Por defecto 10234.");
            AddCheck("No curar en la tienda (modo Difícil)", s.SkipShop, v => s.SkipShop = v);
            Note("Los combates usan Win Rate (P + Enter), salvo los turnos defensivos de la estrategia de Ryōshū.");
        }

        // Gift icons Mephisto knows for a keyword (its folder) plus the keywordless ones.
        static IEnumerable<string> GiftIds(string keyword)
        {
            var l = new List<string>();
            try
            {
                string kdir = Path.Combine(Assets.Root, "teams", keyword ?? "", "gifts");
                if (Directory.Exists(kdir)) l.AddRange(Directory.GetFiles(kdir, "*.png").Select(Path.GetFileNameWithoutExtension).Where(n => !n.StartsWith("stone")));
                string kl = Path.Combine(Assets.Root, "teams", "Keywordless");
                if (Directory.Exists(kl)) l.AddRange(Directory.GetFiles(kl, "*.png").Select(Path.GetFileNameWithoutExtension));
            }
            catch { }
            return l;
        }

        void ButtonRow(string[] labels, Action<int> click, int width = 0)
        {
            var row = new FlowLayoutPanel { Height = 34, BackColor = Theme.Panel, Margin = new Padding(0) };
            for (int i = 0; i < labels.Length; i++)
            {
                int idx = i;
                int w = width > 0 ? width : Math.Max(80, TextRenderer.MeasureText(labels[i], Theme.Small).Width + 24);
                var b = Theme.Button(labels[i], Theme.Border, w);
                b.Height = 28;
                b.Font = Theme.Small;
                b.Click += (o, e) => click(idx);
                row.Controls.Add(b);
            }
            Place(row, 0);
            // as many rows as the buttons need at this width
            row.Height = Math.Max(34, row.GetPreferredSize(new Size(EditorWidth, 0)).Height);
            ey += row.Height + 4;
        }

        // Rebuilding the editor from inside one of its own click handlers would dispose the sender mid-event.
        void RebuildEditorLater() { BeginInvoke(new Action(() => { int y = editor.VerticalScroll.Value; BuildEditor(); editor.AutoScrollPosition = new Point(0, y); })); }

        void AddSinners(StepConfig s, string label)
        {
            Caption(label);
            Caption("Haz clic en el orden de despliegue; vacío = la selección del equipo en el juego.", true);
            var picker = new SinnerPicker(s.Sinners);
            picker.Changed += csv => { s.Sinners = csv; Changed(); };
            Place(picker, picker.Height + 4);
            var row = new FlowLayoutPanel { Height = 34, BackColor = Theme.Panel, Margin = new Padding(0) };
            var none = Theme.Button("Ninguno", Theme.Border, 90); none.Height = 28; none.Font = Theme.Small;
            none.Click += (o, e) => picker.Set(new string[0]);
            var noGM = Theme.Button("Todos menos Gregor y Meursault", Theme.Border, 230); noGM.Height = 28; noGM.Font = Theme.Small;
            noGM.Click += (o, e) => picker.Set(Assets.SinnerNames.Where(k => k != "GREGOR" && k != "MEURSAULT"));
            row.Controls.AddRange(new Control[] { none, noGM });
            Place(row, 38);
        }

        // ---- editor helpers ----
        int EditorWidth { get { return Math.Max(240, editor.ClientSize.Width - 30); } }

        void Place(Control c, int h)
        {
            c.Location = new Point(4, ey + editor.AutoScrollPosition.Y);
            var l = c as Label;
            if (l == null || !l.AutoSize) c.Width = EditorWidth;
            editor.Controls.Add(c);
            ey += h;
        }

        void Section(string text)
        {
            ey += 8;
            var l = Theme.Label(text.ToUpperInvariant(), false, Theme.Bold);
            l.ForeColor = Theme.Gold;
            Place(l, 28);
        }

        // A label that wraps to the editor width (long AutoSize labels made the editor scroll sideways).
        void Caption(string text, bool small = false)
        {
            var font = small ? Theme.Small : Theme.Base;
            var size = TextRenderer.MeasureText(text, font, new Size(EditorWidth, 2000), TextFormatFlags.WordBreak);
            var l = new Label { Text = text, ForeColor = Theme.Muted, Font = font, AutoSize = false, Width = EditorWidth, Height = size.Height + 2 };
            Place(l, l.Height + (small ? 2 : 4));
        }

        void Note(string text)
        {
            var l = new Label { Text = text, ForeColor = Theme.Muted, Font = Theme.Small, AutoSize = false, Width = EditorWidth };
            var size = TextRenderer.MeasureText(text, Theme.Small, new Size(EditorWidth, 2000), TextFormatFlags.WordBreak);
            l.Height = size.Height + 8;
            Place(l, l.Height + 6);
        }

        void AddNumber(string label, int value, int min, int max, Action<int> set, string tip = null)
        {
            var l = Theme.Label(label, true);
            Place(l, 22);
            var n = new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, value)) };
            Theme.StyleInput(n);
            n.ValueChanged += (o, e) => { set((int)n.Value); Changed(); };
            Place(n, 34);
            n.Width = 120;
            if (tip != null) { tips.SetToolTip(n, tip); tips.SetToolTip(l, tip); }
        }

        void AddCombo(string label, string[] items, int[] values, int current, Action<int> set, string tip = null, bool compact = false)
        {
            var l = Theme.Label(label, true);
            if (compact) l.Font = Theme.Small;
            Place(l, compact ? 20 : 22);
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            Theme.StyleInput(cb);
            cb.Items.AddRange(items);
            int idx = Array.IndexOf(values, current);
            cb.SelectedIndex = idx >= 0 ? idx : 0;
            cb.SelectedIndexChanged += (o, e) => { set(values[cb.SelectedIndex]); Changed(); };
            Place(cb, compact ? 32 : 36);
            cb.Width = compact ? 170 : Math.Min(EditorWidth, 340);
            cb.DropDownWidth = Math.Max(cb.Width, items.Max(t => TextRenderer.MeasureText(t, Theme.Base).Width) + 24);
            if (tip != null) { tips.SetToolTip(cb, tip); tips.SetToolTip(l, tip); }
        }

        void AddCheck(string label, bool value, Action<bool> set)
        {
            // tall enough for wrapped text (a non-autosize CheckBox word-wraps)
            var size = TextRenderer.MeasureText(label, Theme.Base, new Size(EditorWidth - 24, 1000), TextFormatFlags.WordBreak);
            int h = Math.Max(26, size.Height + 8);
            var cb = new CheckBox { Text = label, Checked = value, ForeColor = Theme.Text, AutoSize = false, Height = h, CheckAlign = ContentAlignment.TopLeft, TextAlign = ContentAlignment.TopLeft };
            cb.CheckedChanged += (o, e) => { set(cb.Checked); Changed(); };
            Place(cb, h + 4);
        }

        void AddText(string label, string value, Action<string> set, bool multiline, string tip = null)
        {
            var l = Theme.Label(label, true);
            Place(l, 22);
            var tb = new TextBox { Text = value ?? "", Multiline = multiline, Height = multiline ? 54 : 26, ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None };
            Theme.StyleInput(tb);
            tb.TextChanged += (o, e) => { set(tb.Text.Trim()); Changed(); };
            Place(tb, multiline ? 60 : 32);
            if (tip != null) { tips.SetToolTip(tb, tip); tips.SetToolTip(l, tip); }
        }

        // ======================= running =======================
        List<int> runIndexMap = new List<int>();
        int MapRunIndex(int i) { return i >= 0 && i < runIndexMap.Count ? runIndexMap[i] : i; }

        void WireRunner()
        {
            runner.StepStarted += (i, s) => Ui(() =>
            {
                stepMarks[MapRunIndex(i)] = "run";
                stepList.Invalidate();
            });
            runner.StepFinished += (i, s, ok, msg) => Ui(() =>
            {
                stepMarks[MapRunIndex(i)] = ok ? "ok" : "fail";
                stepList.Invalidate();
            });
            runner.Finished += summary => Ui(() =>
            {
                SetRunning(false);
                statusLabel.Text = summary;
                if (hud != null) hud.Hide();
                Activate();
            });
            runner.Bot.Status += st => Ui(() =>
            {
                if (runner.Bot.State != RunState.Paused) statusLabel.Text = st;
                UpdateHud(st);
            });
            runner.Bot.StateChanged += () => Ui(() =>
            {
                bool paused = runner.Bot.State == RunState.Paused;
                pauseBtn.Text = paused ? "▶  Seguir (F8)" : "⏸  Pausa (F8)";
                if (paused) statusLabel.Text = "PAUSADO: " + runner.Bot.PauseReason + " — pulsa F8 o «Seguir» para continuar";
                UpdateHud(paused ? "PAUSADO: " + runner.Bot.PauseReason : "Reanudando...");
                pauseBtn.Invalidate();
            });
        }

        void Ui(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(a); } catch { }
        }

        void StartRun() { StartRun(false, false, null); }

        // scheduled: no dialogs, and automatic pauses resume after a minute without PC use.
        void StartRun(bool scheduled, bool launchGame, bool? closeGame)
        {
            if (runner.Busy) return;
            if (preset == null || !preset.Steps.Any(s => s.Enabled))
            {
                if (scheduled) Log.Warn("El preset no tiene pasos activos"); else MessageBox.Show(this, "Este preset no tiene pasos activos.", "Mephisto");
                return;
            }
            if (!GameWindow.Exists && !launchGame)
            {
                if (scheduled) Log.Warn("Tarea programada cancelada: Limbus Company no está abierto");
                else MessageBox.Show(this, "No encuentro Limbus Company. Ábrelo (en el lobby) y vuelve a pulsar EJECUTAR.", "Mephisto");
                return;
            }
            var r = GameWindow.ClientRect;
            if (!scheduled && GameWindow.Exists && Math.Abs(r.Width * 9 - r.Height * 16) > 32)
            {
                if (MessageBox.Show(this, "El juego no está en 16:9 (" + r.Width + "×" + r.Height + "). Mephisto está hecho para 1920×1080.\n¿Seguir de todos modos?", "Mephisto",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            }
            runner.Bot.AutoResumeIdleSec = scheduled ? 60 : 0;
            if (!Ocr.Available) Log.Warn("OCR de Windows no disponible (" + Ocr.Error + "): la elección de equipo, nivel y packs será limitada");
            SavePreset();
            stepMarks.Clear();
            runIndexMap = preset.Steps.Select((s, i) => new { s, i }).Where(x => x.s.Enabled).Select(x => x.i).ToList();
            stepList.Invalidate();
            runStarted = DateTime.Now;
            SetRunning(true);
            if (settings.ShowHud)
            {
                if (hud == null) hud = new Hud();
                hud.Place();
                hud.SetText("MEPHISTO · " + preset.Name, "Empezando en " + settings.StartDelaySeconds + " s...", false, "F8 pausa · F10 detener · no muevas el ratón");
                hud.Show();
            }
            runner.Start(preset, settings, launchGame, closeGame);
        }

        void SetRunning(bool on)
        {
            runBtn.Enabled = !on;
            pauseBtn.Enabled = on;
            stopBtn.Enabled = on;
            presetList.Enabled = !on;
            pauseBtn.Text = "⏸  Pausa (F8)";
            runBtn.Invalidate(); pauseBtn.Invalidate(); stopBtn.Invalidate();
        }

        void TogglePause()
        {
            if (!runner.Busy) return;
            if (runner.Bot.State == RunState.Paused)
            {
                if (!GameWindow.IsForeground) GameWindow.Focus();
                runner.Bot.Resume();
            }
            else runner.Bot.Pause(Bot.UserPause);
        }

        void UpdateHud(string status)
        {
            if (hud == null || !hud.Visible) return;
            int step = runner.CurrentStep;
            string title = "MEPHISTO · " + (preset != null ? preset.Name : "") + (step >= 0 ? "  —  paso " + (step + 1) + "/" + runner.TotalSteps : "");
            bool paused = runner.Bot.State == RunState.Paused;
            hud.SetText(title, status, paused, paused ? "F8 para seguir · F10 detener" : "F8 pausa · F10 detener · no muevas el ratón");
        }

        void Tick()
        {
            var r = GameWindow.ClientRect;
            if (GameWindow.Exists)
            {
                gameLabel.ForeColor = r.Width == 1920 && r.Height == 1080 ? Theme.Green : Theme.Gold;
                gameLabel.Text = "● Limbus Company detectado · " + r.Width + "×" + r.Height + (GameWindow.IsForeground ? " · en primer plano" : "");
            }
            else
            {
                gameLabel.ForeColor = Theme.Red;
                gameLabel.Text = "● Limbus Company no está abierto";
            }
            if (runner.Busy && hud != null && hud.Visible) hud.Place();
            if (runner.Busy)
            {
                var d = DateTime.Now - runStarted;
                Text = "Mephisto — ejecutando " + (preset != null ? preset.Name : "") + " · " + (int)d.TotalMinutes + ":" + d.Seconds.ToString("00");
            }
            else Text = "Mephisto — piloto automático para Limbus Company";
            if (++scheduleTicks % 20 == 1) // every ~10 s
            {
                CheckSchedules();
                UpdateNextLabel();
            }
        }

        void OnLogLine(string line)
        {
            Ui(() =>
            {
                if (logBox.TextLength > 60000) logBox.Text = logBox.Text.Substring(logBox.TextLength - 30000);
                logBox.AppendText(line + Environment.NewLine);
            });
        }

        // ======================= options =======================
        void ShowOptions()
        {
            using (var f = BuildOptions(new Form())) f.ShowDialog(this);
        }

        // Builds the options dialog on `f` (a plain Form, or a non-activating one for --uishot).
        Form BuildOptions(Form f)
        {
            f.Text = "Opciones";
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.StartPosition = FormStartPosition.CenterParent;
            f.MaximizeBox = false; f.MinimizeBox = false; f.ShowInTaskbar = false;
            f.BackColor = Theme.Panel; f.ForeColor = Theme.Text; f.Font = Theme.Base;
            f.ClientSize = new Size(520, 672);
            int y = 16;
            Func<string, bool, CheckBox> chk = (t, v) =>
            {
                var c = new CheckBox { Text = t, Checked = v, AutoSize = true, Location = new Point(18, y), ForeColor = Theme.Text };
                f.Controls.Add(c);
                y += 30;
                return c;
            };
            var cHud = chk("Mostrar el HUD encima del juego mientras se ejecuta", settings.ShowHud);
            var cMouse = chk("Pausar si muevo el ratón durante la ejecución", settings.PauseOnMouseMove);
            var cShots = chk("Guardar capturas de diagnóstico cuando algo falla (carpeta debug)", settings.SaveDebugShots);
            var cAwake = chk("Mantener el PC despierto mientras se ejecuta", settings.KeepAwake);
            var cStart = chk("Abrir Mephisto al iniciar Windows (en la bandeja)", Autostart.Enabled);
            var cTray = chk("Al cerrar la ventana, seguir en la bandeja si hay tareas", settings.CloseToTray);
            var cStyle = chk("Estilo «Dark» del juego: pasar a «Default» mientras juega (y luego devolverlo)", settings.FixUiStyle);

            // run a preset whenever Mephisto opens (with Windows start-up: when the PC is turned on)
            y += 8;
            var sec = Theme.Label("AL ABRIR MEPHISTO", false, Theme.Bold);
            sec.ForeColor = Theme.Gold;
            sec.Location = new Point(18, y);
            f.Controls.Add(sec);
            y += 28;
            var cOpen = chk("Ejecutar un preset (aviso con cuenta atrás para cancelarlo)", settings.RunOnOpen);
            var lp = Theme.Label("Preset:", true);
            lp.Location = new Point(40, y + 4);
            f.Controls.Add(lp);
            var cbPreset = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(200, y), Width = 290 };
            Theme.StyleInput(cbPreset);
            cbPreset.Items.Add("(el último seleccionado)");
            foreach (var pn in PresetStore.List()) cbPreset.Items.Add(pn);
            int pi = string.IsNullOrEmpty(settings.OpenPreset) ? 0 : cbPreset.Items.IndexOf(settings.OpenPreset);
            cbPreset.SelectedIndex = pi > 0 ? pi : 0;
            f.Controls.Add(cbPreset);
            y += 36;
            var lc = Theme.Label("Cuenta atrás (segundos):", true);
            lc.Location = new Point(40, y + 4);
            f.Controls.Add(lc);
            var nOpen = new NumericUpDown { Minimum = 5, Maximum = 300, Value = Math.Max(5, Math.Min(300, settings.OpenDelaySec)), Width = 70, Location = new Point(200, y) };
            Theme.StyleInput(nOpen);
            f.Controls.Add(nOpen);
            y += 36;
            var cOnce = new CheckBox { Text = "Solo una vez al día (si reinicias el PC no lo repite)", Checked = settings.OpenOncePerDay, AutoSize = true, Location = new Point(40, y), ForeColor = Theme.Text };
            f.Controls.Add(cOnce);
            y += 30;
            var hintOpen = Theme.Label("Con «Abrir Mephisto al iniciar Windows», el preset se hace solo al encender el PC.\nSi Limbus está cerrado, Mephisto lo abre desde Steam.", true, Theme.Small);
            hintOpen.Location = new Point(40, y);
            f.Controls.Add(hintOpen);
            y += 44;
            Action syncOpen = () => { cbPreset.Enabled = nOpen.Enabled = cOnce.Enabled = cOpen.Checked; };
            cOpen.CheckedChanged += (s, e) => syncOpen();
            syncOpen();
            y += 8;

            var l = Theme.Label("Segundos de espera antes de empezar:", true);
            l.Location = new Point(18, y + 4);
            f.Controls.Add(l);
            var n = new NumericUpDown { Minimum = 0, Maximum = 60, Value = Math.Max(0, Math.Min(60, settings.StartDelaySeconds)), Width = 70, Location = new Point(280, y) };
            Theme.StyleInput(n);
            f.Controls.Add(n);
            y += 46;
            var bLogs = Theme.Button("Abrir carpeta de logs", Theme.Border, 208);
            bLogs.Location = new Point(18, y);
            bLogs.Click += (s, e) => Process.Start("explorer.exe", Paths.Logs);
            var bDebug = Theme.Button("Abrir carpeta debug", Theme.Border, 208);
            bDebug.Location = new Point(244, y);
            bDebug.Click += (s, e) => Process.Start("explorer.exe", Paths.Debug);
            y += 44;
            var bDiag = Theme.Button("Diagnóstico: ¿qué pantalla ve Mephisto?", Theme.Gold, 434);
            bDiag.Location = new Point(18, y);
            bDiag.Click += (s, e) => Diagnose();
            var ok = Theme.Button("Guardar", Theme.Gold, 120);
            ok.Location = new Point(f.ClientSize.Width - 140, f.ClientSize.Height - 50);
            ok.Click += (s, e) =>
            {
                settings.ShowHud = cHud.Checked;
                settings.PauseOnMouseMove = cMouse.Checked;
                settings.SaveDebugShots = cShots.Checked;
                settings.KeepAwake = cAwake.Checked;
                settings.CloseToTray = cTray.Checked;
                settings.FixUiStyle = cStyle.Checked;
                settings.RunOnOpen = cOpen.Checked;
                settings.OpenPreset = cbPreset.SelectedIndex <= 0 ? "" : (string)cbPreset.SelectedItem;
                settings.OpenDelaySec = (int)nOpen.Value;
                settings.OpenOncePerDay = cOnce.Checked;
                bool startWithWindows = cStart.Checked;
                if (cOpen.Checked && !startWithWindows &&
                    MessageBox.Show(f, "¿Activar también «Abrir Mephisto al iniciar Windows»?\nAsí el preset se hará solo cada vez que enciendas el PC.",
                        "Mephisto", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    startWithWindows = true;
                if (startWithWindows != Autostart.Enabled)
                {
                    try { Autostart.Set(startWithWindows); settings.StartWithWindows = startWithWindows; }
                    catch (Exception ex) { MessageBox.Show(f, "No se pudo cambiar el inicio con Windows: " + ex.Message, "Mephisto"); }
                }
                settings.StartDelaySeconds = (int)n.Value;
                settings.Save();
                f.Close();
            };
            var ver = Theme.Label("Mephisto " + Program.Version + " · basado en Charge-Grinder (GPLv3)", true, Theme.Small);
            ver.Location = new Point(18, f.ClientSize.Height - 40);
            f.Controls.AddRange(new Control[] { bLogs, bDebug, bDiag, ok, ver });
            return f;
        }

        void Diagnose()
        {
            if (!GameWindow.Exists) { MessageBox.Show(this, "Limbus Company no está abierto.", "Mephisto"); return; }
            try
            {
                var img = GameWindow.Capture();
                string file = Path.Combine(Paths.Debug, "diagnostico_" + DateTime.Now.ToString("HHmmss") + ".png");
                img.Save(file);
                var bot = new Bot { StopOnMouseMove = false };
                bot.UseFrame(img);
                var screen = Game.Identify(bot);
                MessageBox.Show(this, "Pantalla reconocida: " + screen + "\nVentana: " + GameWindow.ClientRect.Width + "×" + GameWindow.ClientRect.Height +
                    "\nOCR: " + (Ocr.Available ? "disponible" : "NO disponible (" + Ocr.Error + ")") + "\n\nCaptura guardada en:\n" + file, "Mephisto");
            }
            catch (Exception e) { MessageBox.Show(this, "Error: " + e.Message, "Mephisto"); }
        }

        // ======================= hotkeys & lifecycle =======================
        // ---- offscreen snapshot (mcli --uishot): check the UI without taking the focus from the game ----
        bool snapshot;
        protected override bool ShowWithoutActivation { get { return snapshot || base.ShowWithoutActivation; } }

        // --uishot options|prompt <out.png>: the options dialog or the run-on-open countdown, rendered offscreen.
        internal static void SnapshotDialog(string which, string file)
        {
            MainForm main = null;
            Form f;
            if (which == "options")
            {
                main = new MainForm(null) { snapshot = true };
                f = main.BuildOptions(new PreviewForm());
            }
            else f = new StartupPrompt("Rutina diaria", 30, false) { Preview = true };
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-4000, -4000);
            f.ShowInTaskbar = false;
            f.Show();
            Application.DoEvents();
            using (var bmp = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            }
            f.Close();
            f.Dispose();
            if (main != null) { main.exiting = true; main.Dispose(); }
        }

        internal static void Snapshot(string presetName, int step, int scroll, string file)
        {
            // no auto-run argument: the constructor's preset parameter would START the preset on show
            var f = new MainForm(null) { snapshot = true, StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false };
            f.Size = new Size(1240, 1000);
            f.Show();
            f.ReloadPresets(presetName);
            if (step >= 0 && step < f.stepList.Items.Count) f.stepList.SelectedIndex = step;
            Application.DoEvents();
            if (scroll > 0) { f.editor.AutoScrollPosition = new Point(0, scroll); Application.DoEvents(); }
            using (var bmp = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            }
            f.exiting = true;
            f.Close();
            f.Dispose();
        }

        // hotkeys go with the handle: a window started hidden in the tray never gets OnShown
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.RegisterHotKey(Handle, HK_PAUSE, 0, 0x77);  // F8
            Native.RegisterHotKey(Handle, HK_RUN, 0, 0x78);    // F9
            Native.RegisterHotKey(Handle, HK_STOP, 0, 0x79);   // F10
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Log.Info("Mephisto " + Program.Version + " listo. OCR: " + (Ocr.Available ? "sí" : "no") + ". Presets en " + Paths.Presets);
            if (!string.IsNullOrEmpty(autoRun))
            {
                string name = autoRun;
                autoRun = null;
                if (preset != null && string.Equals(preset.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Info("Ejecución automática del preset \"" + name + "\"");
                    StartRun();
                }
                else Log.Warn("No existe el preset \"" + name + "\"");
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312)
            {
                int id = m.WParam.ToInt32();
                if (id == HK_PAUSE) TogglePause();
                else if (id == HK_STOP) { if (runner.Busy) runner.Stop(); }
                else if (id == HK_RUN) { if (!runner.Busy) StartRun(); }
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            bool hasSchedules = settings.Schedules != null && settings.Schedules.Any(s => s.Enabled);
            if (!exiting && e.CloseReason == CloseReason.UserClosing && settings.CloseToTray && (hasSchedules || runner.Busy))
            {
                // keep running in the tray so scheduled runs (and the current one) carry on
                e.Cancel = true;
                Hide();
                if (tray != null) tray.ShowBalloonTip(4000, "Mephisto", "Sigo en la bandeja para las tareas programadas. Clic derecho → Salir para cerrarme.", ToolTipIcon.Info);
                return;
            }
            if (runner.Busy)
            {
                if (MessageBox.Show(this, "Hay una secuencia en marcha. ¿Detenerla y salir?", "Mephisto", MessageBoxButtons.YesNo) != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
                runner.Stop();
            }
            Native.UnregisterHotKey(Handle, HK_PAUSE);
            Native.UnregisterHotKey(Handle, HK_RUN);
            Native.UnregisterHotKey(Handle, HK_STOP);
            Log.Line -= OnLogLine;
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            base.OnFormClosing(e);
        }
    }
}
