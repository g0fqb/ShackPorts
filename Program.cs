namespace ShackPorts;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // Elevated helper: ShackPorts.exe --install-driver <instanceId> <infPath> <version>
        if (args.Length == 4 && args[0] == "--install-driver")
        {
            ApplicationConfiguration.Initialize();
            var (ok, msg) = DriverStore.Install(args[1], args[2], args[3]);
            MessageBox.Show(msg, "ShackPorts", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            Environment.Exit(ok ? 0 : 1);
        }

        // Diagnostic: ShackPorts.exe --list-drivers <outFile> <instanceId>...
        if (args.Length >= 3 && args[0] == "--list-drivers")
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"SP_DRVINFO_DATA_V2 size = {System.Runtime.InteropServices.Marshal.SizeOf(typeof(DriverStore).GetNestedType("SP_DRVINFO_DATA_V2", System.Reflection.BindingFlags.NonPublic)!)}");
            foreach (var devId in args.Skip(2))
            {
                var d = new DeviceScanner().Get(devId);
                sb.AppendLine($"== {devId}  present={d?.Present} inf={d?.DriverInf} ver={d?.DriverVersion} problem={d?.Problem}");
                foreach (var c in DriverStore.Compatible(devId, d?.DriverInf ?? "", d?.DriverVersion ?? ""))
                    sb.AppendLine($"   {(c.InUse ? "*" : " ")} {c.Version,-14} {c.Date:yyyy-MM-dd} {c.Provider,-30} {c.Description,-45} {c.InfPath}");
            }
            File.WriteAllText(args[1], sb.ToString());
            return;
        }

        // Diagnostic: ShackPorts.exe --preview-fix <png> <instanceId>  (renders the Fix-it window to a file)
        if (args.Length == 3 && args[0] == "--preview-fix")
        {
            ApplicationConfiguration.Initialize();
            var a = new App(true);
            var f = new FixDialog(a, args[2].ToUpperInvariant());
            f.Show();
            for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(50); }
            using var bmp = new Bitmap(f.Width, f.Height);
            f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
            bmp.Save(args[1]);
            f.Close();
            a.ExitThread();
            return;
        }

        // Diagnostic renders: --preview about|zadig|lost <png> [instanceId]
        if (args.Length >= 3 && args[0] == "--preview")
        {
            Store.ReadOnly = true;
            ApplicationConfiguration.Initialize();
            var a = new App(true);
            Form f;
            if (args[1] == "about") f = new AboutDialog();
            else if (args[1] == "wiring")
            {
                var wp = new WiringPanel(a) { HideSerials = args.Length > 3 && args[3] == "noserial" };
                wp.Rebuild();
                using var pic = wp.Render();
                pic.Save(args[2]);
                a.ExitThread();
                return;
            }
            else if (args[1] == "net")
            {
                using var np = new NetPanel(a);
                using var pic = np.Render();
                pic.Save(args[2]);
                a.ExitThread();
                return;
            }
            else if (args[1] == "main")
            {
                var m = new MainForm(a) { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, 0), ShowInTaskbar = false, Size = new Size(1700, 900) };
                m.RefreshAll();
                f = m;
            }
            else if (args[1] == "audio")
            {
                f = new Form { Size = new Size(1500, 900), StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) };
                f.Controls.Add(new AudioPanel(a));
            }
            else
            {
                // simulate: this COM port has just been switched to a Zadig driver
                var real = a.Store.Data.Devices[args[3].ToUpperInvariant()];
                var fake = System.Text.Json.JsonSerializer.Deserialize<DeviceRecord>(System.Text.Json.JsonSerializer.Serialize(real))!;
                fake.Kind = "USB (WinUSB/libusb)"; fake.Driver = "libwdi"; fake.DriverVersion = "6.1.7600.16385";
                var p = new Popup(a, true, "COM port lost");
                p.AddItems(new[] { new PopupItem(fake, a.Live(real.InstanceId)!, false, null) });
                f = p;
            }
            f.Show();
            for (int i = 0; i < 40; i++) { Application.DoEvents(); Thread.Sleep(50); }
            using var bmp = new Bitmap(f.Width, f.Height);
            f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
            bmp.Save(args[2]);
            f.Close();
            a.ExitThread();
            return;
        }

        // Diagnostic: re-apply the CURRENT defaults (changes nothing) to prove the set-default call works.
        if (args.Length == 2 && args[0] == "--audio-default-selftest")
        {
            using var snap = AudioSnapshot.Take();
            var sb = new System.Text.StringBuilder();
            foreach (var e in snap.Endpoints.Where(e => e.IsDefault || e.IsDefaultComms))
            {
                // each role is re-applied ONLY to the device that already holds it, so nothing changes
                string everyday = e.IsDefault ? (AudioDefaults.Set(e.Id, false, out var e1) ? "ok" : "FAILED " + e1) : "-";
                string calls = e.IsDefaultComms ? (AudioDefaults.Set(e.Id, true, out var e2) ? "ok" : "FAILED " + e2) : "-";
                sb.AppendLine($"{(e.IsCapture ? "input " : "output")} {e.Id}  everyday:{everyday}  calls:{calls}");
            }
            File.WriteAllText(args[1], sb.ToString());
            return;
        }

        // Diagnostic: measure each radio's RX audio (listens only, shared mode)
        if (args.Length == 2 && args[0] == "--probe-rx")
        {
            var sb = new System.Text.StringBuilder();
            using var snap = AudioSnapshot.Take();
            foreach (var e in snap.Endpoints.Where(e => e.IsCapture))
            {
                var name = new DeviceScanner().Get(e.InstanceId)?.Name ?? e.Id;
                if (!name.Contains("CODEC")) continue;
                var r = AudioProbe.Measure(e.Id, 2000);
                sb.AppendLine($"{name,-36} ok={r.Ok} peak={r.PeakDb,7:F1} dBFS rms={r.RmsDb,7:F1} dBFS allZero={r.AllZero} frames={r.Frames} {r.Error}");
            }
            File.WriteAllText(args[1], sb.ToString());
            return;
        }

        if (args.Length >= 2 && args[0] == "--cmdline-selftest")
        {
            var me = AudioSnapshot.CommandLine((uint)Environment.ProcessId);
            File.WriteAllText(args[1], $"own command line: {me}\nrig from it: [{AudioSnapshot.RigName(me)}]\n" +
                $"parse tests: [{AudioSnapshot.RigName("jtdx.exe --rig-name=ic9700")}] [{AudioSnapshot.RigName("wsjtx.exe -r \"IC 7610\"")}] [{AudioSnapshot.RigName("jtdx.exe")}]\n");
            return;
        }

        if (args.Length == 2 && args[0] == "--list-port-uses")
        {
            File.WriteAllLines(args[1], AppConfigs.PortUses().OrderBy(u => u.Com.Length).ThenBy(u => u.Com).Select(u => $"{u.Com,-6} {u.Program,-30} {u.What,-45} {u.Source}"));
            return;
        }

        // Diagnostic: network ports in the programs' settings, what is open now, and a check of the warnings
        if (args.Length == 2 && args[0] == "--list-net")
        {
            var uses = NetPorts.Load();
            var ports = uses.Select(u => (u.Proto, u.Port)).ToHashSet();
            File.WriteAllText(args[1], string.Join("\n", uses) + "\n-- open now\n"
                + string.Join("\n", NetPorts.OpenNow().Where(o => ports.Contains((o.Proto, o.Port)) || NetPorts.FamilyOfProcess(o.Process) != ""))
                + "\n-- running: " + string.Join(", ", NetPorts.RunningFamilies()) + "\n-- self-test\n" + NetPorts.SelfTest());
            return;
        }

        if (args.Length == 2 && args[0] == "--list-audio")   // read-only
        {
            using var snap = AudioSnapshot.Take();
            var sc = new DeviceScanner();
            File.WriteAllLines(args[1], snap.Endpoints.Select(e => $"{(e.IsCapture ? "in " : "out")} everyday={(e.IsDefault ? "YES" : "-  ")} calls={(e.IsDefaultComms ? "YES" : "-  ")}  {sc.Get(e.InstanceId)?.Name ?? e.Id}"
                + string.Concat(e.Sessions.Where(x => !x.SystemSounds).Select(x => $"\n        {x.Program} pid={x.Pid} {(x.Active ? "active" : "idle")}"))));
            return;
        }

        // Diagnostic: --listen-selftest <log>: is the Audio tab listening while shown / minimised / on another tab / hidden?
        // Logs the stages; run --list-audio alongside to see who has the radio inputs open.
        if (args.Length == 2 && args[0] == "--listen-selftest")
        {
            Store.ReadOnly = true;
            ApplicationConfiguration.Initialize();
            var a = new App(true);
            var f = new Form { Size = new Size(900, 500), StartPosition = FormStartPosition.Manual, Location = new Point(-5000, 0), ShowInTaskbar = false };
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var t1 = new TabPage("Audio"); t1.Controls.Add(new AudioPanel(a));
            tabs.TabPages.Add(t1); tabs.TabPages.Add(new TabPage("Other"));
            f.Controls.Add(tabs);
            void Stage(string name)
            {
                File.AppendAllText(args[1], $"{DateTime.Now:HH:mm:ss.fff} {name}\n");
                var until = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(20); }
            }
            f.Show(); Stage("shown");
            tabs.SelectedIndex = 1; Stage("other tab");
            tabs.SelectedIndex = 0; Stage("shown again");
            f.Hide(); Stage("hidden");
            f.Show(); Stage("shown third time");
            f.WindowState = FormWindowState.Minimized; Stage("minimised");
            File.AppendAllText(args[1], $"{DateTime.Now:HH:mm:ss.fff} end\n");
            f.Close();
            a.ExitThread();
            return;
        }

        // Diagnostic: --popup-selftest <log>: do the windows opened from a pop-up stay open when the pop-up's time runs out,
        // or when another device is plugged in meanwhile? Nothing is saved.
        if (args.Length == 2 && args[0] == "--popup-selftest")
        {
            Store.ReadOnly = true;
            ApplicationConfiguration.Initialize();
            var a = new App(true);
            void Log(bool ok, string what) => File.AppendAllText(args[1], $"{(ok ? "ok  " : "FAIL")} {what}\n");
            void Wait(double s) { var until = DateTime.UtcNow.AddSeconds(s); while (DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(20); } }
            static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));
            void Click(Form f, string text)
            {
                var l = All(f).OfType<LinkLabel>().First(x => x.Text.StartsWith(text));
                f.Activate(); l.Focus();   // as a mouse click does
                typeof(LinkLabel).GetMethod("OnLinkClicked", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(l, new object[] { new LinkLabelLinkClickedEventArgs(l.Links[0]) });
            }
            PopupItem Fake(string id)
            {
                var r = new DeviceRecord { InstanceId = id, Kind = "COM port", LastName = "Self-test device (COM99)", LastCom = "COM99", Present = true };
                a.Store.Data.Devices[id] = r;
                return new PopupItem(r, new DevInfo { InstanceId = id }, true, null);
            }
            T? Open<T>() where T : Form => Application.OpenForms.OfType<T>().FirstOrDefault(f => f.Visible);

            var first1 = Fake("TEST\\1");
            a.ShowPopup(new() { first1 }, true);
            var pop = a.ArrivalPopup!;
            Wait(0.5);
            pop.TestClock(60, 2);
            pop.BeginInvoke(() =>
            {
                Wait(1);
                var dlg = Open<LabelDialog>();
                Log(dlg != null, "naming window opens");
                if (dlg != null) All(dlg).OfType<ComboBox>().First().Text = "Self-test name";
                Wait(3);
                Log(Open<LabelDialog>() != null, "naming window still open after the pop-up's time ran out");
                pop.TestClock(60, 60);
                a.ShowPopup(new() { Fake("TEST\\2") }, true);
                Wait(1);
                Log(Open<LabelDialog>() != null, "naming window still open after another device was plugged in");
                if (Open<LabelDialog>() is { } d) All(d).OfType<Button>().First(b => b.Text == "Save").PerformClick();
            });
            Click(pop, "Name it");
            Wait(0.5);
            Log(first1.Record.Box == "Self-test name", "typed name was kept");

            var pop2 = a.ArrivalPopup!;
            if (pop2.IsDisposed) { a.ShowPopup(new() { Fake("TEST\\3") }, true); pop2 = a.ArrivalPopup!; }
            Click(pop2, "Driver");
            Wait(0.5);
            Log(Open<FixDialog>() != null, "driver window opens");
            pop2.TestClock(60, 0);
            Wait(1.5);
            Log(pop2.IsDisposed, "pop-up closes by itself afterwards");
            Log(Open<FixDialog>() != null, "driver window still open after the pop-up closed");
            Open<FixDialog>()?.Close();
            a.ExitThread();
            return;
        }

        // Diagnostic: --update-selftest <log> <png>: version check against the real GitHub page, an old copy and no connection.
        if (args.Length == 3 && args[0] == "--update-selftest")
        {
            Store.ReadOnly = true;
            ApplicationConfiguration.Initialize();
            var a = new App(true);
            void Log(bool ok, string what) => File.AppendAllText(args[1], $"{(ok ? "ok  " : "FAIL")} {what}\n");
            Version? Check() { var t = a.CheckForUpdate(); while (!t.IsCompleted) { Application.DoEvents(); Thread.Sleep(20); } return t.Result; }
            Log(Updates.Parse("v1.10.0") > Updates.Parse("1.9.3"), "1.10.0 is newer than 1.9.3");
            Log(Updates.Parse("1.6") == Updates.Parse("v1.6.0"), "1.6 and v1.6.0 are the same");
            Log(Updates.Parse("nightly") == null && Updates.Parse(null) == null, "an odd tag is ignored");
            var mine = Updates.Current;
            var latest = Check();
            Log(latest != null, $"GitHub answered: newest is {latest}, this is {mine}");
            if (latest == null) { a.ExitThread(); return; }
            Log((a.Newer != null) == (latest > mine), $"told about an update: {a.Newer != null}");
            Updates.Current = latest;
            Check(); Log(a.Newer == null, "same version: nothing shown");
            Updates.Current = new Version(1, 0, 0);
            a.Store.Data.Settings.ToldVersion = latest.ToString();   // no note by the clock during the test
            Check(); Log(a.Newer == latest, "an old copy is told");
            var api = Updates.Api;
            Updates.Api = "https://127.0.0.1:1/";
            Log(Check() == null && a.Newer == latest, "no connection: quiet, and nothing forgotten");
            Updates.Api = api;
            var m = new MainForm(a) { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, 0), ShowInTaskbar = false, Size = new Size(1500, 700) };
            m.RefreshAll(); m.Show();
            for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(50); }
            using var bmp = new Bitmap(m.Width, m.Height);
            m.DrawToBitmap(bmp, new Rectangle(0, 0, m.Width, m.Height));
            bmp.Save(args[2]);
            a.ExitThread();
            return;
        }

        if (args.Length == 2 && args[0] == "--make-ico") { Logo.WriteIco(args[1]); return; }

        bool hidden = args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        using var mutex = new Mutex(true, @"Local\ShackPorts.SingleInstance", out bool first);
        using var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ShackPorts.Show");
        if (!first)
        {
            // already running: ask that copy to bring its window forward, then leave
            if (!hidden) showSignal.Set();
            return;
        }
        ApplicationConfiguration.Initialize();
        var app = new App(hidden);
        var ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        ThreadPool.RegisterWaitForSingleObject(showSignal, (_, _) => ui.Post(_ => app.ShowMain(), null), null, Timeout.Infinite, false);
        Application.Run(app);
    }
}
