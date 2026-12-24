using System.Runtime.InteropServices;

namespace ShackPorts;

/// <summary>Bottom-right notification that does not steal focus from the logging / digimode program.</summary>
public sealed class Popup : Form
{
    readonly App app;
    readonly bool arrival;
    readonly string? fixedTitle;
    readonly FlowLayoutPanel flow;
    readonly Label title;
    readonly System.Windows.Forms.Timer tick = new() { Interval = 500 };
    readonly List<PopupItem> items = new();
    DateTime created = DateTime.Now;
    DateTime closeAt;
    const int W = 460;
    const int MaxRows = 10;

    /// <summary>A naming window opened from this pop-up is on screen: keep the pop-up until it is finished.</summary>
    public bool Naming { get; private set; }

    public TimeSpan Age => DateTime.Now - created;

    static readonly Color Green = Color.FromArgb(16, 124, 16);
    static readonly Color Grey = Color.FromArgb(96, 96, 96);
    static readonly Color Amber = Color.FromArgb(196, 110, 0);

    public Popup(App app, bool arrival, string? fixedTitle = null)
    {
        this.app = app;
        this.arrival = arrival;
        this.fixedTitle = fixedTitle;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.White;
        Font = new Font("Segoe UI", 9f);
        Padding = new Padding(1);
        Icon = App.AppIcon;

        var header = new Panel { Dock = DockStyle.Top, Height = 30, BackColor = arrival ? Green : Grey };
        title = new Label { AutoSize = false, Dock = DockStyle.Fill, ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 10f), TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0) };
        var close = new Label { Text = "✕", Dock = DockStyle.Right, Width = 30, ForeColor = Color.White, TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand, Font = new Font("Segoe UI", 10f) };
        close.Click += (_, _) => Close();
        var list = new Label { Text = "List", Dock = DockStyle.Right, Width = 38, ForeColor = Color.White, TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand, Font = new Font("Segoe UI", 9f, FontStyle.Underline) };
        list.Click += (_, _) => { app.ShowMain(); Close(); };
        header.Controls.Add(title);
        header.Controls.Add(list);
        header.Controls.Add(close);
        title.Click += (_, _) => app.ShowMain();

        flow = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(1, 31), Padding = new Padding(0, 2, 0, 4)
        };
        Controls.Add(flow);
        Controls.Add(header);

        tick.Tick += (_, _) =>
        {
            if (Naming) return;
            if (Bounds.Contains(Cursor.Position)) { closeAt = DateTime.Now.AddSeconds(4); return; }
            if (DateTime.Now >= closeAt) Close();
        };
        Paint += (_, e) => e.Graphics.DrawRectangle(Pens.Silver, 0, 0, Width - 1, Height - 1);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 /*NOACTIVATE*/ | 0x80 /*TOOLWINDOW*/ | 0x8 /*TOPMOST*/;
            return cp;
        }
    }

    /// <summary>For --popup-selftest: pretend it has been up for a while and is about to close.</summary>
    internal void TestClock(int ageSeconds, int closeInSeconds)
    {
        created = DateTime.Now.AddSeconds(-ageSeconds);
        closeAt = DateTime.Now.AddSeconds(closeInSeconds);
    }

    public void ShowPopup()
    {
        Show();
        tick.Start();
    }

    public void AddItems(IEnumerable<PopupItem> more)
    {
        foreach (var i in more)
            if (!items.Any(x => x.Record.InstanceId == i.Record.InstanceId)) items.Add(i);
        Rebuild();
        bool sticky = arrival && items.Any(i => i.Record.Problem != 0 || i.Record.LostCom || (!i.Record.UserLabelled && i.Record.Box == ""));
        int secs = sticky ? 60 : (arrival ? app.Store.Data.Settings.PopupSeconds : 6);
        closeAt = DateTime.Now.AddSeconds(secs);
    }

    void Rebuild()
    {
        flow.SuspendLayout();
        flow.Controls.Clear();
        var ordered = items
            .OrderBy(i => i.Record.Box == "" ? 1 : 0).ThenBy(i => i.Record.Box)
            .ThenBy(i => KindOrder(i.Record.Kind)).ThenBy(i => i.Record.Address).ToList();

        var boxes = ordered.Select(i => i.Record.Box).Where(b => b != "").Distinct().ToList();
        int unnamed = ordered.Count(i => i.Record.Box == "");
        string what = string.Join(", ", boxes);
        if (unnamed > 0) what = what == "" ? (unnamed == 1 ? ordered.First(i => i.Record.Box == "").Record.Display : $"{unnamed} devices") : what + $" + {unnamed} more";
        title.Text = fixedTitle != null ? $"{fixedTitle}: {what}" : (arrival ? "Connected: " : "Unplugged: ") + what;
        if (arrival && ordered.Any(i => i.Record.Problem != 0 || i.Record.LostCom)) title.Parent!.BackColor = Amber;

        foreach (var i in ordered.Take(MaxRows))
            flow.Controls.Add(arrival ? ArrivalRow(i) : RemovalRow(i));
        if (ordered.Count > MaxRows)
        {
            var more = new LinkLabel { Text = $"+ {ordered.Count - MaxRows} more – open the list", AutoSize = true, Margin = new Padding(10, 4, 0, 2) };
            more.LinkClicked += (_, _) => app.ShowMain();
            flow.Controls.Add(more);
        }
        flow.ResumeLayout(true);

        var size = flow.GetPreferredSize(new Size(W, 0));
        ClientSize = new Size(W, 31 + Math.Max(size.Height, 20) + 2);
        var wa = Screen.PrimaryScreen!.WorkingArea;
        Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);
        Invalidate();
    }

    static int KindOrder(string k) => k switch { "COM port" => 0, "Audio input" => 1, "Audio output" => 2, _ => 3 };

    Control ArrivalRow(PopupItem i)
    {
        var r = i.Record;
        var p = NewRowPanel();

        string head = r.Box != "" || r.Role != "" ? r.Display : r.LastName;
        if (i.IsNew) head = "NEW  " + head;
        AddLabel(p, head, bold: true, color: r.Problem != 0 ? Amber : Color.Black);

        // what a program will show you
        string addr = r.Kind switch
        {
            "COM port" or "Bluetooth COM" => $"{r.LastCom}   ({System.Text.RegularExpressions.Regex.Replace(r.LastName, @"\s*\(COM\d+\)", "")})",
            "Audio input" or "Audio output" => $"\u201C{r.LastName}\u201D",
            _ => r.LastName
        };
        if (head == r.LastName && r.LastCom == "") addr = r.Kind;
        AddLabel(p, addr, size: 9.5f, color: Color.FromArgb(0, 70, 140));

        var drv = r.Driver != "" ? $"Driver: {r.Driver} {r.DriverVersion}" : "Driver: none";
        if (r.VidPid != "") drv += $"   ·   USB {r.VidPid}";
        AddLabel(p, drv, size: 8f, color: Color.DimGray);

        if (r.Problem != 0)
            AddLabel(p, "⚠ " + DeviceScanner.ProblemText(r.Problem), color: Amber, bold: true);
        if (r.LostCom)
            AddLabel(p, $"⚠ Was {r.LastCom} – now on a {(r.Driver == "" ? "different" : r.Driver)} driver{(r.Driver.Equals("libwdi", StringComparison.OrdinalIgnoreCase) ? " (generic USB)" : "")}, so programs can no longer find {r.LastCom}.", color: Amber, bold: true);

        var links = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 0) };
        AddLink(links, r.Box == "" && !r.UserLabelled ? "Name it…" : "Edit name…", () =>
        {
            if (Naming) return;
            Naming = true;
            bool saved;
            try { saved = app.EditLabel(r.InstanceId, null, items.Select(x => x.Record.InstanceId)); }
            finally { Naming = false; closeAt = DateTime.Now.AddSeconds(10); }
            if (saved && !IsDisposed) Rebuild();
        });
        AddLink(links, r.Problem != 0 ? "Fix it…" : "Driver…", () => app.OpenFix(r.InstanceId));
        if ((r.Problem != 0 || r.LostCom) && app.QuickFix(r, i.Info) is { } qf)
            AddLink(links, $"Put back {(r.LostCom ? qf.Provider + " " : "")}driver {qf.Version}", () => app.OpenFix(r.InstanceId));
        if (i.Twin != null)
        {
            var twin = i.Twin;
            AddLink(links, $"Same as \u201C{twin.Display}\u201D?", () => { app.CopyLabel(twin, r); Rebuild(); });
        }
        p.Controls.Add(links);
        return p;
    }

    Control RemovalRow(PopupItem i)
    {
        var r = i.Record;
        var p = NewRowPanel();
        var addr = r.Address != "" && r.Address != r.Display ? "   " + r.Address : "";
        AddLabel(p, r.Display + addr, color: Color.FromArgb(64, 64, 64));
        return p;
    }

    static FlowLayoutPanel NewRowPanel() => new()
    {
        FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
        Width = W - 2, Margin = new Padding(10, 4, 6, 4)
    };

    static void AddLabel(Control p, string text, bool bold = false, float size = 9f, Color? color = null) =>
        p.Controls.Add(new Label
        {
            Text = text, AutoSize = true, MaximumSize = new Size(W - 24, 0), Margin = new Padding(0),
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
            ForeColor = color ?? Color.Black
        });

    static void AddLink(Control p, string text, Action act)
    {
        var l = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(0, 0, 14, 0) };
        l.LinkClicked += (_, _) => act();
        p.Controls.Add(l);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tick.Dispose();
        base.Dispose(disposing);
    }
}
