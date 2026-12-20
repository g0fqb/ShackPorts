using System.ComponentModel;
using System.Diagnostics;

namespace ShackPorts;

public sealed class FixDialog : Form
{
    readonly App app;
    readonly string id;
    readonly ListView drivers;
    readonly Label statusLbl, adviceLbl;
    readonly Button useBtn, enableBtn, restartBtn;
    List<DriverChoice> choices = new();
    DriverChoice? recommended;

    public FixDialog(App app, string instanceId)
    {
        this.app = app;
        id = instanceId;
        var r = app.Store.Data.Devices[instanceId];
        Text = $"Fix it – {r.Display}";
        Icon = App.AppIcon;
        Font = new Font("Segoe UI", 9f);
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(900, 700);
        MinimumSize = new Size(700, 500);

        var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(12, 10, 12, 4) };
        top.Controls.Add(new Label { Text = r.Display, AutoSize = true, Font = new Font("Segoe UI Semibold", 12f) });
        top.Controls.Add(new Label { Text = $"{r.LastName}{(r.VidPid != "" ? "   ·   USB " + r.VidPid : "")}", AutoSize = true, ForeColor = Color.DimGray });
        statusLbl = new Label { AutoSize = true, MaximumSize = new Size(850, 0), Margin = new Padding(3, 8, 3, 0), Font = new Font("Segoe UI Semibold", 9.5f) };
        top.Controls.Add(statusLbl);
        adviceLbl = new Label { AutoSize = true, MaximumSize = new Size(850, 0), Margin = new Padding(3, 6, 3, 0) };
        top.Controls.Add(adviceLbl);

        var linkPanel = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        var advice = KnownFixes.For(r);
        if (advice != null)
            foreach (var l in advice.Links)
            {
                var ll = new LinkLabel { Text = l.Text, AutoSize = true, Margin = new Padding(3, 0, 18, 0) };
                ll.LinkClicked += (_, _) => Process.Start(new ProcessStartInfo(l.Url) { UseShellExecute = true });
                linkPanel.Controls.Add(ll);
            }
        top.Controls.Add(linkPanel);

