namespace ShackPorts;

/// <summary>Audio tab: every active audio device, which programs have it open, and live levels.</summary>
public sealed class AudioPanel : UserControl
{
    readonly App app;
    readonly DataGridView grid;
    readonly CheckBox radiosOnly;
    readonly System.Windows.Forms.Timer meterTimer = new() { Interval = 150 };
    readonly System.Windows.Forms.Timer listTimer = new() { Interval = 2000 };
    /// <summary>One per radio RX device while this tab is showing, so its bar moves even with no digimode program running.</summary>
    readonly Dictionary<string, AudioListener> listeners = new();
    AudioSnapshot? snap;
    string signature = "";

    static readonly Color Amber = Color.FromArgb(196, 110, 0);
    static readonly Color HeadBack = Color.FromArgb(228, 238, 248);

    public AudioPanel(App app)
    {
        this.app = app;
        Dock = DockStyle.Fill;

        var intro = new Label
        {
            Dock = DockStyle.Top, Height = 40, Padding = new Padding(10, 8, 10, 0),
            Text = "Each audio device with the programs using it right now. The bar shows the level: if it moves, audio is flowing. " +
                   "ShackPorts listens to your radios while this tab is open, and never sends audio. " +
                   "Output = programs send audio to it (to a radio, speaker or cable); Input = programs record from it."
        };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(8, 4, 8, 0) };
        radiosOnly = new CheckBox { Text = "Only radios and virtual audio cables", AutoSize = true, Margin = new Padding(0, 3, 20, 0) };
        radiosOnly.CheckedChanged += (_, _) => { signature = ""; Refresh2(); };
        bar.Controls.Add(radiosOnly);
        var sound = new LinkLabel { Text = "Open the Windows Sound panel (rename devices, set the default)", AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
        sound.LinkClicked += (_, _) => DriverActions.OpenSoundPanel();
        bar.Controls.Add(sound);

        grid = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
            BackgroundColor = Color.White, BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            GridColor = Color.Gainsboro, EnableHeadersVisualStyles = false,
            ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.FromArgb(240, 240, 240), Font = new Font("Segoe UI Semibold", 9f) }
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "level", HeaderText = "Level", Width = 130, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "what", HeaderText = "Device / program", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 60, MinimumWidth = 300, SortMode = DataGridViewColumnSortMode.NotSortable,
            DefaultCellStyle = new DataGridViewCellStyle { WrapMode = DataGridViewTriState.True } });
        foreach (var (name, head) in new[] { ("dir", "Direction"), ("state", "Status") })
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = name, HeaderText = head, AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewButtonColumn { Name = "fix", HeaderText = "", Width = 70, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, FlatStyle = FlatStyle.System });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "note", HeaderText = "Note", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 40, MinimumWidth = 260, SortMode = DataGridViewColumnSortMode.NotSortable,
            DefaultCellStyle = new DataGridViewCellStyle { WrapMode = DataGridViewTriState.True } });
        grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        grid.CellPainting += PaintLevel;
        grid.CellContentClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && grid.Columns[e.ColumnIndex].Name == "fix" && grid.Rows[e.RowIndex].Tag is AudioEndpointInfo ep
                && grid.Rows[e.RowIndex].Cells["fix"] is DataGridViewButtonCell)
                ShowDefaultMenu(ep, grid.GetCellDisplayRectangle(e.ColumnIndex, e.RowIndex, false), fixMode: true);
        };
        grid.CellMouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && grid.Rows[e.RowIndex].Tag is AudioEndpointInfo ep)
                ShowDefaultMenu(ep, grid.GetCellDisplayRectangle(e.ColumnIndex, e.RowIndex, false), fixMode: false);
        };
        grid.SelectionChanged += (_, _) => grid.ClearSelection();   // a live view: no selection highlight over the bars

        Controls.Add(grid);
        Controls.Add(bar);
        Controls.Add(intro);

        meterTimer.Tick += (_, _) =>
        {
            // WinForms does not raise VisibleChanged here when the tab or window around this panel is hidden
            // (only when it is shown again), so check for ourselves and let go of the radios.
            if (!Visible) { Stop(); return; }
            UpdateMeters();
        };
        listTimer.Tick += (_, _) => { Refresh2(); SyncListeners(true); };
        VisibleChanged += (_, _) => { if (Visible) Start(); else Stop(); };
    }

    public void Start()
    {
        signature = "";
        Refresh2();
        SyncListeners(true);
        meterTimer.Start();
        listTimer.Start();
    }

    public void Stop()
    {
        meterTimer.Stop();
        listTimer.Stop();
        SyncListeners(false);
    }

    /// <summary>Listen to each connected radio's RX audio while the tab can be seen; let go otherwise.</summary>
    void SyncListeners(bool showing)
    {
        if (FindForm() is { WindowState: FormWindowState.Minimized }) showing = false;
        var want = new HashSet<string>();
        if (showing && snap != null)
            foreach (var e in snap.Endpoints)
                if (e.IsCapture && IsRadio(app.Store.Data.Devices.GetValueOrDefault(e.InstanceId))) want.Add(e.Id);
        foreach (var id in listeners.Keys.ToList())
            if (!want.Contains(id) || !listeners[id].Ok) { listeners[id].Dispose(); listeners.Remove(id); }
        foreach (var id in want)
            if (!listeners.ContainsKey(id)) listeners[id] = new AudioListener(id);
    }

    bool IsRadio(DeviceRecord? r) => r != null && r.VidPid != "" && r.Box != "";
    bool IsVirtual(DeviceRecord? r) => r != null && r.LastName.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase);

    void Refresh2()
    {
        var fresh = AudioSnapshot.Take();
        var sig = fresh.Signature() + (radiosOnly.Checked ? "R" : "");
        if (sig == signature && snap != null) { fresh.Dispose(); return; }
        signature = sig;
        var old = snap;
        snap = fresh;
        Rebuild();
        old?.Dispose();
    }

    void Rebuild()
    {
        if (snap == null) return;
        int scroll = grid.FirstDisplayedScrollingRowIndex;
        grid.SuspendLayout();
        grid.Rows.Clear();

        var eps = snap.Endpoints
            .Select(e => (ep: e, rec: app.Store.Data.Devices.GetValueOrDefault(e.InstanceId)))
            .Where(x => !radiosOnly.Checked || IsRadio(x.rec) || IsVirtual(x.rec))
            .OrderBy(x => IsRadio(x.rec) ? 0 : IsVirtual(x.rec) ? 1 : 2)
            .ThenBy(x => x.rec?.Box ?? "~").ThenBy(x => x.ep.IsCapture).ThenBy(x => x.rec?.LastName ?? x.ep.Id)
            .ToList();

        // Setups saved in JTDX / WSJT-X / JS8Call: which device each one is set to, and any set to a device that is not there
        var setups = AppConfigs.Load();
        var present = snap.Endpoints.Select(e => (e, name: app.Store.Data.Devices.GetValueOrDefault(e.InstanceId)?.LastName ?? "")).ToList();
        foreach (var p in setups)
            foreach (var (want, capture) in new[] { (p.InName, true), (p.OutName, false) })
            {
                if (AppConfigs.IsDefaultWord(want) || present.Any(x => x.e.IsCapture == capture && AppConfigs.Same(x.name, want))) continue;
                // same device under a new Windows number ("2-" became "3-")?
                var likely = present.Where(x => x.e.IsCapture == capture && AppConfigs.Base(x.name) == AppConfigs.Base(want)).Select(x => x.name).ToList();
                // setup named after a radio ("JTDX - ic9700")? then that radio's device is the one
                string Squash(string t) => new string(t.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
                var byRadio = present.Where(x => x.e.IsCapture == capture && likely.Contains(x.name))
                    .Where(x => app.Store.Data.Devices.GetValueOrDefault(x.e.InstanceId)?.Box is { Length: > 0 } box && Squash(p.Program).Contains(Squash(box)))
                    .Select(x => x.name).ToList();
                if (byRadio.Count == 1) likely = byRadio;
                string hint = likely.Count == 1 ? $"Windows may have renamed it: pick \u201C{likely[0]}\u201D in {p.Program}'s Settings \u2192 Audio."
                            : likely.Count > 1 ? $"Several devices have that name now ({string.Join(", ", likely)}): check which is the radio on this tab."
                            : "That device is not connected or not switched on.";
                int w = grid.Rows.Add("", $"\u26A0 {p.Program} is set to {(capture ? "record from" : "send to")} \u201C{want}\u201D", capture ? "Input" : "Output", "not found", "", hint);
                var wr = grid.Rows[w];
                wr.Cells["fix"] = new DataGridViewTextBoxCell { Value = "" };
                wr.DefaultCellStyle.ForeColor = Amber;
                wr.DefaultCellStyle.Font = new Font("Segoe UI Semibold", 9.5f);
            }

        var everyday = snap.Endpoints.FirstOrDefault(e => !e.IsCapture && e.IsDefault);
        string everydayName = everyday == null ? "" : app.Store.Data.Devices.GetValueOrDefault(everyday.InstanceId)?.LastName ?? "";

        foreach (var (ep, rec) in eps)
        {
            string winName = rec?.LastName ?? ep.Id;
            string label = rec != null && (rec.Box != "" || rec.Role != "") ? $"{rec.Display}   \u2014   {winName}" : winName;
            string dir = ep.IsCapture ? "Input" : "Output";
            string state = ep.IsDefault ? "Windows default" + (ep.IsDefaultComms ? " + calls" : "") : ep.IsDefaultComms ? "Default for calls" : "";
            string note = "";
            bool warn = false;
            if (IsRadio(rec) && !ep.IsCapture && ep.IsDefault)
            {
                note = "\u26A0 This radio is the Windows default output: system sounds, music and most programs' audio go to it and may be transmitted. Click Fix… to send them to another device.";
                warn = true;
            }
            else if (IsRadio(rec) && !ep.IsCapture && ep.IsDefaultComms)
            {
                note = (everydayName != "" ? $"Your normal sound is fine: it goes to \u201C{everydayName}\u201D.  " : "") +
                       "\u26A0 Windows has a separate setting for CALLS (Teams, Zoom, WhatsApp), and that one points at this radio, so a call could be heard on air if the radio is keyed. Click Fix… to send calls to your speakers too.";
                warn = true;
            }
            else if (IsRadio(rec) && ep.IsCapture && (ep.IsDefault || ep.IsDefaultComms))
            {
                note = "Windows default input: video calls and dictation would listen to the radio. Click Fix… to choose another.";
                warn = true;
            }

            string winNm = rec?.LastName ?? "";
            var users = setups.Where(p => AppConfigs.Same(ep.IsCapture ? p.InName : p.OutName, winNm)).Select(p => p.Program).ToList();
            if (users.Count > 0)
                note = (note == "" ? "" : note + "  ") + $"Chosen in: {string.Join(", ", users)}.";
            int h = grid.Rows.Add("", label, dir, state, warn ? "Fix…" : "", note);
            var hr = grid.Rows[h];
            hr.Tag = ep;
            hr.MinimumHeight = 28;
            hr.DefaultCellStyle.BackColor = HeadBack;
            hr.DefaultCellStyle.Font = new Font("Segoe UI Semibold", 9.5f);
            if (warn) { hr.Cells["note"].Style.ForeColor = Amber; hr.Cells["state"].Style.ForeColor = Amber; }
            else hr.Cells["fix"] = new DataGridViewTextBoxCell { Value = "" };

            // Windows keeps an idle "system sounds" session on every device: only show it when it is actually playing
            var sessions = ep.Sessions.Where(s => !s.SystemSounds || s.Active)
                .OrderByDescending(s => s.Active).ThenBy(s => s.Program).ToList();
            if (sessions.Count == 0)
            {
                int e = grid.Rows.Add("", "      no program has it open", "", "", "", "");
                grid.Rows[e].Cells["fix"] = new DataGridViewTextBoxCell { Value = "" };
                grid.Rows[e].DefaultCellStyle.ForeColor = Color.Gray;
            }
            foreach (var s in sessions)
            {
                string sdir = ep.IsCapture ? "\u2190 records from it" : "\u2192 sends audio to it";
                int i = grid.Rows.Add("", "      " + s.Program, sdir, s.Active ? "active" : "open, idle", "", s.SystemSounds ? "Beeps and alerts from Windows itself." : "");
                grid.Rows[i].Cells["fix"] = new DataGridViewTextBoxCell { Value = "" };
                grid.Rows[i].Tag = s;
                if (!s.Active) grid.Rows[i].DefaultCellStyle.ForeColor = Color.DimGray;
            }
        }
        if (eps.Count == 0)
            grid.Rows.Add("", "No active audio devices found.", "", "", "", "");

        grid.ResumeLayout();
        if (scroll > 0 && scroll < grid.Rows.Count) grid.FirstDisplayedScrollingRowIndex = scroll;
    }

    /// <summary>Menu of "make X the default" choices. fixMode: offer the non-radio devices to take over from this radio.</summary>
    void ShowDefaultMenu(AudioEndpointInfo ep, Rectangle at, bool fixMode)
    {
        if (snap == null) return;
        var menu = new ContextMenuStrip();
        string Name(AudioEndpointInfo e) => app.Store.Data.Devices.GetValueOrDefault(e.InstanceId)?.LastName ?? e.Id;

        if (fixMode)
        {
            var others = snap.Endpoints
                .Where(o => o.IsCapture == ep.IsCapture && o.Id != ep.Id)
                .Select(o => (o, rec: app.Store.Data.Devices.GetValueOrDefault(o.InstanceId)))
                .Where(x => !IsRadio(x.rec) && !IsVirtual(x.rec))
                .OrderByDescending(x => x.o.IsDefault).ThenBy(x => Name(x.o)).ToList();
            menu.Items.Add(new ToolStripLabel($"Use instead of the radio{(ep.IsCapture ? " (input)" : "")}:") { Font = new Font(menu.Font, FontStyle.Bold) });
            var setups = AppConfigs.Load();
            foreach (var (o, _) in others)
            {
                var target = o;
                var users = setups.Where(p => AppConfigs.Same(o.IsCapture ? p.InName : p.OutName, Name(o))).Select(p => p.Program).ToList();
                string used = users.Count > 0 ? $"   (also chosen in {string.Join(", ", users)})" : "";
                if (ep.IsDefaultComms)
                    menu.Items.Add($"{Name(o)}  —  for calls{used}", null, (_, _) => Apply(target, true));
                if (ep.IsDefault)
                    menu.Items.Add($"{Name(o)}  —  for everything{used}", null, (_, _) => Apply(target, false));
            }
            if (others.Count == 0) menu.Items.Add(new ToolStripLabel("No other suitable device is connected."));
        }
        else
        {
            menu.Items.Add(new ToolStripLabel(Name(ep)) { Font = new Font(menu.Font, FontStyle.Bold) });
            menu.Items.Add("Make this the Windows default", null, (_, _) => Apply(ep, false)).Enabled = !ep.IsDefault;
            menu.Items.Add("Make this the default for calls", null, (_, _) => Apply(ep, true)).Enabled = !ep.IsDefaultComms;
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Open the Windows Sound panel", null, (_, _) => DriverActions.OpenSoundPanel());
        menu.Show(grid, new Point(at.Left, at.Bottom));
    }

    void Apply(AudioEndpointInfo target, bool forCalls)
    {
        var rec = app.Store.Data.Devices.GetValueOrDefault(target.InstanceId);
        if (IsRadio(rec) && !target.IsCapture &&
            MessageBox.Show(this, "That is a radio's audio. Windows sounds and other programs would then go to the radio and could be transmitted.\n\nMake it the default anyway?",
                "ShackPorts", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        if (!AudioDefaults.Set(target.Id, forCalls, out var err))
            MessageBox.Show(this, $"Could not change the default: {err}\n\nUse the Sound panel instead.", "ShackPorts");
        signature = "";
        Refresh2();
    }

    void UpdateMeters()
    {
        foreach (var l in listeners.Values) l.Drain();
        foreach (DataGridViewRow r in grid.Rows)
        {
            float p = r.Tag switch { AudioEndpointInfo e => e.Peak(), AudioSessionInfo s => s.Peak(), _ => -1 };
            if (p < 0) continue;
            var old = r.Cells[0].Value as float?;
            // smooth the fall so short peaks stay visible
            float shown = old.HasValue && p < old.Value ? Math.Max(p, old.Value * 0.75f) : p;
            r.Cells[0].Value = shown;
        }
    }

    void PaintLevel(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.ColumnIndex != 0 || e.RowIndex < 0) return;
        e.PaintBackground(e.CellBounds, false);
        if (e.Value is float v && grid.Rows[e.RowIndex].Tag != null)
        {
            var b = e.CellBounds;
            var track = new Rectangle(b.X + 8, b.Y + b.Height / 2 - 5, b.Width - 16, 10);
            using (var bg = new SolidBrush(Color.FromArgb(225, 225, 225))) e.Graphics!.FillRectangle(bg, track);
            // dB-ish scale so quiet signals still show: -60 dB .. 0 dB
            double db = v > 0 ? 20 * Math.Log10(v) : -60;
            float frac = (float)Math.Clamp((db + 60) / 60, 0, 1);
            if (frac > 0.01f)
            {
                var fill = new Rectangle(track.X, track.Y, (int)(track.Width * frac), track.Height);
                var col = db > -3 ? Color.FromArgb(210, 50, 40) : db > -12 ? Color.FromArgb(230, 170, 0) : Color.FromArgb(30, 150, 60);
                using var fb = new SolidBrush(col);
                e.Graphics!.FillRectangle(fb, fill);
            }
        }
        e.Handled = true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { Stop(); meterTimer.Dispose(); listTimer.Dispose(); snap?.Dispose(); }
        base.Dispose(disposing);
    }
}
