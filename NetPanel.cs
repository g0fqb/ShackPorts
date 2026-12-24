using System.Drawing.Drawing2D;

namespace ShackPorts;

/// <summary>Network ports the radio programs use to talk to each other: who sends -> which port -> who listens.</summary>
sealed class NetPanel : UserControl
{
    sealed class Canvas : Panel { public Canvas() { DoubleBuffered = true; AutoScroll = true; BackColor = Color.White; } }

    readonly App app;
    readonly Canvas canvas = new() { Dock = DockStyle.Fill };
    readonly System.Windows.Forms.Timer timer = new() { Interval = 3000 };
    List<NetLane> lanes = new();
    string signature = "";

    const int Lx = 16, SendW = 330, PortX = 430, PortW = 170, ListenX = 684, ListenW = 380, NodeH = 44, RowH = 54, HeadH = 34, NoteH = 38, TotalW = 1090;
    static readonly Color Prog = Color.FromArgb(255, 250, 225), Port = Color.FromArgb(232, 228, 248), Live = Color.FromArgb(220, 240, 222),
        WarnFill = Color.FromArgb(255, 230, 200), WarnLine = Color.FromArgb(200, 110, 0), WarnText = Color.FromArgb(150, 70, 0);

    public NetPanel(App app)
    {
        this.app = app;
        Dock = DockStyle.Fill;
        var intro = new Label
        {
            Dock = DockStyle.Top, Height = 58, Padding = new Padding(10, 8, 10, 0),
            Text = "Programs such as JTDX, GridTracker and Log4OM pass messages to each other through numbered network ports inside this PC. " +
                   "Each port should have one listener. Green = listening right now; amber = needs a look.\r\n" +
                   "ShackPorts only looks: it does not open these ports or change any settings. It can see that a program is listening, not that messages are arriving."
        };
        canvas.Paint += (_, e) => { e.Graphics.TranslateTransform(canvas.AutoScrollPosition.X, canvas.AutoScrollPosition.Y); Draw(e.Graphics); };
        Controls.Add(canvas); Controls.Add(intro);
        timer.Tick += (_, _) => { if (!Visible) timer.Stop(); else Rebuild(); };   // no VisibleChanged when a parent is hidden
        VisibleChanged += (_, _) => { if (Visible) { Rebuild(); timer.Start(); } else timer.Stop(); };
    }

    public void Rebuild()
    {
        lanes = NetPorts.Analyse(NetPorts.Load(app.Store.Data.Settings.IgnoredPrograms), NetPorts.OpenNow(), NetPorts.RunningFamilies());
        static string Ends(IEnumerable<NetEnd> e) => string.Join(",", e.Select(x => $"{x.Program}/{x.Sub}/{x.Running}/{x.Warn}"));
        var sig = string.Join("|", lanes.Select(l => $"{l.Host}{l.Proto}{l.Port}:{Ends(l.Senders)}>{Ends(l.Listeners)}!{string.Join(";", l.Warnings)}{l.Note}"));
        if (sig == signature) return;
        signature = sig;
        canvas.AutoScrollMinSize = new Size(TotalW, lanes.Sum(LaneHeight) + 60);
        canvas.Invalidate();
    }

    static int Rows(NetLane l) => Math.Max(1, Math.Max(l.Senders.Count, l.Listeners.Count));
    static int LaneHeight(NetLane l) => HeadH + Rows(l) * RowH + (l.Warnings.Count + (l.Note != "" ? 1 : 0)) * NoteH + 18;

