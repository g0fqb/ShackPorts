using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ShackPorts;

/// <summary>Hidden top-level window that receives WM_DEVICECHANGE.</summary>
sealed class DeviceWatcher : NativeWindow, IDisposable
{
    const int WM_DEVICECHANGE = 0x0219;
    const int DBT_DEVICEARRIVAL = 0x8000, DBT_DEVICEREMOVECOMPLETE = 0x8004, DBT_DEVNODES_CHANGED = 0x0007;

    [StructLayout(LayoutKind.Sequential)]
    struct DEV_BROADCAST_DEVICEINTERFACE
    {
        public int dbcc_size, dbcc_devicetype, dbcc_reserved;
        public Guid dbcc_classguid;
        public short dbcc_name;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr RegisterDeviceNotification(IntPtr hRecipient, ref DEV_BROADCAST_DEVICEINTERFACE filter, int flags);
    [DllImport("user32.dll")]
    static extern bool UnregisterDeviceNotification(IntPtr handle);

    readonly IntPtr notify;
    public event Action? Changed;

    public DeviceWatcher()
    {
        CreateHandle(new CreateParams { Caption = "ShackPortsWatcher" });
        var f = new DEV_BROADCAST_DEVICEINTERFACE { dbcc_devicetype = 5 }; // DBT_DEVTYP_DEVICEINTERFACE
        f.dbcc_size = Marshal.SizeOf(f);
        notify = RegisterDeviceNotification(Handle, ref f, 4); // DEVICE_NOTIFY_ALL_INTERFACE_CLASSES
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_DEVICECHANGE)
        {
            int w = (int)m.WParam;
            if (w is DBT_DEVICEARRIVAL or DBT_DEVICEREMOVECOMPLETE or DBT_DEVNODES_CHANGED) Changed?.Invoke();
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (notify != IntPtr.Zero) UnregisterDeviceNotification(notify);
        DestroyHandle();
    }
}

public sealed class App : ApplicationContext
{
    public readonly Store Store = new();
    readonly NotifyIcon tray;
    readonly DeviceWatcher watcher;
    readonly System.Windows.Forms.Timer debounce = new() { Interval = 1500 };
    Dictionary<string, DevInfo> present = new();
    MainForm? main;
    Popup? arrivalPopup, removalPopup;
    public static Icon AppIcon { get; } = Logo.MakeIcon();

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public App(bool startHidden)
    {
        Store.Load();
        FullScan();

        if (!Store.Data.Settings.FirstRunDone)
        {
            Store.Data.Settings.FirstRunDone = true;
            SetAutostart(true);
            Store.Save();
            startHidden = false;
        }

        tray = new NotifyIcon { Icon = AppIcon, Text = "ShackPorts – USB / COM / audio watcher", Visible = true };
        tray.DoubleClick += (_, _) => ShowMain();
        tray.ContextMenuStrip = BuildMenu();

        watcher = new DeviceWatcher();
        watcher.Changed += () => { debounce.Stop(); debounce.Start(); };
        debounce.Tick += (_, _) => { debounce.Stop(); OnDevicesChanged(); };

        if (!startHidden) ShowMain();

        // newer version? shortly after starting (the network may not be up yet at logon), then every few hours, and
        // whenever the window is opened or clicked on (see CheckForUpdateIfDue)
        tray.BalloonTipClicked += (_, _) => { if (Newer != null) Updates.OpenDownloadPage(); };
        if (!Store.ReadOnly)
        {
            updateTimer.Tick += async (_, _) =>
            {
                updateTimer.Interval = 4 * 60 * 60 * 1000;
                if (Store.Data.Settings.CheckUpdates) await CheckForUpdate();
            };
            updateTimer.Start();
        }

        // A COM port that was switched to another driver while ShackPorts wasn't running
        if (lostCom.Count > 0)
        {
            var items = lostCom.Select(x => new PopupItem(x.r, x.d, false, null)).ToList();
            var t = new System.Windows.Forms.Timer { Interval = 2000 };
            t.Tick += (_, _) => { t.Stop(); t.Dispose(); ShowLostCom(items); };
            t.Start();
        }
    }

    // ---------- newer version ----------

