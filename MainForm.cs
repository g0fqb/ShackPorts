using System.Diagnostics;
using System.Text;

namespace ShackPorts;

public sealed class MainForm : Form
{
    readonly App app;
    readonly DataGridView grid, history, pairs;
    readonly TextBox search, details;
    readonly CheckBox connectedOnly, hideBluetooth;
    readonly ToolStripButton btnRemove;
    readonly Label status, updateText;
    readonly Panel updateBar;
    readonly Button updateGet, updateLater;

    public MainForm(App app)
    {
        this.app = app;
        Text = "ShackPorts – what is plugged in where";
        Icon = App.AppIcon;
        Font = new Font("Segoe UI", 9f);
        var wa = Screen.PrimaryScreen!.WorkingArea;
        Size = new Size(Math.Min(1700, wa.Width - 40), Math.Min(900, wa.Height - 40));
        StartPosition = FormStartPosition.CenterScreen;

        // ---- toolbar ----
        var ts = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 2, 6, 2), ImageScalingSize = new Size(16, 16) };
        ts.Items.Add(new ToolStripButton("Name / notes…", null, (_, _) => EditSelected()) { ToolTipText = "Give the selected device a box name, a use and notes (or double-click a row)" });
        ts.Items.Add(new ToolStripButton("Driver / COM number…", null, (_, _) => { if (Need() is { } r) DriverActions.OpenProperties(r.InstanceId, this); })
        { ToolTipText = "Device Manager properties: Update / Roll back / Uninstall driver.\nFor a COM port: Port Settings > Advanced changes the COM number." });
        ts.Items.Add(new ToolStripButton("Fix it…", null, (_, _) => { if (Need() is { } r) app.OpenFix(r.InstanceId, this); })
        { ToolTipText = "Driver problems: plain-English advice, restart / enable device,\nand pick from drivers already on this PC (e.g. older Prolific)." });
        ts.Items.Add(new ToolStripButton("Install driver from .inf…", null, (_, _) => DriverActions.InstallInf(this)));
        btnRemove = new ToolStripButton("Remove old entry…", null, (_, _) => RemoveSelected())
        { ToolTipText = "Delete a device Windows remembers but which is not plugged in.\nFrees its COM number (old CH340 cables pile these up)." };
        ts.Items.Add(btnRemove);
        ts.Items.Add(new ToolStripSeparator());
        ts.Items.Add(new ToolStripButton("Sound panel", null, (_, _) => DriverActions.OpenSoundPanel())
        { ToolTipText = "Windows Sound control panel. Properties on an audio device lets you rename\n\"USB Audio CODEC\" to e.g. \"IC-7610\" so JTDX / WSJT-X show that name." });
        ts.Items.Add(new ToolStripButton("Device Manager", null, (_, _) => DriverActions.OpenDeviceManager()));
        ts.Items.Add(new ToolStripSeparator());
        ts.Items.Add(new ToolStripButton("Export CSV…", null, (_, _) => ExportCsv()));
        ts.Items.Add(new ToolStripButton("Rescan", null, (_, _) => app.Rescan()));
        ts.Items.Add(new ToolStripButton("What's connected now", null, (_, _) => app.TestPopup()) { ToolTipText = "Pop up a summary of every radio, COM port and audio device connected right now" });
        ts.Items.Add(new ToolStripButton("Help / About", null, (_, _) => app.ShowAbout(this)) { Alignment = ToolStripItemAlignment.Right });
        ts.Items.Add(new ToolStripButton("\u2665 Support", null, (_, _) => AboutDialog.OpenSupport())
        { Alignment = ToolStripItemAlignment.Right, ForeColor = Color.FromArgb(196, 110, 0), ToolTipText = "ShackPorts is free. If you would like to help, this opens PayPal in your browser." });

        // stays put after "Later" hides the bar, so an update can't be missed
        updateButton = new ToolStripButton("Update available", null, (_, _) => Updates.OpenDownloadPage())
        {
            Alignment = ToolStripItemAlignment.Right, Visible = false, ForeColor = Color.White, BackColor = Color.FromArgb(0, 103, 192),
            Font = new Font("Segoe UI Semibold", 9f), ToolTipText = "Opens the download page in your browser",
        };
        ts.Items.Add(updateButton);
        Activated += (_, _) => app.CheckForUpdateIfDue();

        // ---- filter bar ----
        var fb = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(8, 5, 8, 0) };
        fb.Controls.Add(new Label { Text = "Search:", AutoSize = true, Margin = new Padding(0, 4, 4, 0) });
        search = new TextBox { Width = 220, PlaceholderText = "COM8, 7610, audio, CH340…" };
        search.TextChanged += (_, _) => RefreshAll();
        fb.Controls.Add(search);
        connectedOnly = new CheckBox { Text = "Connected now only", AutoSize = true, Margin = new Padding(16, 3, 0, 0) };
        connectedOnly.CheckedChanged += (_, _) => RefreshAll();
        fb.Controls.Add(connectedOnly);
        hideBluetooth = new CheckBox { Text = "Hide Bluetooth", AutoSize = true, Checked = true, Margin = new Padding(16, 3, 0, 0) };
        hideBluetooth.CheckedChanged += (_, _) => RefreshAll();
        fb.Controls.Add(hideBluetooth);
        status = new Label { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(24, 4, 0, 0) };
        fb.Controls.Add(status);

        // ---- device grid ----
        grid = MakeGrid();
        AddCol(grid, "on", "", 26);
        AddCol(grid, "role", "Used for", 0);
        AddCol(grid, "addr", "Port / audio device (name programs show)", 0);
        AddCol(grid, "setin", "Programs set to use it", 0);
        AddCol(grid, "kind", "Type", 0);
        AddCol(grid, "name", "Hardware", 0);
        AddCol(grid, "driver", "Driver", 0);
        AddCol(grid, "last", "Last connected", 0);
        AddCol(grid, "notes", "Notes", -1);
        grid.Columns["on"]!.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        grid.Columns["on"]!.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
        grid.ShowCellToolTips = true;
        grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditSelected(); };
        grid.SelectionChanged += (_, _) =>
        {
            if (grid.SelectedRows.Count > 0 && grid.SelectedRows[0].Tag == null)
            {
                int idx = grid.SelectedRows[0].Index + 1;
                if (idx < grid.Rows.Count) { grid.ClearSelection(); grid.Rows[idx].Selected = true; grid.CurrentCell = grid.Rows[idx].Cells[1]; }
            }
            ShowDetails();
        };
        grid.CellMouseDown += (_, e) => { if (e.Button == MouseButtons.Right && e.RowIndex >= 0) { grid.ClearSelection(); grid.Rows[e.RowIndex].Selected = true; grid.CurrentCell = grid.Rows[e.RowIndex].Cells[1]; } };
        grid.ContextMenuStrip = RowMenu();

        details = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9f), BackColor = Color.FromArgb(250, 250, 250) };

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 470 };
        split.Panel1.Controls.Add(grid);
        split.Panel2.Controls.Add(details);

        // ---- history grid ----
        history = MakeGrid();
        AddCol(history, "time", "Time", 0);
        AddCol(history, "action", "Event", 0);
        AddCol(history, "dev", "Device", 0);
        AddCol(history, "addr", "Port / audio device", -1);

        // ---- com0com virtual cables ----
        pairs = MakeGrid();
        AddCol(pairs, "n", "Pair", 0); pairs.Columns["n"].MinimumWidth = 50;
        AddCol(pairs, "a", "End 1", 0);
        AddCol(pairs, "b", "End 2", 0);
        AddCol(pairs, "box", "Radio", 0);
        AddCol(pairs, "use", "Used by", 0);
        AddCol(pairs, "progs", "Programs set to use each end (from their settings)", 0);
        AddCol(pairs, "notes", "Notes", -1);
        pairs.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) ChangePair(); };
        var pts = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 2, 6, 2) };
        pts.Items.Add(new ToolStripButton("New COM port pair…", null, (_, _) => NewPair()));
        pts.Items.Add(new ToolStripButton("Change numbers / label…", null, (_, _) => ChangePair()));
        pts.Items.Add(new ToolStripButton("Remove pair…", null, (_, _) => RemovePair()));
        pts.Items.Add(new ToolStripSeparator());
        pts.Items.Add(new ToolStripLabel("Each pair is two COM ports joined back to back: whatever one end sends comes out of the other. Changes ask for administrator permission.") { ForeColor = Color.DimGray });
        var t3 = new TabPage("Virtual COM ports (com0com)");
        t3.Controls.Add(pairs); t3.Controls.Add(pts);
        if (Com0com.Folder == null)
        {
            // ShackPorts drives com0com's own signed driver: without it there are no virtual COM ports to make
            bool driverThere = Com0com.Pairs().Count > 0;
            var banner = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = Color.FromArgb(255, 244, 214), Padding = new Padding(10, 8, 10, 6) };
            var msg = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 24, Font = new Font("Segoe UI Semibold", 9.5f),
                Text = driverThere ? "\u26A0 com0com's setup program is missing, so pairs cannot be made or changed here. Reinstall com0com to fix it."
                                   : "\u26A0 com0com is not installed. ShackPorts needs it to make virtual COM ports (it uses com0com's Microsoft-signed driver)." };
            var get = new LinkLabel { Dock = DockStyle.Top, AutoSize = false, Height = 22,
                Text = "Download com0com 3.0.0.0 (signed) from SourceForge \u2013 take the \u201Csigned\u201D zip, run setup, then reopen this tab" };
            get.LinkClicked += (_, _) => Process.Start(new ProcessStartInfo("https://sourceforge.net/projects/com0com/files/com0com/3.0.0.0/") { UseShellExecute = true });
            banner.Controls.Add(get); banner.Controls.Add(msg);
            t3.Controls.Add(banner);
            foreach (ToolStripItem it in pts.Items) if (it is ToolStripButton) it.Enabled = false;
        }

        var audio = new AudioPanel(app);
        var t4 = new TabPage("Audio – who is using what");
        t4.Controls.Add(audio);

        var wiring = new WiringPanel(app);
        var t5 = new TabPage("Wiring diagram");
        t5.Controls.Add(wiring);

        var t6 = new TabPage("Program messages (UDP / TCP)");
        t6.Controls.Add(new NetPanel(app));

        var tabs = MakeTabs();
        var t1 = new TabPage("Devices"); t1.Controls.Add(split); t1.Controls.Add(fb);
        var t2 = new TabPage("Plug / unplug history"); t2.Controls.Add(history);
        tabs.TabPages.Add(t1); tabs.TabPages.Add(t5); tabs.TabPages.Add(t6); tabs.TabPages.Add(t4); tabs.TabPages.Add(t3); tabs.TabPages.Add(t2);
        foreach (TabPage p in tabs.TabPages) p.Font = Font;   // tab headers are bold; page contents stay regular

        updateBar = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = Color.FromArgb(222, 236, 249), Visible = false };
        updateText = new Label { AutoSize = true, Location = new Point(12, 11), Font = new Font("Segoe UI Semibold", 9.5f) };
        updateGet = new Button { Text = "Download\u2026", AutoSize = true, Top = 6, BackColor = Color.White };
        updateGet.Click += (_, _) => Updates.OpenDownloadPage();
        updateLater = new Button { Text = "Later", AutoSize = true, Top = 6, BackColor = Color.White };
        updateLater.Click += (_, _) => { laterVersion = app.Newer; updateBar.Visible = false; };
        updateBar.Controls.AddRange(new Control[] { updateText, updateGet, updateLater });

        Controls.Add(tabs);
        Controls.Add(updateBar);
        Controls.Add(ts);
        ShowUpdateBar();

        FormClosing += (_, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
        };
    }

    readonly ToolStripButton updateButton;
    Version? laterVersion;

    /// <summary>The "newer version" bar: only there when a check has found one.</summary>
    public void ShowUpdateBar()
    {
        if (IsDisposed) return;
        updateBar.Visible = app.Newer != null && app.Newer != laterVersion;
        updateButton.Visible = app.Newer != null;
        if (app.Newer == null) return;
        updateButton.Text = $"Update to {app.Newer}";
        updateText.Text = $"ShackPorts {app.Newer} is available (you have {Updates.Current}). To update: Exit from the tray icon, then replace ShackPorts.exe. Your names are kept.";
        updateGet.Left = updateText.Left + updateText.PreferredWidth + 16;
        updateLater.Left = updateGet.Left + updateGet.PreferredSize.Width + 8;
    }

    // Win11's default tab headers are flat grey text and easy to miss (user, 20 Dec 2026):
    // draw them as clear buttons - selected = accent blue with white text, others = grey boxes.
    static TabControl MakeTabs()
    {
        var accent = Color.FromArgb(0, 103, 192);
        var tabs = new TabControl
        {
            Dock = DockStyle.Fill, DrawMode = TabDrawMode.OwnerDrawFixed,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold), Padding = new Point(16, 8),
        };
        tabs.DrawItem += (_, e) =>
        {
            var tc = (TabControl)_!;
            bool sel = e.Index == tc.SelectedIndex;
            var r = tc.GetTabRect(e.Index); r.Inflate(-2, -1);
            using var back = new SolidBrush(sel ? accent : Color.FromArgb(232, 232, 232));
            e.Graphics.FillRectangle(back, r);
            using var pen = new Pen(sel ? accent : Color.FromArgb(180, 180, 180));
            e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
            TextRenderer.DrawText(e.Graphics, tc.TabPages[e.Index].Text, tc.Font, r,
                sel ? Color.White : Color.FromArgb(40, 40, 40),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        };
        tabs.SelectedIndexChanged += (_, _) => tabs.Invalidate();
        return tabs;
    }

    static DataGridView MakeGrid() => new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false, BackgroundColor = Color.White, BorderStyle = BorderStyle.None,
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
        GridColor = Color.Gainsboro, EnableHeadersVisualStyles = false,
        ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.FromArgb(240, 240, 240), Font = new Font("Segoe UI Semibold", 9f) }
    };

    /// <summary>width 0 = fit the longest text, -1 = take the remaining space, else fixed.</summary>
    static void AddCol(DataGridView g, string name, string header, int width)
    {
        var c = new DataGridViewTextBoxColumn { Name = name, HeaderText = header, SortMode = DataGridViewColumnSortMode.NotSortable };
        if (width > 0) { c.Width = width; c.AutoSizeMode = DataGridViewAutoSizeColumnMode.None; }
        else if (width == 0) c.AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells;
        else { c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; c.MinimumWidth = 250; }
        g.Columns.Add(c);
    }

    ContextMenuStrip RowMenu()
    {
        var m = new ContextMenuStrip();
        m.Items.Add("Name / notes…", null, (_, _) => EditSelected());
        m.Items.Add("Fix it…", null, (_, _) => { if (Need() is { } r) app.OpenFix(r.InstanceId, this); });
        m.Items.Add("Driver / COM number…", null, (_, _) => { if (Need() is { } r) DriverActions.OpenProperties(r.InstanceId, this); });
        m.Items.Add("Copy COM / audio name", null, (_, _) => { if (Selected() is { } r && r.Address != "") Clipboard.SetText(r.Address); });
        m.Items.Add("Copy device ID", null, (_, _) => { if (Selected() is { } r) Clipboard.SetText(r.InstanceId); });
        var mute = new ToolStripMenuItem("Don't tell me about this device");
        mute.Click += (_, _) =>
        {
            if (Selected() is not { } r) return;
            r.Muted = !r.Muted;
            app.Store.Save();
            RefreshAll();
        };
        m.Items.Add(mute);
        m.Opening += (_, _) => { var r = Selected(); mute.Enabled = r != null; mute.Checked = r?.Muted == true; };
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Remove old entry from Windows…", null, (_, _) => RemoveSelected());
        m.Items.Add("Forget in this list only", null, (_, _) =>
        {
            if (Selected() is { } r && MessageBox.Show(this, $"Forget \u201C{r.Display}\u201D and its notes? (Windows is not changed.)", "ShackPorts", MessageBoxButtons.YesNo) == DialogResult.Yes)
                app.ForgetRecord(r.InstanceId);
        });
        return m;
    }

    DeviceRecord? Need()
    {
        var r = Selected();
        if (r == null) MessageBox.Show(this, "Select a device in the list first.", "ShackPorts");
        return r;
    }

    DeviceRecord? Selected() =>
        grid.SelectedRows.Count > 0 && grid.SelectedRows[0].Tag is string id && app.Store.Data.Devices.TryGetValue(id, out var r) ? r : null;

    void EditSelected()
    {
        if (Need() is { } r) app.EditLabel(r.InstanceId, this);
    }

    void RemoveSelected()
    {
        if (Selected() is not { } r) return;
        if (r.Present)
        {
            MessageBox.Show(this, "That device is plugged in now. Only entries for devices that are not connected can be removed here.\n\nTo change its driver use \u201CDriver / COM number…\u201D.", "ShackPorts");
            return;
        }
        if (MessageBox.Show(this,
                $"Remove Windows' remembered entry for\n\n  {r.Display}\n  {r.LastName}\n\nThis frees {(r.LastCom != "" ? r.LastCom : "its slot")}. If the device is plugged in again later Windows simply re-creates it (possibly with a different COM number).\n\nContinue? (needs administrator)",
                "Remove old entry", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        DriverActions.RemoveDevice(r.InstanceId, this);
    }

    List<PortUse> portUses = new();

    List<PortUse> UsesOf(string com) => com == "" ? new() : portUses.Where(u => u.Com.Equals(com, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>More than one different program set to open the same COM port.</summary>
    static bool Clash(List<PortUse> uses) => uses.Select(u => AppConfigs.Family(u.Program)).Distinct().Count() > 1;

    /// <summary>Programs set to one of a radio's own USB COM ports although Win4IcomSuite looks after that radio
    /// (in that kind of shack everything else should go through Win4IcomSuite's virtual ports).</summary>
    List<PortUse> Bypassing(DeviceRecord r, List<PortUse> uses)
    {
        if (r.Kind != "COM port" || r.Box == "" || r.VidPid == "") return new();
        bool hub = portUses.Any(u => AppConfigs.Family(u.Program) == "Win4IcomSuite" && u.Program.Contains(r.Box, StringComparison.OrdinalIgnoreCase));
        return hub ? uses.Where(u => AppConfigs.Family(u.Program) != "Win4IcomSuite").ToList() : new();
    }

    static string ProgList(List<PortUse> uses) => string.Join(", ", uses.Select(u => u.Program).Distinct());

    public void RefreshAll()
    {
        if (IsDisposed) return;
        portUses = AppConfigs.PortUses(app.Store.Data.Settings.IgnoredPrograms);
        string? selId = Selected()?.InstanceId;
        string q = search.Text.Trim();
        var rows = app.Store.Data.Devices.Values
            .Where(r => !connectedOnly.Checked || r.Present)
            .Where(r => !hideBluetooth.Checked || r.Kind != "Bluetooth COM")
            .Where(r => q == "" || Matches(r, q))
            .OrderBy(r => r.Present ? 0 : 1)
            .ThenBy(r => r.Box == "" ? 1 : 0).ThenBy(r => r.Box)
            .ThenBy(r => KindOrder(r.Kind)).ThenBy(r => ComNum(r.LastCom)).ThenBy(r => r.LastName)
            .ToList();

        grid.SuspendLayout();
        grid.Rows.Clear();
        string? lastGroup = null;
        foreach (var r in rows)
        {
            string group = !r.Present ? "Not connected now (remembered by Windows)"
                         : r.Box != "" ? r.Box : "Other connected devices";
            if (group != lastGroup)
            {
                lastGroup = group;
                int g = grid.Rows.Add("", group);
                var gr = grid.Rows[g];
                gr.Tag = null;
                gr.DefaultCellStyle.BackColor = Color.FromArgb(228, 238, 248);
                gr.DefaultCellStyle.SelectionBackColor = Color.FromArgb(228, 238, 248);
                gr.DefaultCellStyle.SelectionForeColor = Color.Black;
                gr.DefaultCellStyle.Font = new Font("Segoe UI Semibold", 9.5f);
                gr.Height = 28;
            }
            var driver = r.Driver != "" ? $"{ShortProvider(r.Driver)} {r.DriverVersion}" : (r.Present ? "none" : "");
            var hw = System.Text.RegularExpressions.Regex.Replace(r.LastName, @"\s*\(COM\d+\)", "");
            if (r.Kind.StartsWith("Audio")) hw = r.VidPid != "" ? "USB audio"
                : r.LastName.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase) ? "VB-Audio virtual cable" : "built-in / Bluetooth audio";
            if (r.Kind == "Virtual COM") hw = "com0com";
            var used = r.Present ? (r.Role != "" ? r.Role : (r.Box == "" ? "" : r.Kind)) : r.Display;
            var addr = r.Address != "" ? r.Address : r.LastName;
            if (r.Kind == "Virtual COM") addr = r.LastName.Replace("com0com virtual COM pair ", "") + "   (virtual COM pair)";
            var uses = r.Kind.Contains("COM") ? UsesOf(r.LastCom) : new();
            var bypass = Bypassing(r, uses);
            var setin = (Clash(uses) || bypass.Count > 0 ? "\u26A0 " : "") + ProgList(uses);
            int i = grid.Rows.Add(r.Present ? "●" : "", used, addr, setin, r.Kind, hw, driver,
                Fmt(r.LastConnected), r.Notes.Replace("\r\n", "  ").Replace('\n', ' '));
            var row = grid.Rows[i];
            row.Tag = r.InstanceId;
            if (r.Present) row.Cells[0].Style.ForeColor = Color.FromArgb(16, 140, 16);
            else row.DefaultCellStyle.ForeColor = Color.Gray;
            if (Clash(uses) || bypass.Count > 0) row.Cells["setin"].Style.ForeColor = Color.FromArgb(190, 100, 0);
            if (r.LostCom)
            {
                row.DefaultCellStyle.BackColor = Color.FromArgb(255, 240, 210);
                row.Cells["kind"].Value = $"⚠ was {r.LastCom}";
                row.Cells["driver"].Value = $"{r.Driver} (COM driver was {ShortProvider(r.ComDriver)} {r.ComDriverVersion})";
            }
            if (r.Problem != 0)
            {
                row.DefaultCellStyle.BackColor = Color.FromArgb(255, 240, 210);
                row.Cells["driver"].Value = "⚠ " + DeviceScanner.ProblemText(r.Problem);
            }
            if (r.InstanceId == selId) { row.Selected = true; grid.CurrentCell = row.Cells[1]; }
        }
        grid.ResumeLayout();
        if (Selected() == null)
            foreach (DataGridViewRow row in grid.Rows)
                if (row.Tag is string) { grid.ClearSelection(); row.Selected = true; grid.CurrentCell = row.Cells[1]; break; }

        int on = app.Store.Data.Devices.Values.Count(r => r.Present);
        int ghostsCom = app.Store.Data.Devices.Values.Count(r => !r.Present && r.Kind == "COM port");
        status.Text = $"{on} connected  ·  {app.Store.Data.Devices.Count} remembered  ·  {ghostsCom} old COM entries not connected";

        history.SuspendLayout();
        history.Rows.Clear();
        foreach (var e in Enumerable.Reverse(app.Store.Data.Events).Take(1000))
        {
            int i = history.Rows.Add(e.Time.ToString("yyyy-MM-dd HH:mm:ss"), e.Action, e.Description, e.Address);
            history.Rows[i].DefaultCellStyle.ForeColor = e.Action == "Connected" ? Color.FromArgb(16, 110, 16) : Color.DimGray;
        }
        history.ResumeLayout();
        RefreshPairs();
        ShowDetails();
    }

    // ---------- com0com ----------

    DeviceRecord? PairRec(int n, char end) =>
        app.Store.Data.Devices.TryGetValue($@"COM0COM\PORT\CNC{end}{n}", out var r) ? r : null;

    void RefreshPairs()
    {
        int? sel = pairs.SelectedRows.Count > 0 ? pairs.SelectedRows[0].Tag as int? : null;
        pairs.Rows.Clear();
        foreach (var p in Com0com.Pairs())
        {
            var ra = PairRec(p.Index, 'A');
            var rb = PairRec(p.Index, 'B');
            var notes = string.Join("  ", new[] { ra?.Notes, rb?.Notes }.Where(x => !string.IsNullOrEmpty(x)).Distinct());
            string End(string com)
            {
                var u = UsesOf(com);
                return u.Count == 0 ? $"{com}: \u26A0 nothing" : $"{com}: {(Clash(u) ? "\u26A0 " : "")}{ProgList(u)}";
            }
            var ua = UsesOf(p.PortA); var ub = UsesOf(p.PortB);
            bool pairWarn = ua.Count == 0 || ub.Count == 0 || Clash(ua) || Clash(ub);
            int i = pairs.Rows.Add(p.Index, p.PortA, p.PortB, ra?.Box ?? "", ra?.Role ?? "", $"{End(p.PortA)}    \u2194    {End(p.PortB)}", notes);
            if (pairWarn) pairs.Rows[i].Cells["progs"].Style.ForeColor = Color.FromArgb(190, 100, 0);
            pairs.Rows[i].Tag = p.Index;
            if (p.Index == sel) pairs.Rows[i].Selected = true;
        }
    }

    readonly Dictionary<string, (string box, string use)> pendingPairLabels = new();

    void NewPair()
    {
        var used = Com0com.UsedComNumbers(app.Store.Data.Devices.Values);
        int a = Com0com.NextFree(used);
        using var dlg = new PairDialog("New virtual COM pair", a, a + 1, app.BoxNames(), "", "", used);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        pendingPairLabels[$"COM{dlg.A.Value}"] = (dlg.Box.Text.Trim(), dlg.Use.Text.Trim());
        pendingPairLabels[$"COM{dlg.B.Value}"] = (dlg.Box.Text.Trim(), dlg.Use.Text.Trim());
        Com0com.Run($"install PortName=COM{dlg.A.Value} PortName=COM{dlg.B.Value}", this, AfterPairChange);
    }

    void ChangePair()
    {
        if (pairs.SelectedRows.Count == 0 || pairs.SelectedRows[0].Tag is not int n) return;
        var p = Com0com.Pairs().FirstOrDefault(x => x.Index == n);
        if (p == null) return;
        var ra = PairRec(n, 'A');
        var used = Com0com.UsedComNumbers(app.Store.Data.Devices.Values.Where(r => r != ra && r != PairRec(n, 'B')));
        used.Remove(Num(p.PortA)); used.Remove(Num(p.PortB));
        using var dlg = new PairDialog($"Virtual COM pair {n}", Num(p.PortA), Num(p.PortB), app.BoxNames(), ra?.Box ?? "", ra?.Role ?? "", used);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        foreach (var r in new[] { ra, PairRec(n, 'B') })
            if (r != null) { r.Box = dlg.Box.Text.Trim(); r.Role = dlg.Use.Text.Trim(); r.UserLabelled = true; }
        app.Store.Save();
        var args = new List<string>();
        if ($"COM{dlg.A.Value}" != p.PortA) args.Add($"change CNCA{n} PortName=COM{dlg.A.Value}");
        if ($"COM{dlg.B.Value}" != p.PortB) args.Add($"change CNCB{n} PortName=COM{dlg.B.Value}");
        if (args.Count == 0) { RefreshAll(); return; }
        Com0com.Run(string.Join("; & .\\setupc.exe --silent ", args), this, AfterPairChange);
    }

    void RemovePair()
    {
        if (pairs.SelectedRows.Count == 0 || pairs.SelectedRows[0].Tag is not int n) return;
        var p = Com0com.Pairs().FirstOrDefault(x => x.Index == n);
        if (p == null) return;
        if (MessageBox.Show(this, $"Remove virtual COM pair {p.PortA} \u2194 {p.PortB}?\n\nAny program set to use {p.PortA} or {p.PortB} will lose its connection. Close those programs first.",
                "Remove virtual COM pair", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        Com0com.Run($"remove {n}", this, AfterPairChange);
    }

    void AfterPairChange()
    {
        app.Rescan();
        bool changed = false;
        foreach (var r in app.Store.Data.Devices.Values.Where(r => r.Kind == "Virtual COM" && r.Present))
            if (pendingPairLabels.TryGetValue(r.LastCom, out var l) && !r.UserLabelled)
            { r.Box = l.box; r.Role = l.use; r.UserLabelled = true; changed = true; }
        pendingPairLabels.Clear();
        if (changed) { app.Store.Save(); RefreshAll(); }
    }

    static int Num(string com) => com.StartsWith("COM") && int.TryParse(com[3..], out var n) ? n : 1;

    static string ShortProvider(string p) => p
        .Replace("Silicon Laboratories Inc.", "Silicon Labs")
        .Replace("Vyacheslav Frolov", "com0com")
        .Replace("Microsoft", "Windows");

    static bool Matches(DeviceRecord r, string q) =>
        new[] { r.Box, r.Role, r.Notes, r.LastName, r.LastCom, r.Kind, r.VidPid, r.Serial, r.Driver, r.InstanceId }
            .Any(s => s.Contains(q, StringComparison.OrdinalIgnoreCase));

    static int KindOrder(string k) => k switch { "COM port" => 0, "Virtual COM" => 1, "Audio input" => 2, "Audio output" => 3, _ => 4 };
    static int ComNum(string c) => c.StartsWith("COM") && int.TryParse(c[3..], out var n) ? n : 9999;
    static string Fmt(DateTime? t) => t?.ToString("yyyy-MM-dd HH:mm") ?? "";

    void ShowDetails()
    {
        if (Selected() is not { } r) { details.Text = ""; return; }
        btnRemove.Enabled = !r.Present;
        var d = app.Live(r.InstanceId);
        var sb = new StringBuilder();
        sb.AppendLine($"{r.Display}");
        sb.AppendLine(new string('-', 70));
        sb.AppendLine($"Status        : {(r.Present ? "connected" : "not connected")}{(r.Problem != 0 ? "   ⚠ " + DeviceScanner.ProblemText(r.Problem) : "")}");
        sb.AppendLine($"Windows name  : {r.LastName}");
        if (r.LastCom != "") sb.AppendLine($"COM port      : {r.LastCom}");
        if (d?.PairCom is { Length: > 0 } pc) sb.AppendLine($"Other end     : {pc}  (com0com virtual COM pair: what is written to one end comes out of the other)");
        sb.AppendLine($"Type / class  : {r.Kind}  ({r.Class})");
        if (r.Box != "") sb.AppendLine($"Radio / box   : {r.Box}");
        if (r.VidPid != "") sb.AppendLine($"USB VID:PID   : {r.VidPid}");
        if (r.Serial != "") sb.AppendLine($"USB serial    : {r.Serial}");
        if (r.FirstSeen != null) sb.AppendLine($"First seen    : {r.FirstSeen:yyyy-MM-dd}");
        if (r.Muted) sb.AppendLine("Pop-ups       : off for this device (right-click it to turn them back on)");
        if (r.Notes != "") sb.AppendLine($"Notes         : {r.Notes.Replace("\n", "\n                ")}");
        var setups = r.Kind.Contains("COM") ? UsesOf(r.LastCom) : new();
        if (setups.Count > 0)
        {
            sb.AppendLine($"Set up in     : {string.Join("\r\n                ", setups.Select(u => $"{u.Program}  \u2013  {u.What}"))}");
            var byp = Bypassing(r, setups);
            if (byp.Count > 0)
                sb.AppendLine($"                \u26A0 {ProgList(byp)} {(byp.Select(u => u.Program).Distinct().Count() > 1 ? "are" : "is")} set to the radio's own port, not to one of Win4IcomSuite's" +
                              "\r\n                  virtual ports. Fine for occasional use with Win4IcomSuite closed.");
            else if (Clash(setups))
                sb.AppendLine($"                \u26A0 Only one program can have {r.LastCom} open at a time. Fine if you never run these together;" +
                              "\r\n                  otherwise one of them will report the port as busy.");
        }
        else if (r.Kind == "Virtual COM")
            sb.AppendLine("Set up in     : \u26A0 no program's saved settings use this end of the pair (of the programs ShackPorts can read)");
        if (d != null)
        {
            if (d.BusDesc != "") sb.AppendLine($"USB says      : {d.BusDesc}");
            if (d.Manufacturer != "") sb.AppendLine($"Manufacturer  : {d.Manufacturer}");
            sb.AppendLine($"Driver        : {(d.DriverProvider == "" ? "none" : $"{d.DriverProvider}  {d.DriverVersion}  {d.DriverDate:yyyy-MM-dd}")}");
            if (d.DriverDesc != "") sb.AppendLine($"Driver name   : {d.DriverDesc}");
            if (d.DriverInf != "") sb.AppendLine($"Driver file   : C:\\Windows\\INF\\{d.DriverInf}");
            if (d.HardwareIds.Length > 0) sb.AppendLine($"Hardware IDs  : {string.Join("\r\n                ", d.HardwareIds)}");
            if (d.LocationInfo != "") sb.AppendLine($"Location      : {d.LocationInfo}");
            if (d.Hub != "") sb.AppendLine($"Plugged into  : {d.Hub}");
            if (d.FirstInstall != null) sb.AppendLine($"First install : {d.FirstInstall:yyyy-MM-dd HH:mm}");
        }
        sb.AppendLine($"Last connected: {Fmt(r.LastConnected)}     Last unplugged: {Fmt(r.LastDisconnected)}");
        sb.AppendLine($"Device ID     : {r.InstanceId}");
        if (r.Serial == "" && r.InstanceId.StartsWith(@"USB\") && r.Kind == "COM port")
            sb.AppendLine("\r\nNo serial number: Windows tells copies of this cable apart by USB socket, so\r\nthe same cable in a different socket gets a new COM number. Use the same socket.");
        details.Text = sb.ToString();
    }

    void ExportCsv()
    {
        using var sfd = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = $"shack-devices-{DateTime.Now:yyyy-MM-dd}.csv" };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        static string C(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        var sb = new StringBuilder("Connected,Box,Used for,COM / audio name,Type,Windows name,Driver,Driver version,USB VID:PID,Serial,Last connected,First seen,Notes,Device ID\r\n");
        foreach (var r in app.Store.Data.Devices.Values.OrderBy(r => r.Box == "" ? 1 : 0).ThenBy(r => r.Box).ThenBy(r => r.LastCom))
            sb.AppendLine(string.Join(",", new[] { r.Present ? "yes" : "no", r.Box, r.Role, r.Address, r.Kind, r.LastName, r.Driver, r.DriverVersion, r.VidPid, r.Serial, Fmt(r.LastConnected), r.FirstSeen?.ToString("yyyy-MM-dd") ?? "", r.Notes, r.InstanceId }.Select(C)));
        File.WriteAllText(sfd.FileName, sb.ToString(), new UTF8Encoding(true));
    }
}
