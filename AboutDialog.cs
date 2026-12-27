using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace ShackPorts;

/// <summary>The ShackPorts logo: a lattice mast sending out radio waves, over a USB plug.</summary>
static class Logo
{
    public static void Draw(Graphics g, float s)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float r = s * 0.22f;
        using (var path = new GraphicsPath())
        {
            path.AddArc(0, 0, r, r, 180, 90); path.AddArc(s - r - 1, 0, r, r, 270, 90);
            path.AddArc(s - r - 1, s - r - 1, r, r, 0, 90); path.AddArc(0, s - r - 1, r, r, 90, 90);
            path.CloseFigure();
            using var bg = new LinearGradientBrush(new PointF(0, 0), new PointF(0, s), Color.FromArgb(18, 96, 168), Color.FromArgb(8, 52, 104));
            g.FillPath(bg, path);
        }
        float cx = s / 2f;
        float w = Math.Max(1.4f, s / 18f);
        using var white = new Pen(Color.White, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var amber = new Pen(Color.FromArgb(255, 184, 28), w) { StartCap = LineCap.Round, EndCap = LineCap.Round };

        // mast
        float top = s * 0.26f, foot = s * 0.70f, half = s * 0.13f;
        g.DrawLine(white, cx, top, cx - half, foot);
        g.DrawLine(white, cx, top, cx + half, foot);
        if (s >= 32)
        {
            using var thin = new Pen(Color.White, w * 0.6f);
            for (int i = 1; i <= 3; i++)
            {
                float y = top + (foot - top) * i / 4f, dx = half * i / 4f;
                g.DrawLine(thin, cx - dx, y, cx + dx, y);
            }
        }
        g.FillEllipse(Brushes.White, cx - w * 1.1f, top - w * 1.1f, w * 2.2f, w * 2.2f);

        // radio waves either side of the mast tip
        for (int i = 1; i <= (s >= 32 ? 3 : 2); i++)
        {
            float rr = s * (0.09f + 0.075f * i);
            var rect = new RectangleF(cx - rr, top - rr, rr * 2, rr * 2);
            g.DrawArc(amber, rect, 200, 50);
            g.DrawArc(amber, rect, -70, 50);
        }

        // USB plug at the foot
        float pw = s * 0.30f, ph = s * 0.12f, py = s * 0.74f;
        using var plug = new SolidBrush(Color.White);
        g.FillRectangle(plug, cx - pw / 2, py, pw, ph);
        if (s >= 32)
        {
            using var dark = new SolidBrush(Color.FromArgb(8, 52, 104));
            g.FillRectangle(dark, cx - pw * 0.3f, py + ph * 0.3f, pw * 0.18f, ph * 0.4f);
            g.FillRectangle(dark, cx + pw * 0.12f, py + ph * 0.3f, pw * 0.18f, ph * 0.4f);
        }
    }

    public static Bitmap Bitmap(int size)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        Draw(g, size);
        return bmp;
    }

    /// <summary>Writes a multi-size .ico (PNG-compressed entries) for the exe's file icon.</summary>
    public static void WriteIco(string path)
    {
        using var fs = File.Create(path);
        WriteIco(fs);
    }

    public static Icon MakeIcon()
    {
        var ms = new MemoryStream();
        WriteIco(ms);
        ms.Position = 0;
        return new Icon(ms, SystemInformation.SmallIconSize);
    }

    public static void WriteIco(Stream fs)
    {
        int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
        var pngs = sizes.Select(sz =>
        {
            using var b = Bitmap(sz);
            using var ms = new MemoryStream();
            b.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            return ms.ToArray();
        }).ToList();
        var w = new BinaryWriter(fs);
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
            w.Write(pngs[i].Length); w.Write(offset);
            offset += pngs[i].Length;
        }
        foreach (var p in pngs) w.Write(p);
        w.Flush();
    }
}

public sealed class AboutDialog : Form
{
    const string Website = "https://g0fqb.org";
    const string SupportPage = "https://www.paypal.com/donate?business=g0fqb%40g0fqb.org&currency_code=GBP&item_name=ShackPorts";