    readonly System.Windows.Forms.Timer updateTimer = new() { Interval = 30_000 };

    DateTime lastCheck = DateTime.MinValue;

    /// <summary>Called when the window comes to the front, so someone looking at it isn't left with an old answer.
    /// At most once an hour.</summary>
    public async void CheckForUpdateIfDue()
    {
        if (Store.ReadOnly || !Store.Data.Settings.CheckUpdates || DateTime.UtcNow - lastCheck < TimeSpan.FromHours(1)) return;
        await CheckForUpdate();
    }

    /// <summary>A published version newer than this one, once found.</summary>
    public Version? Newer { get; private set; }

    /// <summary>Returns the newest published version, or null if it could not be found out.</summary>
    public async Task<Version?> CheckForUpdate()
    {
        lastCheck = DateTime.UtcNow;
        var latest = await Updates.Latest();
        if (latest == null) return null;
        Newer = latest > Updates.Current ? latest : null;
        main?.ShowUpdateBar();
        if (Newer != null && Store.Data.Settings.ToldVersion != Newer.ToString())
        {
            Store.Data.Settings.ToldVersion = Newer.ToString();
            Store.Save();
            tray.ShowBalloonTip(10_000, "ShackPorts update available", $"Version {Newer} is available (you have {Updates.Current}). Click here for the download page.", ToolTipIcon.Info);
        }
        return latest;
    }