        var actions = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 10, 0, 4) };
        restartBtn = Btn("Restart device", "Stops and starts the device again (like unplugging it)", () => Elevated($"pnputil /restart-device {Q(id)}"));
        actions.Controls.Add(restartBtn);
        enableBtn = Btn("Enable device", "Turn a disabled device back on", () => Elevated($"pnputil /enable-device {Q(id)}"));
        actions.Controls.Add(enableBtn);
        actions.Controls.Add(Btn("Scan for hardware changes", "Ask Windows to look for devices and drivers again", () => Elevated("pnputil /scan-devices")));
        actions.Controls.Add(Btn("Install from .inf…", "Install a driver you downloaded and unzipped", () => { DriverActions.InstallInf(this); }));
        actions.Controls.Add(Btn("Device Manager properties", "Update / Roll back / Uninstall, COM number", () => DriverActions.OpenProperties(id, this)));
        top.Controls.Add(actions);

        var listHead = new Label
        {
            Dock = DockStyle.Top, Height = 28, Padding = new Padding(12, 6, 12, 0),
            Text = "Drivers already on this PC that fit this device (the newest is not always the one that works):"
        };

        drivers = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, ShowItemToolTips = true };
        drivers.Columns.Add("", 70);
        drivers.Columns.Add("Version", 95);
        drivers.Columns.Add("Date", 90);
        drivers.Columns.Add("From", 160);
        drivers.Columns.Add("Driver name", 300);
        drivers.Columns.Add("File", 120);
        drivers.SelectedIndexChanged += (_, _) => UpdateUseBtn();
        drivers.DoubleClick += (_, _) => UseSelected();

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        var close = new Button { Text = "Close", Width = 90 };
        close.Click += (_, _) => Close();   // modeless window: DialogResult does not close it
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        useBtn = new Button { Text = "Use selected driver", Width = 170, Enabled = false };
        useBtn.Click += (_, _) => UseSelected();
        var refresh = new Button { Text = "Refresh", Width = 90 };
        refresh.Click += (_, _) => Reload();
        bottom.Controls.Add(close); bottom.Controls.Add(useBtn); bottom.Controls.Add(refresh);

        var listPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 12, 0) };
        listPanel.Controls.Add(drivers);
        Controls.Add(listPanel);
        Controls.Add(listHead);
        Controls.Add(top);
        Controls.Add(bottom);

        Reload();
    }

    static Button Btn(string text, string tip, Action act)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(3, 0, 6, 0), Padding = new Padding(6, 2, 6, 2) };
        new ToolTip().SetToolTip(b, tip);
        b.Click += (_, _) => act();
        return b;
    }

    static string Q(string s) => "'" + s.Replace("'", "''") + "'";

    void Elevated(string command)
    {
        DriverActions.RunElevated(command, this, () => { app.Rescan(); Reload(); });
    }

    void Reload()
    {
        var r = app.Store.Data.Devices[id];
        var live = app.Live(id);
        uint problem = live?.Present == true ? live.Problem : r.Problem;
        bool present = live?.Present == true;

        statusLbl.Text = r.LostCom && present ? $"\u26A0 This was {r.LastCom}, but it is now on a {r.Driver} driver{(r.Driver.Equals("libwdi", StringComparison.OrdinalIgnoreCase) ? " (a generic USB driver)" : "")}, so {r.LastCom} has gone. To get {r.LastCom} back, use the {r.ComDriver} {r.ComDriverVersion} driver marked below."
                       : !present ? "Not connected now – plug it in to change its driver."
                       : problem == 0 ? $"Working.  Driver: {live!.DriverProvider} {live.DriverVersion}"
                       : $"\u26A0 {DeviceScanner.ProblemText(problem)}.  {KnownFixes.ForCode(problem)}";
        statusLbl.ForeColor = r.LostCom && present ? Color.FromArgb(196, 110, 0) : !present ? Color.DimGray : problem == 0 ? Color.FromArgb(16, 124, 16) : Color.FromArgb(196, 110, 0);
        enableBtn.Visible = problem == 22;

        var advice = KnownFixes.For(r);
        adviceLbl.Text = advice != null ? $"{advice.Title}: {advice.Explanation}" : "";

        Cursor = Cursors.WaitCursor;
        choices = DriverStore.Compatible(id, live?.DriverInf ?? "", live?.DriverVersion ?? "");
        Cursor = Cursors.Default;
        recommended = r.LostCom ? App.ComDriverChoice(r, choices)
                    : advice?.Recommended is { } pick && problem != 0 ? choices.FirstOrDefault(pick) : null;

        drivers.BeginUpdate();
        drivers.Items.Clear();
        foreach (var d in choices)
        {
            bool noCom = d.Provider.Equals("libwdi", StringComparison.OrdinalIgnoreCase) && (r.Kind == "COM port");
            string tag = d.InUse ? "in use" : d == recommended ? "TRY THIS" : noCom ? "no COM port!" : "";
            var it = new ListViewItem(new[] { tag, d.Version, d.Date == DateTime.MinValue ? "" : d.Date.ToString("yyyy-MM-dd"), d.Provider, d.Description, d.InfName }) { Tag = d };
            if (d.InUse) it.Font = new Font(drivers.Font, FontStyle.Bold);
            if (d == recommended) { it.BackColor = Color.FromArgb(220, 245, 220); it.Selected = true; }
            if (noCom) { it.ForeColor = Color.Gray; it.ToolTipText = "A generic USB driver (libwdi / WinUSB): gives raw USB access for special programs, but removes the COM port."; }
            drivers.Items.Add(it);
        }
        if (choices.Count == 0)
            drivers.Items.Add(new ListViewItem(new[] { "", "", "", "", present ? "Windows has no fitting driver on this PC – use a link above, then Install from .inf." : "Plug the device in to see its drivers.", "" }));
        foreach (ColumnHeader col in drivers.Columns)
        {
            drivers.AutoResizeColumn(col.Index, ColumnHeaderAutoResizeStyle.ColumnContent);
            int content = col.Width;
            drivers.AutoResizeColumn(col.Index, ColumnHeaderAutoResizeStyle.HeaderSize);
            col.Width = Math.Max(content, col.Width) + 12;
        }
        drivers.EndUpdate();
        restartBtn.Enabled = present;
        UpdateUseBtn();
    }

    void UpdateUseBtn()
    {
        var sel = drivers.SelectedItems.Count > 0 ? drivers.SelectedItems[0].Tag as DriverChoice : null;
        useBtn.Enabled = sel != null && !sel.InUse && app.Live(id)?.Present == true;
    }

    void UseSelected()
    {
        if (drivers.SelectedItems.Count == 0 || drivers.SelectedItems[0].Tag is not DriverChoice d || d.InUse) return;
        if (MessageBox.Show(this, $"Put driver {d.Version} ({d.Provider}, {d.Date:yyyy-MM-dd}) on this device?\n\nClose any program using it first. Windows will ask for administrator permission.",
                "Use this driver", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        try
        {
            var p = Process.Start(new ProcessStartInfo(Application.ExecutablePath,
                $"--install-driver \"{id}\" \"{d.InfPath}\" \"{d.Version}\"") { UseShellExecute = true, Verb = "runas" });
            if (p == null) return;
            p.EnableRaisingEvents = true;
            p.Exited += (_, _) => { try { BeginInvoke(() => { app.Rescan(); Reload(); }); } catch { } };
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            MessageBox.Show(this, "Administrator permission was declined, so nothing was changed.", "ShackPorts");
        }
    }
}