    void Draw(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        using var head = new Font("Segoe UI Semibold", 9f);
        using var laneFont = new Font("Segoe UI Semibold", 11f);
        using var small = new Font("Segoe UI", 8f);
        using var note = new Font("Segoe UI", 9f);
        using var warnBrush = new SolidBrush(WarnText);
        using var laneBack = new SolidBrush(Color.FromArgb(246, 249, 253));
        if (lanes.Count == 0)
        {
            g.DrawString("No network ports found in the saved settings of JTDX, WSJT-X, JS8Call, GridTracker 2 or Log4OM 2.", note, Brushes.DimGray, Lx, 16);
            return;
        }
        g.DrawString("Sends messages", head, Brushes.DimGray, Lx, 10);
        g.DrawString("Port", head, Brushes.DimGray, PortX, 10);
        g.DrawString("Listens for them", head, Brushes.DimGray, ListenX, 10);

        void Node(Rectangle r, string title, string sub, Color fill, bool warn, bool muted)
        {
            using var path = WiringPanel.Rounded(r, 7);
            using var b = new SolidBrush(fill);
            g.FillPath(b, path);
            using var pen = new Pen(warn ? WarnLine : Color.FromArgb(150, 160, 175), warn ? 2f : 1f);
            g.DrawPath(pen, path);
            using var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString(title, head, muted ? Brushes.Gray : warn ? warnBrush : Brushes.Black, new RectangleF(r.X + 7, r.Y + 4, r.Width - 12, 18), fmt);
            g.DrawString(sub, small, muted ? Brushes.Gray : Brushes.DimGray, new RectangleF(r.X + 7, r.Y + 22, r.Width - 12, 18), fmt);
        }
        void Arrow(Rectangle a, Rectangle b, bool warn)
        {
            var p1 = new Point(a.Right, a.Top + a.Height / 2); var p2 = new Point(b.Left - 2, b.Top + b.Height / 2);
            using var pen = new Pen(warn ? WarnLine : Color.FromArgb(120, 130, 145), warn ? 2f : 1.5f) { CustomEndCap = new AdjustableArrowCap(4, 5) };
            int mx = (p1.X + p2.X) / 2;
            g.DrawBezier(pen, p1, new Point(mx, p1.Y), new Point(mx, p2.Y), p2);
        }

        int y = 34;
        foreach (var l in lanes)
        {
            int rows = Rows(l), h = LaneHeight(l) - 18;
            g.FillRectangle(laneBack, 4, y, TotalW - 8, h);
            g.DrawString($"{l.Proto} port {l.Port}", laneFont, Brushes.Black, Lx, y + 6);
            Rectangle Cell(int x, int w, int i, int n) => new(x, y + HeadH + (rows - n) * RowH / 2 + i * RowH + (RowH - NodeH) / 2, w, NodeH);
            var port = Cell(PortX, PortW, 0, 1);
            for (int i = 0; i < l.Senders.Count; i++)
            {
                var s = l.Senders[i]; var r = Cell(Lx, SendW, i, l.Senders.Count);
                Arrow(r, port, false);
                Node(r, s.Program, s.Sub + (s.Running ? "  \u2013  running" : ""), Prog, false, !s.Running);
            }
            for (int i = 0; i < l.Listeners.Count; i++)
            {
                var s = l.Listeners[i]; var r = Cell(ListenX, ListenW, i, l.Listeners.Count);
                Arrow(port, r, s.Warn);
                Node(r, s.Program, s.Sub, s.Warn ? WarnFill : s.Running ? Live : Prog, s.Warn, !s.Running && !s.Warn);
            }
            Node(port, l.Port.ToString(), l.Host == "this PC" ? "inside this PC" : l.Host, l.Warnings.Count > 0 ? WarnFill : Port, l.Warnings.Count > 0, false);
            int ny = y + HeadH + rows * RowH;
            foreach (var w in l.Warnings) { g.DrawString("\u26A0 " + w, note, warnBrush, new RectangleF(Lx, ny, TotalW - 40, NoteH)); ny += NoteH; }
            if (l.Note != "") g.DrawString(l.Note, note, Brushes.DimGray, new RectangleF(Lx, ny, TotalW - 40, NoteH));
            y += h + 18;
        }
    }

    /// <summary>The diagram as a picture (--preview net).</summary>
    public Bitmap Render()
    {
        Rebuild();
        var bmp = new Bitmap(TotalW, Math.Max(200, canvas.AutoScrollMinSize.Height));
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        Draw(g);
        return bmp;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}