    async void CheckNow()
    {
        var latest = await CheckForUpdate();
        if (latest == null)
            MessageBox.Show("Could not reach GitHub to check. Try again later.", "ShackPorts", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        else if (Newer == null)
            MessageBox.Show($"You have the newest version ({Updates.Current}).", "ShackPorts", MessageBoxButtons.OK, MessageBoxIcon.Information);
        else if (MessageBox.Show($"Version {Newer} is available (you have {Updates.Current}).\n\nOpen the download page?", "ShackPorts", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
            Updates.OpenDownloadPage();
    }

    ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open device list", null, (_, _) => ShowMain());
        menu.Items.Add(new ToolStripSeparator());
        var known = new ToolStripMenuItem("Pop up for known devices too") { Checked = Store.Data.Settings.PopupKnown, CheckOnClick = true };
        known.CheckedChanged += (_, _) => { Store.Data.Settings.PopupKnown = known.Checked; Store.Save(); };
        var rem = new ToolStripMenuItem("Pop up when unplugged") { Checked = Store.Data.Settings.PopupRemoval, CheckOnClick = true };
        rem.CheckedChanged += (_, _) => { Store.Data.Settings.PopupRemoval = rem.Checked; Store.Save(); };
        var auto = new ToolStripMenuItem("Start with Windows") { Checked = IsAutostart(), CheckOnClick = true };
        auto.CheckedChanged += (_, _) => SetAutostart(auto.Checked);
        var upd = new ToolStripMenuItem("Tell me about new versions") { Checked = Store.Data.Settings.CheckUpdates, CheckOnClick = true };
        upd.CheckedChanged += (_, _) => { Store.Data.Settings.CheckUpdates = upd.Checked; Store.Save(); };
        menu.Items.AddRange(new ToolStripItem[] { known, rem, auto, upd });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("What's connected now", null, (_, _) => TestPopup());
        menu.Items.Add("Device Manager", null, (_, _) => DriverActions.OpenDeviceManager());
        menu.Items.Add("Sound control panel", null, (_, _) => DriverActions.OpenSoundPanel());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Check for a new version now", null, (_, _) => CheckNow());
        menu.Items.Add("Help && about ShackPorts", null, (_, _) => ShowAbout());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        return menu;
    }

    // ---------- scanning ----------

    /// <summary>Startup: everything Windows knows, present or remembered, so old COM numbers are listed too.</summary>
    void FullScan()
    {
        var sc = new DeviceScanner();
        var presentIds = new HashSet<string>(DeviceScanner.ListIds(true));
        var all = new List<DevInfo>();
        foreach (var id in DeviceScanner.ListIds(false))
        {
            var d = sc.Get(id);
            if (d != null && DeviceScanner.IsRigDevice(d)) all.Add(d);
        }
        foreach (var r in Store.Data.Devices.Values) r.Present = false;
        lostCom.Clear();
        var boxes = RigBoxes(all);
        foreach (var d in all)
        {
            var r = Upsert(d, boxes, out _);
            if (d.LastArrival is { } a && (r.LastConnected == null || a > r.LastConnected)) r.LastConnected = a;
            if (d.LastRemoval is { } rm && (r.LastDisconnected == null || rm > r.LastDisconnected)) r.LastDisconnected = rm;
        }
        present = all.Where(d => d.Present && presentIds.Contains(d.InstanceId)).ToDictionary(d => d.InstanceId);
        Store.Save();
    }

    Dictionary<string, DevInfo> ScanPresent(out List<DevInfo> list)
    {
        var sc = new DeviceScanner();
        list = new();
        foreach (var id in DeviceScanner.ListIds(true))
        {
            var d = sc.Get(id);
            if (d != null && d.Present && DeviceScanner.IsRigDevice(d)) list.Add(d);
        }
        return list.ToDictionary(d => d.InstanceId);
    }

    /// <summary>Radios that put model+serial in the USB serial number (Icom: IC-7610_12345678_A)
    /// name everything on their internal hub: both COM ports and the audio codec.</summary>
    static Dictionary<string, string> RigBoxes(IEnumerable<DevInfo> devs)
    {
        var found = new Dictionary<string, (string model, string serial)>();
        foreach (var d in devs)
        {
            if (d.Hub == "" || d.Serial == "") continue;
            var m = DeviceScanner.RigSerialRx.Match(d.Serial);
            if (m.Success) found[d.Hub] = (m.Groups[1].Value.ToUpperInvariant(), m.Groups[2].Value);
        }
        // two radios of the same model: tell them apart by the end of the serial number ("IC-7300 #4321")
        var models = found.Values.GroupBy(v => v.model).ToDictionary(g => g.Key, g => g.Select(v => v.serial).Distinct().Count());
        return found.ToDictionary(kv => kv.Key, kv => models[kv.Value.model] > 1
            ? $"{kv.Value.model} #{kv.Value.serial[^Math.Min(4, kv.Value.serial.Length)..]}" : kv.Value.model);
    }

    static string AutoRole(DevInfo d)
    {
        if (d.Kind == "COM port" && d.Serial != "")
        {
            var m = DeviceScanner.RigSerialRx.Match(d.Serial);
            if (m.Success)
                return m.Groups[3].Value.ToUpperInvariant() switch
                {
                    "A" => "CAT / CI-V (USB A)",
                    "B" => "USB B (CW/RTTY keying)",
                    var x => $"COM port {x}"
                };
        }
        if (d.IsAudioInput) return "RX audio (Windows input)";
        if (d.IsAudioOutput) return "TX audio (Windows output)";
        return d.Kind;
    }

    readonly List<(DeviceRecord r, DevInfo d)> lostCom = new();

    DeviceRecord Upsert(DevInfo d, Dictionary<string, string> boxes, out bool isNew)
    {
        isNew = false;
        if (!Store.Data.Devices.TryGetValue(d.InstanceId, out var r))
        {
            r = new DeviceRecord { InstanceId = d.InstanceId, FirstSeen = d.FirstInstall ?? DateTime.Now };
            Store.Data.Devices[d.InstanceId] = r;
            isNew = true;
        }
        r.LastName = d.Name;
        if (d.Com != "") r.LastCom = d.Com;
        bool wasCom = r.Kind == "COM port";
        r.Kind = d.Kind;
        if (d.Kind == "COM port" && d.DriverProvider != "")
        {
            r.ComDriver = d.DriverProvider; r.ComDriverVersion = d.DriverVersion; r.ComDriverInf = d.DriverInf;
        }
        if (wasCom && d.Present && r.LostCom) lostCom.Add((r, d));
        r.Class = d.Class;
        r.VidPid = d.VidPid;
        r.Serial = d.Serial;
        if (d.Hub != "") r.Hub = d.Hub;
        if (d.DriverProvider != "" || d.Present) { r.Driver = d.DriverProvider; r.DriverVersion = d.DriverVersion; }
        r.Problem = d.Problem;
        r.Present = d.Present;
        if (d.PairCom != "" && d.Com != "") r.LastName = $"com0com virtual COM pair {d.Com} \u2194 {d.PairCom}";
        if (!r.UserLabelled && r.Kind.StartsWith("Audio") && d.Name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase))
        {
            r.Box = "Virtual audio cables (VB-Audio)";
            var end = d.Name.Split('(')[0].Trim();
            r.Role = d.IsAudioOutput ? $"{end}: programs SEND audio into the cable here"
                                     : $"{end}: programs RECEIVE the cable's audio here";
        }
        if (!r.UserLabelled && d.Hub != "" && boxes.TryGetValue(d.Hub, out var box))
        {
            r.Box = box;
            r.Role = AutoRole(d);
        }
        // the I/Q port sits on its own USB 3 connection, so it is matched to its radio by serial number
        // (I/Q device serial 13002094 = COM port serial IC-7610_13002094_A)
        if (!r.UserLabelled && d.Kind == "I/Q output")
        {
            r.Role = "I/Q output (USB 3 \u2013 not a COM port)";
            if (d.Serial != "")
            {
                var radio = Store.Data.Devices.Values.FirstOrDefault(o => o.Box != "" && o.Serial.Contains("_" + d.Serial + "_", StringComparison.OrdinalIgnoreCase));
                if (radio != null) r.Box = radio.Box;
            }
        }
        return r;
    }

    void OnDevicesChanged()
    {
        var now = DateTime.Now;
        var nowSet = ScanPresent(out var list);
        var added = nowSet.Keys.Except(present.Keys).Select(k => nowSet[k]).ToList();
        var removed = present.Keys.Except(nowSet.Keys).Select(k => present[k]).ToList();

        var boxes = RigBoxes(list);
        lostCom.Clear();
        var addedItems = new List<PopupItem>();
        foreach (var d in list)
        {
            var r = Upsert(d, boxes, out bool isNew);
            if (!added.Contains(d)) continue;
            r.LastConnected = now;
            if (r.Muted) continue;
            Store.Data.Events.Add(new EventRecord { Time = now, Action = "Connected", InstanceId = d.InstanceId, Description = r.Display, Address = r.Address });
            addedItems.Add(new PopupItem(r, d, isNew, isNew && !r.UserLabelled && r.Box == "" ? FindMovedTwin(r) : null));
        }
        var removedItems = new List<PopupItem>();
        foreach (var d in removed)
        {
            if (!Store.Data.Devices.TryGetValue(d.InstanceId, out var r)) continue;
            r.Present = false;
            r.LastDisconnected = now;
            if (r.Muted) continue;
            Store.Data.Events.Add(new EventRecord { Time = now, Action = "Disconnected", InstanceId = d.InstanceId, Description = r.Display, Address = r.Address });
            removedItems.Add(new PopupItem(r, d, false, null));
        }
        present = nowSet;
        var lost = lostCom.Select(x => new PopupItem(x.r, x.d, false, null)).ToList();
        foreach (var x in lostCom)
            Store.Data.Events.Add(new EventRecord { Time = now, Action = "Lost COM port", InstanceId = x.r.InstanceId, Description = x.r.Display, Address = x.r.LastCom });
        if (added.Count + removed.Count + lost.Count == 0) return;
        Store.Save();
        main?.RefreshAll();
        if (lost.Count > 0) ShowLostCom(lost);

        if (removedItems.Count > 0 && Store.Data.Settings.PopupRemoval) ShowPopup(removedItems, arrival: false);
        if (addedItems.Count > 0)
        {
            addedItems.RemoveAll(i => lost.Any(l => l.Record == i.Record));
            if (addedItems.Count == 0) return;
            bool interesting = addedItems.Any(i => i.IsNew || i.Record.Problem != 0 || !i.Record.UserLabelled && i.Record.Box == "");
            if (interesting || Store.Data.Settings.PopupKnown) ShowPopup(addedItems, arrival: true);
        }
    }

    /// <summary>A cable without a serial number gets a new identity in each USB socket.
    /// If a labelled device with the same VID:PID is absent, it is probably the same one.</summary>
    DeviceRecord? FindMovedTwin(DeviceRecord r)
    {
        if (r.VidPid == "") return null;
        return Store.Data.Devices.Values
            .Where(o => o != r && !o.Present && o.VidPid == r.VidPid && o.Kind == r.Kind && (o.Box != "" || o.UserLabelled))
            .OrderByDescending(o => o.LastConnected ?? DateTime.MinValue)
            .FirstOrDefault();
    }

    internal Popup? ArrivalPopup => arrivalPopup;

    internal void ShowPopup(List<PopupItem> items, bool arrival)
    {
        if (arrival)
        {
            if (removalPopup is { IsDisposed: false } && removalPopup.Age < TimeSpan.FromSeconds(30)) removalPopup.Close();
            if (arrivalPopup is { IsDisposed: false } && (arrivalPopup.Naming || arrivalPopup.Age < TimeSpan.FromSeconds(10)))
            {
                arrivalPopup.AddItems(items);
                return;
            }
            arrivalPopup?.Close();
            arrivalPopup = new Popup(this, true);
            arrivalPopup.AddItems(items);
            arrivalPopup.ShowPopup();
        }
        else
        {
            if (removalPopup is { IsDisposed: false } && removalPopup.Age < TimeSpan.FromSeconds(10))
            {
                removalPopup.AddItems(items);
                return;
            }
            removalPopup?.Close();
            removalPopup = new Popup(this, false);
            removalPopup.AddItems(items);
            removalPopup.ShowPopup();
        }
    }

    Popup? lostPopup;
    void ShowLostCom(List<PopupItem> items)
    {
        lostPopup?.Close();
        lostPopup = new Popup(this, true, "COM port lost");
        lostPopup.AddItems(items);
        lostPopup.ShowPopup();
    }

    public void TestPopup()
    {
        var nowSet = ScanPresent(out var list);
        var items = list
            .Select(d => Store.Data.Devices.TryGetValue(d.InstanceId, out var r) ? new PopupItem(r, d, false, null) : null)
            .Where(i => i != null && i.Record.Kind != "Virtual COM" && (i.Record.Box != "" || i.Record.Kind == "COM port" || i.Record.Problem != 0))
            .Cast<PopupItem>().ToList();
        if (items.Count == 0) { MessageBox.Show("No labelled devices or COM ports are connected.", "ShackPorts"); return; }
        arrivalPopup?.Close();
        arrivalPopup = new Popup(this, true, "Connected now");
        arrivalPopup.AddItems(items);
        arrivalPopup.ShowPopup();
    }

    // ---------- actions used by the windows ----------

    /// <summary>With no owner given, Windows Forms uses whichever of our windows is active. That can be a pop-up,
    /// and when the pop-up's time runs out it would take the opened window (and any typing in it) with it.</summary>
    IWin32Window OwnerOr(IWin32Window? owner) => owner ?? watcher;

    public DevInfo? Live(string id) => new DeviceScanner().Get(id);

    public void ShowAbout(IWin32Window? owner = null)
    {
        using var a = new AboutDialog();
        a.ShowDialog(OwnerOr(owner));
    }

    public void ShowMain()
    {
        if (main == null || main.IsDisposed) main = new MainForm(this);
        main.RefreshAll();
        main.Show();
        if (main.WindowState == FormWindowState.Minimized) main.WindowState = FormWindowState.Normal;
        main.Activate();
    }

    public IEnumerable<string> BoxNames() =>
        Store.Data.Devices.Values.Select(r => r.Box).Where(b => b != "").Distinct().OrderBy(b => b);

    /// <summary>Devices on the same hub, or in the same burst of arrivals, that could be the same physical box.</summary>
    public List<DeviceRecord> Related(DeviceRecord r, IEnumerable<string>? burst = null)
    {
        var ids = new HashSet<string>(burst ?? Enumerable.Empty<string>());
        return Store.Data.Devices.Values
            .Where(o => o != r && (ids.Contains(o.InstanceId) || r.Hub != "" && o.Hub == r.Hub && !o.Hub.Contains("ROOT_HUB")))
            .OrderBy(o => o.Kind).ThenBy(o => o.LastName).ToList();
    }

    public bool EditLabel(string id, IWin32Window? owner, IEnumerable<string>? burst = null)
    {
        if (!Store.Data.Devices.TryGetValue(id, out var r)) return false;
        using var dlg = new LabelDialog(r, BoxNames(), Related(r, burst));
        if (dlg.ShowDialog(OwnerOr(owner)) != DialogResult.OK) return false;
        Store.Save();
        main?.RefreshAll();
        return true;
    }

    public void CopyLabel(DeviceRecord from, DeviceRecord to)
    {
        to.Box = from.Box;
        to.Role = from.Role;
        to.Notes = from.Notes;
        to.UserLabelled = true;
        Store.Save();
        main?.RefreshAll();
    }

    public void OpenFix(string id, IWin32Window? owner = null)
    {
        if (!Store.Data.Devices.ContainsKey(id)) return;
        var f = new FixDialog(this, id);
        f.FormClosed += (_, _) => f.Dispose();
        f.Show(OwnerOr(owner));
        f.Activate();
    }

    /// <summary>For a device in error: an older driver already on this PC that is known to fix it (e.g. legacy Prolific).</summary>
    public DriverChoice? QuickFix(DeviceRecord r, DevInfo d)
    {
        if (r.LostCom) return ComDriverChoice(r, DriverStore.Compatible(d.InstanceId, d.DriverInf, d.DriverVersion));
        if (d.Problem == 0) return null;
        var advice = KnownFixes.For(r);
        if (advice?.Recommended == null) return null;
        return DriverStore.Compatible(d.InstanceId, d.DriverInf, d.DriverVersion).FirstOrDefault(c => !c.InUse && advice.Recommended(c));
    }

    /// <summary>The driver to put back on a device that lost its COM port.</summary>
    public static DriverChoice? ComDriverChoice(DeviceRecord r, List<DriverChoice> choices) =>
        choices.FirstOrDefault(c => !c.InUse && c.InfName.Equals(r.ComDriverInf, StringComparison.OrdinalIgnoreCase) && c.Version == r.ComDriverVersion)
        ?? choices.FirstOrDefault(c => !c.InUse && c.Provider.Equals(r.ComDriver, StringComparison.OrdinalIgnoreCase))
        ?? choices.FirstOrDefault(c => !c.InUse && !c.Provider.Equals("libwdi", StringComparison.OrdinalIgnoreCase));

    public void ForgetRecord(string id)
    {
        Store.Data.Devices.Remove(id);
        Store.Save();
        main?.RefreshAll();
    }

    public void Rescan()
    {
        FullScan();
        main?.RefreshAll();
    }

    // ---------- autostart ----------

    static bool IsAutostart()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue("ShackPorts") is string;
    }