    public AboutDialog()
    {
        Text = "About ShackPorts";
        Icon = App.AppIcon;
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(640, 600);
        BackColor = Color.White;

        var logo = new PictureBox { Image = Logo.Bitmap(112), SizeMode = PictureBoxSizeMode.AutoSize, Location = new Point(24, 22) };
        Controls.Add(logo);

        int x = 156;
        Controls.Add(new Label { Text = "ShackPorts", Font = new Font("Segoe UI Semibold", 20f), AutoSize = true, Location = new Point(x, 20) });
        var ver = Application.ProductVersion.Split('+')[0];
        Controls.Add(new Label { Text = $"Version {ver}  ·  what is plugged in where, for the radio shack", ForeColor = Color.DimGray, AutoSize = true, Location = new Point(x + 3, 62) });
        Controls.Add(new Label { Text = "Pete Watts, G0FQB", Font = new Font("Segoe UI Semibold", 11f), AutoSize = true, Location = new Point(x + 2, 92) });
        var web = new LinkLabel { Text = "g0fqb.org", AutoSize = true, Location = new Point(x + 3, 116), Font = new Font("Segoe UI", 10f) };
        web.LinkClicked += (_, _) => Open(Website);
        Controls.Add(web);
        var claude = new LinkLabel { Text = "Built with Claude by Anthropic", AutoSize = true, Location = new Point(x + 3, 140) };
        claude.LinkClicked += (_, _) => Open("https://claude.ai");
        Controls.Add(claude);

        var help = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.FromArgb(248, 248, 248),
            Location = new Point(24, 180), Size = new Size(592, 340), Font = new Font("Segoe UI", 9f), BorderStyle = BorderStyle.FixedSingle,
            Text = string.Join("\r\n", new[]
            {
                "QUICK HELP",
                "",
                "Devices tab – everything Windows knows about, grouped by radio. A green dot means connected now.",
                "  • Double-click a row (or Name / notes…) to say which radio or cable it is and what it is for.",
                "  • The \u201CPort / audio device\u201D column is the name to pick in JTDX, Log4OM, WSJT-X and so on.",
                "  • Grey rows are devices Windows remembers but which are not plugged in. \u201CRemove old entry\u201D frees their COM numbers.",
                "",
                "Popups – when something is plugged in or a radio gets power, a note appears bottom-right without",
                "  taking focus from your other programs. Amber means a driver problem or a lost COM port.",
                "  • Too many popups from one device (a TV, say)? Right-click it in the Devices tab and tick",
                "    \u201CDon't tell me about this device\u201D. Untick it to bring them back.",
                "  • Many handheld programming cables have the USB chip in the cable, so Windows sees the cable being",
                "    plugged in but not the radio being switched on or off.",
                "",
                "Fix it… – plain-English advice for a device with a problem, restart / enable buttons, and the list of",
                "  drivers already on this PC that fit it. Pick one and click \u201CUse selected driver\u201D.",
                "  Prolific PL2303 cables: install the legacy driver once with PL2303 Legacy Updater; after that ShackPorts",
                "  can put it back in one click whenever Windows Update replaces it.",
                "",
                "Virtual COM ports (com0com) – pairs of virtual COM ports that share a radio between programs. Create, renumber",
                "  or remove pairs here instead of with com0com's own tools.",
                "",
                "Virtual audio cables (VB-Audio) are shown under their own heading. A program SENDS",
                "  audio to \u201CCABLE Input\u201D and another program RECEIVES it from \u201CCABLE Output\u201D.",
                "",
                "Program messages (UDP / TCP) – the numbered network ports JTDX, WSJT-X, JS8Call, GridTracker 2 and",
                "  Log4OM 2 use to pass messages to each other: who sends, who listens, and which are open right now.",
                "  Amber if two programs are set to listen on one port, or nothing is listening.",
                "",
                "Audio – who is using what: every audio device with the programs sending to it or recording from it,",
                "  and a live level bar (it listens to your radios only while that tab is open). Warns if a radio is the Windows default output (system sounds would be transmitted).",
                "  The audio is shared, so JTDX, WSJT-X and so on keep working. If a program that needs the sound device",
                "  all to itself cannot open it, switch to another tab.",
                "",
                "Plug / unplug history – a log of every connect, disconnect and lost COM port.",
                "",
                "Tray icon (by the clock) – right-click for settings: popups for known devices, popups on unplug,",
                "  start with Windows, and whether to tell you about new versions.",
                "",
                "New versions \u2013 ShackPorts asks GitHub for the newest version number every few hours and tells you if yours is older.",
                "  A blue \u201CUpdate to\u2026\u201D button then stays at the top of the window.",
                "  Nothing about you or your devices is sent, and nothing is downloaded until you choose to.",
                "  To update: Exit from the tray icon, then replace the old ShackPorts.exe. Your names are kept.",
                "",
                "CREDITS",
                "  Virtual COM ports: com0com by Vyacheslav Frolov (com0com.sourceforge.net).",
                "  Prolific legacy driver tool: PL2303 Legacy Updater by John Stevenson (github.com/johnstevenson/pl2303-legacy).",
                "  ShackPorts is not connected with or endorsed by any of these projects or by the radio and chip makers named.",
                $"  Your list and notes are kept in {Store.Folder}\\devices.json"
            })
        };
        Controls.Add(help);

        var support = new Button { Text = "\u2665 Support ShackPorts", AutoSize = true, ForeColor = Color.FromArgb(196, 110, 0), Location = new Point(24, 540) };
        support.Click += (_, _) => OpenSupport();
        Controls.Add(support);

        var ok = new Button { Text = "Close", Width = 90, Location = new Point(526, 540), DialogResult = DialogResult.OK };
        Controls.Add(ok);
        AcceptButton = CancelButton = ok;
    }

    public static void OpenSupport() => Open(SupportPage);

    static void Open(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}
