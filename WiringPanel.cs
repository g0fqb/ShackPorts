using System.Drawing.Drawing2D;

namespace ShackPorts;

/// <summary>Draws the chain for each radio: radio -> its USB COM port -> Win4IcomSuite -> Aux/CAT slot -> com0com pair -> program,
/// plus the radio's audio -> the programs set to use it. Built only from what Windows and the programs' saved settings say.</summary>
sealed class WiringPanel : UserControl
{
    sealed class Node
    {
        public int Col; public int Row;
        public string Title = ""; public string Sub = "";
        public Color Fill = Color.White; public bool Warn; public bool Muted;
        public Rectangle Box;
        public bool Wide;   // also uses the empty column to its right
    }
    sealed record Edge(Node A, Node B, string Label, bool Dashed, bool Warn);

    sealed class Lane { public string Name = ""; public string Sub = ""; public int Top; public int Rows; public List<string> Notes = new(); }

    readonly App app;
    public bool HideSerials;
    readonly Canvas canvas;
    readonly LinkLabel leftOut = new() { AutoSize = true, Margin = new Padding(16, 7, 0, 0) };
    readonly List<Node> nodes = new();
    readonly List<Edge> edges = new();
    readonly List<Lane> lanes = new();

    const int ColW = 232, NodeW = 200, NodeH = 44, RowH = 54, LaneHead = 34, Lx = 16;
    static readonly string[] ColTitles = { "Radio", "Radio's own USB port / audio", "Talks to the radio", "Aux / CAT port it shares", "Other end of the virtual pair", "Program set to use it", "" };

    static readonly Color Radio = Color.FromArgb(214, 230, 250), Port = Color.FromArgb(240, 240, 240), Hub = Color.FromArgb(220, 240, 222),
        Virt = Color.FromArgb(232, 228, 248), Prog = Color.FromArgb(255, 250, 225), AudioC = Color.FromArgb(225, 242, 248),
        WarnFill = Color.FromArgb(255, 230, 200), WarnLine = Color.FromArgb(200, 110, 0);

    sealed class Canvas : Panel
    {
        public Canvas() { DoubleBuffered = true; AutoScroll = true; BackColor = Color.White; }
    }