    static void SetAutostart(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue("ShackPorts", $"\"{Application.ExecutablePath}\" --tray");
        else k.DeleteValue("ShackPorts", false);
    }

    protected override void ExitThreadCore()
    {
        tray.Visible = false;
        tray.Dispose();
        watcher.Dispose();
        updateTimer.Dispose();
        try { Store.Save(); } catch { }
        base.ExitThreadCore();
    }

    static Icon MakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var bg = new SolidBrush(Color.FromArgb(0, 102, 170));
            using var path = new GraphicsPath();
            path.AddArc(1, 1, 10, 10, 180, 90); path.AddArc(21, 1, 10, 10, 270, 90);
            path.AddArc(21, 21, 10, 10, 0, 90); path.AddArc(1, 21, 10, 10, 90, 90);
            path.CloseFigure();
            g.FillPath(bg, path);
            // USB-ish trident
            using var pen = new Pen(Color.White, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, 16, 6, 16, 26);
            g.DrawLine(pen, 16, 19, 9, 13); g.DrawLine(pen, 9, 13, 9, 10);
            g.DrawLine(pen, 16, 16, 23, 11); g.DrawLine(pen, 23, 11, 23, 9);
            g.FillEllipse(Brushes.White, 13, 23, 6, 6);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}

public sealed record PopupItem(DeviceRecord Record, DevInfo Info, bool IsNew, DeviceRecord? Twin);