    public WiringPanel(App app)
    {
        this.app = app;
        Dock = DockStyle.Fill;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(6, 6, 6, 0) };
        bar.Controls.Add(new Label { AutoSize = true, Margin = new Padding(0, 4, 16, 0),
            Text = "How each radio is reached, from the programs' own saved settings. Amber = needs a look. Nothing here is changed." });
        var refresh = new Button { Text = "Refresh", AutoSize = true };
        refresh.Click += (_, _) => Rebuild();
        var save = new Button { Text = "Save picture…", AutoSize = true };
        save.Click += (_, _) => SavePicture();
        canvas = new Canvas { Dock = DockStyle.Fill };
        bar.Controls.Add(refresh); bar.Controls.Add(save); bar.Controls.Add(leftOut);
        leftOut.LinkClicked += (_, _) => { app.Store.Data.Settings.IgnoredPrograms.Clear(); app.Store.Save(); Rebuild(); };
        var tip = new ToolTip();
        canvas.MouseMove += (_, e) =>
        {
            var n = Hit(e.Location);
            string t = n != null && Ignorable(n) ? "Right-click to leave this program out" : "";
            if (tip.GetToolTip(canvas) != t) tip.SetToolTip(canvas, t);
        };
        canvas.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Right || Hit(e.Location) is not { } n || !Ignorable(n)) return;
            var prog = n.Title;
            var fam = AppConfigs.Family(prog);
            var menu = new ContextMenuStrip();
            menu.Items.Add($"Leave out {prog}", null, (_, _) => Ignore(prog));
            if (fam != prog) menu.Items.Add($"Leave out every {fam} setting", null, (_, _) => Ignore(fam));
            menu.Show(canvas, e.Location);
        };
        canvas.Paint += (_, e) => { e.Graphics.TranslateTransform(canvas.AutoScrollPosition.X, canvas.AutoScrollPosition.Y); Draw(e.Graphics); };
        Controls.Add(canvas); Controls.Add(bar);
        VisibleChanged += (_, _) => { if (Visible) Rebuild(); };
    }

    public void Rebuild()
    {
        nodes.Clear(); edges.Clear(); lanes.Clear();
        var devs = app.Store.Data.Devices.Values.ToList();
        var ignored = app.Store.Data.Settings.IgnoredPrograms;
        var uses = AppConfigs.PortUses(ignored);
        leftOut.Text = ignored.Count == 0 ? "" : $"Left out: {string.Join(", ", ignored)}  (click to bring back)";
        var setups = AppConfigs.Load();
        var pairs = Com0com.Pairs();
        string Partner(string com)
        {
            foreach (var p in pairs)
            {
                if (p.PortA.Equals(com, StringComparison.OrdinalIgnoreCase)) return p.PortB;
                if (p.PortB.Equals(com, StringComparison.OrdinalIgnoreCase)) return p.PortA;
            }
            return "";
        }
        List<PortUse> On(string com) => uses.Where(u => u.Com.Equals(com, StringComparison.OrdinalIgnoreCase)).ToList();
        bool IsHub(PortUse u) => AppConfigs.Family(u.Program) == "Win4IcomSuite";

        // a lane per radio / labelled box that has a real COM port
        var boxes = devs.Where(r => r.Box != "" && r.Kind == "COM port" && !r.Box.StartsWith("Virtual", StringComparison.OrdinalIgnoreCase))
            .GroupBy(r => r.Box).OrderBy(g => g.Any(r => r.Present) ? 0 : 1).ThenBy(g => g.Key);

        int y = 40;
        foreach (var g in boxes)
        {
            var lane = new Lane { Name = g.Key, Top = y };
            int first = nodes.Count;
            lanes.Add(lane);
            int row = 0;
            var radio = Add(0, 0, g.Key, g.Any(r => r.Present) ? "connected" : "not connected now", Radio);
            radio.Muted = !g.Any(r => r.Present);
            var serial = g.Select(r => r.Serial).FirstOrDefault(s => s != "") ?? "";
            if (serial != "" && !HideSerials) lane.Sub = "USB serial " + serial;

            bool radioHub = uses.Any(u => IsHub(u) && u.Program.Contains(g.Key, StringComparison.OrdinalIgnoreCase));
            foreach (var rp in g.OrderBy(r => r.LastCom.Length).ThenBy(r => r.LastCom))
            {
                var onPort = On(rp.LastCom);
                var hub = onPort.FirstOrDefault(u => IsHub(u) && u.Slot == 0);
                var others = onPort.Where(u => !IsHub(u)).ToList();
                var pnode = Add(1, row, rp.LastCom, rp.Role != "" ? rp.Role : rp.LastName, Port);
                edges.Add(new(radio, pnode, "USB", false, false));

                if (hub == null && others.Count == 0)
                {
                    var none = Add(2, row, "nothing set to use it", "(of the programs ShackPorts reads)", Color.White);
                    none.Muted = true;
                    edges.Add(new(pnode, none, "", true, false));
                    row++;
                    continue;
                }

                int startRow = row;
                if (hub != null)
                {
                    var h = Add(2, row, hub.Program, "talks to the radio", Hub);
                    edges.Add(new(pnode, h, "", false, false));
                    var slots = uses.Where(u => u.Program == hub.Program && u.Slot > 0).OrderBy(u => u.Slot).ToList();
                    if (slots.Count == 0) row++;
                    foreach (var s in slots)
                    {
                        var a = Add(3, row, s.Com, $"Aux/CAT {s.Slot}" + (s.Tag != "" ? $"  \u201C{s.Tag}\u201D" : ""), Virt);
                        edges.Add(new(h, a, "", false, false));
                        // anything else set to the hub's own end of the pair would fight Win4IcomSuite for it
                        foreach (var x in On(s.Com).Where(u => !IsHub(u)))
                        {
                            var wrongEnd = Add(5, row, x.Program, $"\u26A0 set to {s.Com}, Win4IcomSuite's own end", WarnFill);
                            wrongEnd.Warn = true; edges.Add(new(a, wrongEnd, "", true, true)); row++;
                        }
                        var partner = Partner(s.Com);
                        if (partner == "")
                        {
                            var np = Add(4, row, "no virtual pair", $"{s.Com} is not a com0com port", WarnFill);
                            np.Warn = true; edges.Add(new(a, np, "", true, true)); row++;
                            continue;
                        }
                        var progs = On(partner);
                        // programs that fit the slot's tag are alternatives (one at a time); a program that doesn't fit is a mistake
                        var fit = progs.Where(u => FitsTag(s.Tag, u.Program)).ToList();
                        var misfit = progs.Except(fit).ToList();
                        if (s.Tag == "" && fit.Select(u => AppConfigs.Family(u.Program)).Distinct().Count() > 1 && !fit.All(u => Digital.Any(u.Program.ToLowerInvariant().StartsWith)))
                        { misfit = fit.Skip(1).ToList(); fit = fit.Take(1).ToList(); }
                        bool bad = misfit.Count > 0 || progs.Count == 0;
                        var b = Add(4, row, partner, misfit.Count > 0 ? "\u26A0 a program here doesn\u2019t fit" : progs.Count == 0 ? "\u26A0 nothing set to use it" : "com0com pair", bad ? WarnFill : Virt);
                        b.Warn = bad;
                        edges.Add(new(a, b, "\u2194", false, false));
                        if (progs.Count == 0)
                        {
                            var want = Add(5, row, s.Tag != "" ? $"expected: {s.Tag}" : "no program", "no program is set to this port", Color.White);
                            want.Warn = true; edges.Add(new(b, want, "", true, true));
                            row++;
                        }
                        if (fit.Count > 0)
                        {
                            bool viaOmni = fit.Any(u => u.Program.StartsWith("OmniRig", StringComparison.OrdinalIgnoreCase));
                            var names = string.Join(", ", fit.Select(u => u.Program).Distinct());
                            var pn = Add(5, row, names, fit.Count > 1 ? $"{fit[0].What} \u2013 use one at a time" : fit[0].What, Prog);
                            pn.Wide = !viaOmni;
                            edges.Add(new(b, pn, "", false, false));
                            if (viaOmni) { var l4 = Add(6, row, "Log4OM (and others)", "use OmniRig", Prog); edges.Add(new(pn, l4, "", false, false)); }
                            row++;
                        }
                        foreach (var u in misfit)
                        {
                            var pn = Add(5, row, u.Program, s.Tag != "" ? $"\u26A0 but this slot is tagged \u201C{s.Tag}\u201D" : $"\u26A0 also set to {partner}", WarnFill);
                            pn.Warn = true;
                            edges.Add(new(b, pn, "", false, true));
                            if (u.Program.StartsWith("OmniRig", StringComparison.OrdinalIgnoreCase))
                            { var l4 = Add(6, row, "Log4OM (and others)", "use OmniRig", Prog); edges.Add(new(pn, l4, "", false, false)); }
                            row++;
                        }
                    }
                }
                foreach (var o in others)
                {
                    var d = Add(2, row, o.Program, $"\u26A0 direct to the radio ({o.What})", WarnFill);
                    d.Warn = radioHub;
                    if (!d.Warn) { d.Fill = Prog; d.Sub = o.What; }
                    else d.Sub = "\u26A0 bypasses Win4IcomSuite";
                    edges.Add(new(pnode, d, "", radioHub, radioHub));
                    row++;
                }
                if (row == startRow) row++;
            }

            // audio: the radio's sound devices -> programs whose setups choose them
            foreach (var ar in devs.Where(r => r.Box == g.Key && r.Kind.StartsWith("Audio")).OrderBy(r => r.Kind))
            {
                bool input = ar.Kind == "Audio input";
                var an = Add(1, row, input ? "RX audio" : "TX audio", ar.LastName, AudioC);
                edges.Add(new(radio, an, "USB", false, false));
                var users = setups.Where(p => AppConfigs.Same(input ? p.InName : p.OutName, ar.LastName)).ToList();
                if (users.Count == 0)
                {
                    var none = Add(5, row, "no program chooses it", "(of JTDX / WSJT-X / JS8Call)", Color.White);
                    none.Muted = true; edges.Add(new(an, none, "", true, false)); row++;
                }
                if (users.Count > 0)
                {
                    var pn = Add(5, row, string.Join(", ", users.Select(u => u.Program)),
                        (input ? "record from it" : "send audio to it") + (users.Count > 1 ? " \u2013 one at a time" : ""), Prog);
                    pn.Wide = true;
                    edges.Add(new(an, pn, input ? "audio \u2192" : "\u2190 audio", false, false));
                    row++;
                }
            }

            // I/Q stream port (Icom USB 3): no COM port; used by SDR programs through Icom's own driver
            foreach (var iq in devs.Where(r => r.Box == g.Key && r.Kind == "I/Q output"))
            {
                var qn = Add(1, row, "I/Q output", "USB 3 \u2013 not a COM port", AudioC);
                qn.Muted = !iq.Present;
                edges.Add(new(radio, qn, "USB 3", false, false));
                var model = new string(g.Key.Where(char.IsDigit).ToArray());
                var hdsdr = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "HDSDR");
                bool ext = model != "" && Directory.Exists(hdsdr) && Directory.GetFiles(hdsdr, $"ExtIO_IC{model}*.dll").Length > 0;
                var pn = Add(5, row, ext ? "HDSDR" : "SDR programs", ext ? $"via Icom\u2019s ExtIO_IC{model} plug-in" : "via Icom\u2019s I/Q driver", Prog);
                pn.Wide = true;
                edges.Add(new(qn, pn, "I/Q \u2192", false, false));
                row++;
            }

            lane.Rows = Math.Max(row, 1);
            for (int i = first; i < nodes.Count; i++) Place(nodes[i], lane);
            radio.Box = new Rectangle(Lx, lane.Top + LaneHead + (lane.Rows * RowH - NodeH) / 2, NodeW, NodeH);
            y = lane.Top + LaneHead + lane.Rows * RowH + 24;
        }

        int totalW = Lx + 7 * ColW + 40, totalH = y + 20;
        canvas.AutoScrollMinSize = new Size(totalW, totalH);
        canvas.Invalidate();
    }

    static readonly string[] Digital = { "jtdx", "wsjt", "js8", "mshv" };

    /// <summary>Does this program fit the tag the user gave the Win4IcomSuite slot? ("jtdx" also covers WSJT-X etc.;
    /// "log4om" also covers OmniRig, which Log4OM uses to reach the radio.)</summary>
    static bool FitsTag(string tag, string program)
    {
        string t = tag.ToLowerInvariant(), p = program.ToLowerInvariant();
        if (t == "" || p.Contains(t)) return true;
        if (t.Contains("log4om") && p.StartsWith("omnirig")) return true;
        return Digital.Any(t.Contains) && Digital.Any(p.StartsWith);
    }

    Node? Hit(Point p)
    {
        var q = new Point(p.X - canvas.AutoScrollPosition.X, p.Y - canvas.AutoScrollPosition.Y);
        return nodes.LastOrDefault(n => n.Box.Contains(q));
    }

    // program boxes only (not ports, radios, or merged "A, B, C" boxes)
    static bool Ignorable(Node n) => n.Col >= 2 && n.Fill != Virt && n.Fill != Radio && n.Fill != Port && n.Fill != AudioC
        && !n.Title.Contains(", ") && !n.Title.StartsWith("expected") && !n.Title.StartsWith("nothing") && !n.Title.StartsWith("no ")
        && !n.Title.StartsWith("Log4OM (and");

    void Ignore(string program)
    {
        if (!app.Store.Data.Settings.IgnoredPrograms.Contains(program, StringComparer.OrdinalIgnoreCase))
            app.Store.Data.Settings.IgnoredPrograms.Add(program);
        app.Store.Save();
        Rebuild();
    }

    Node Add(int col, int row, string title, string sub, Color fill)
    {
        var n = new Node { Col = col, Row = row, Title = title, Sub = sub, Fill = fill };
        nodes.Add(n);
        return n;
    }

    static void Place(Node n, Lane lane) =>
        n.Box = new Rectangle(Lx + n.Col * ColW, lane.Top + LaneHead + n.Row * RowH + (RowH - NodeH) / 2, n.Wide ? NodeW + ColW : NodeW, NodeH);

    void Draw(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        using var head = new Font("Segoe UI Semibold", 9f);
        using var laneFont = new Font("Segoe UI Semibold", 11f);
        using var title = new Font("Segoe UI Semibold", 9f);
        using var small = new Font("Segoe UI", 8f);
        for (int c = 0; c < ColTitles.Length; c++)
            g.DrawString(ColTitles[c], head, Brushes.DimGray, Lx + c * ColW, 12);

        foreach (var lane in lanes)
        {
            using var lb = new SolidBrush(Color.FromArgb(246, 249, 253));
            g.FillRectangle(lb, 4, lane.Top, 7 * ColW + 20, LaneHead + lane.Rows * RowH);
            g.DrawString(lane.Name + (lane.Sub != "" ? "    " : ""), laneFont, Brushes.Black, Lx, lane.Top + 6);
            if (lane.Sub != "")
                g.DrawString(lane.Sub, small, Brushes.Gray, Lx + g.MeasureString(lane.Name + "    ", laneFont).Width, lane.Top + 10);
        }

        foreach (var e in edges)
        {
            var a = e.A.Box; var b = e.B.Box;
            var p1 = new Point(a.Right, a.Top + a.Height / 2);
            var p2 = new Point(b.Left, b.Top + b.Height / 2);
            using var pen = new Pen(e.Warn ? WarnLine : Color.FromArgb(120, 130, 145), e.Warn ? 2f : 1.5f);
            if (e.Dashed) pen.DashStyle = DashStyle.Dash;
            int mx = (p1.X + p2.X) / 2;
            using var path = new GraphicsPath();
            path.AddBezier(p1, new Point(mx, p1.Y), new Point(mx, p2.Y), p2);
            g.DrawPath(pen, path);
            if (e.Label != "")
            {
                var sz = g.MeasureString(e.Label, small);
                var lp = new PointF(mx - sz.Width / 2, (p1.Y + p2.Y) / 2f - sz.Height / 2);
                g.FillRectangle(Brushes.White, lp.X, lp.Y, sz.Width, sz.Height);
                g.DrawString(e.Label, small, Brushes.DimGray, lp);
            }
        }

        foreach (var n in nodes)
        {
            var r = n.Box;
            using var path = Rounded(r, 7);
            using var fill = new SolidBrush(n.Fill);
            g.FillPath(fill, path);
            using var border = new Pen(n.Warn ? WarnLine : Color.FromArgb(150, 160, 175), n.Warn ? 2f : 1f);
            g.DrawPath(border, path);
            var fore = n.Muted ? Brushes.Gray : n.Warn ? new SolidBrush(Color.FromArgb(150, 70, 0)) : Brushes.Black;
            var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString(n.Title, title, fore, new RectangleF(r.X + 7, r.Y + 4, r.Width - 12, 18), fmt);
            g.DrawString(n.Sub, small, n.Muted ? Brushes.Gray : Brushes.DimGray, new RectangleF(r.X + 7, r.Y + 22, r.Width - 12, 18), fmt);
        }
    }

    internal static GraphicsPath Rounded(Rectangle r, int rad)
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

    /// <summary>The whole diagram as a picture (also used by the --preview diagnostic).</summary>
    public Bitmap Render()
    {
        if (nodes.Count == 0) Rebuild();
        var size = canvas.AutoScrollMinSize;
        var bmp = new Bitmap(Math.Max(size.Width, 400), Math.Max(size.Height, 200));
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        Draw(g);
        return bmp;
    }

    void SavePicture()
    {
        using var dlg = new SaveFileDialog { Filter = "PNG picture|*.png", FileName = $"ShackPorts wiring {DateTime.Now:yyyy-MM-dd}.png" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        using var bmp = Render();
        bmp.Save(dlg.FileName, System.Drawing.Imaging.ImageFormat.Png);
    }
}
