using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShackPorts;

/// <summary>A program's saved settings say it sends to, or listens on, this network port.
/// Deliberate = the user switched it on (WSJT-X and JTDX send to 2237 whether or not anything is listening).</summary>
public sealed record NetUse(string Program, bool Listens, string Proto, string Host, int Port, string What, bool Deliberate = true);

/// <summary>A program that has a port open to receive on right now.</summary>
public sealed record NetOpen(string Proto, int Port, string Process);

public sealed class NetEnd
{
    public string Program = "", Sub = "";
    public bool Warn, Running;
}

/// <summary>One port: who sends to it, who is set to listen, and what is wrong (if anything).</summary>
public sealed class NetLane
{
    public string Proto = "", Host = "";
    public int Port;
    public List<NetEnd> Senders = new(), Listeners = new();
    public List<string> Warnings = new();
    public string Note = "";
}

public static class NetPorts
{
    // ---------- what the programs are set to (read-only) ----------

    public static List<NetUse> Load(IEnumerable<string>? ignored = null)
    {
        var list = new List<NetUse>();
        foreach (var p in AppConfigs.Load()) try { Digital(p, list); } catch { }
        try { GridTracker(list); } catch { }
        try { Log4Om(list); } catch { }
        var skip = new HashSet<string>(ignored ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        return list.Where(u => u.Port is > 0 and < 65536 && !skip.Contains(u.Program) && !skip.Contains(AppConfigs.Family(u.Program))).Distinct().ToList();
    }

    static void Digital(ProgramSetup p, List<NetUse> list)
    {
        var k = new Dictionary<string, string>();
        foreach (var line in File.ReadLines(p.IniPath))
        {
            int eq = line.IndexOf('=');
            if (eq > 0 && eq < 40) k.TryAdd(line[..eq], line[(eq + 1)..].Trim());
        }
        string S(string key) => k.GetValueOrDefault(key, "").Trim('"');
        int N(string key) => int.TryParse(S(key), out int n) ? n : 0;
        bool On(string key) => S(key).Equals("true", StringComparison.OrdinalIgnoreCase);

        if (p.Program.StartsWith("JS8Call", StringComparison.OrdinalIgnoreCase))
        {
            if (On("UDPEnabled") && S("UDPServer") != "") list.Add(new(p.Program, false, "UDP", S("UDPServer"), N("UDPServerPort"), "JS8 messages"));
            if (On("TCPEnabled")) list.Add(new(p.Program, true, "TCP", S("TCPServer"), N("TCPServerPort"), "takes commands from other programs"));
        }
        else if (S("UDPServer") != "")
            list.Add(new(p.Program, false, "UDP", S("UDPServer"), N("UDPServerPort"), "decodes, status and logged contacts", false));

        if (On("EnableUDP2adifBroadcast")) list.Add(new(p.Program, false, "UDP", S("UDP2Server"), N("UDP2ServerPort"), "logged contacts"));
        if (On("EnableTCPConnection")) list.Add(new(p.Program, false, "TCP", S("TCPServer"), N("TCPServerPort"), "logged contacts"));
        if (On("BroadcastToN1MM")) list.Add(new(p.Program, false, "UDP", S("N1MMServer"), N("N1MMServerPort"), "logged contacts"));
    }

    static void GridTracker(List<NetUse> list)
    {
        var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GridTracker2", "Ginternal", "app-settings.json");
        if (!File.Exists(f)) return;
        using var doc = JsonDocument.Parse(ReadShared(f));
        var root = doc.RootElement;
        if (!root.TryGetProperty("app", out var app)) return;
        const string gt = "GridTracker";
        list.Add(new(gt, true, "UDP", Flag(app, "multicast") ? Str(app, "wsjtIP", "224.0.0.1") : "127.0.0.1", Int(app, "wsjtUdpPort"), "messages from JTDX / WSJT-X"));
        if (Flag(app, "wsjtForwardUdpEnable"))
            list.Add(new(gt, false, "UDP", Str(app, "wsjtForwardUdpIp", "127.0.0.1"), Int(app, "wsjtForwardUdpPort"), "passes the messages on"));
        foreach (var (sect, proto, to) in new[] { ("log4OM", "UDP", "Log4OM"), ("N1MM", "UDP", "N1MM"), ("HRDLogbookLog", "UDP", "HRD Logbook"), ("dxkLog", "TCP", "DXKeeper"), ("acLog", "TCP", "ACLog") })
            if (root.TryGetProperty(sect, out var s) && s.ValueKind == JsonValueKind.Object && Flag(s, "enable"))
                list.Add(new(gt, false, proto, Str(s, "ip", "127.0.0.1"), Int(s, "port"), $"logged contacts for {to}"));
    }

    static void Log4Om(List<NetUse> list)
    {
        var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Log4OM2", "user", "config.json");
        if (!File.Exists(f)) return;
        using var doc = JsonDocument.Parse(ReadShared(f));
        var configs = doc.RootElement.GetProperty("UserConfigs").EnumerateArray().ToList();
        // Log4OM keeps several setups; only the one in use counts
        var running = Str(doc.RootElement, "RunningConfigurationId", "");
        int i = configs.FindIndex(c => Str(c, "ConfigurationId", "-") == running);
        if (i < 0) { if (configs.Count != 1) return; i = 0; }
        if (!configs[i].TryGetProperty("Connections", out var cons)) return;
        foreach (var c in cons.EnumerateArray())
        {
            if (!Flag(c, "Enabled")) continue;
            int type = Int(c, "NetworkConnectionType"), src = Int(c, "SourcePort"), dst = Int(c, "TargetPort");
            var name = Str(c, "Name", "");
            if (type == 1) list.Add(new("Log4OM", true, "UDP", Str(c, "SourceAddress", "127.0.0.1"), src, $"connection \u201C{name}\u201D"));
            else if (type == 2) list.Add(new("Log4OM", false, "UDP", Str(c, "TargetAddress", "127.0.0.1"), dst > 0 ? dst : src, $"connection \u201C{name}\u201D"));
        }
    }

    static string ReadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(fs);
        return r.ReadToEnd();
    }
    static bool Flag(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
    static string Str(JsonElement e, string k, string other) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : other;
    static int Int(JsonElement e, string k) => !e.TryGetProperty(k, out var v) ? 0
        : v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n
        : v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out n) ? n : 0;

    // ---------- what is open right now (asks Windows; opens nothing itself) ----------

    [DllImport("iphlpapi.dll")] static extern int GetExtendedUdpTable(IntPtr buf, ref int size, bool sort, int af, int cls, int reserved);
    [DllImport("iphlpapi.dll")] static extern int GetExtendedTcpTable(IntPtr buf, ref int size, bool sort, int af, int cls, int reserved);

    public static List<NetOpen> OpenNow()
    {
        var names = ProcessNames();
        var found = new HashSet<NetOpen>();
        // row size, offset of local port, offset of pid: MIB_UDPROW / UDP6ROW / TCPROW / TCP6ROW _OWNER_PID
        void Read(bool udp, int af, int row, int portAt, int pidAt)
        {
            int size = 0;
            int Call(IntPtr b) => udp ? GetExtendedUdpTable(b, ref size, false, af, 1, 0) : GetExtendedTcpTable(b, ref size, false, af, 3 /*listeners*/, 0);
            Call(IntPtr.Zero);
            if (size == 0) return;
            size += 4096;                       // the table can grow between the two calls
            var buf = Marshal.AllocHGlobal(size);
            try
            {
                if (Call(buf) != 0) return;
                int n = Marshal.ReadInt32(buf);
                for (int i = 0; i < n; i++)
                {
                    var r = buf + 4 + i * row;
                    int port = Marshal.ReadByte(r, portAt) << 8 | Marshal.ReadByte(r, portAt + 1);
                    int pid = Marshal.ReadInt32(r, pidAt);
                    found.Add(new(udp ? "UDP" : "TCP", port, names.GetValueOrDefault(pid, $"process {pid}")));
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        try
        {
            Read(true, 2, 12, 4, 8); Read(true, 23, 28, 20, 24);
            Read(false, 2, 24, 8, 20); Read(false, 23, 56, 20, 52);
        }
        catch { }
        return found.ToList();
    }

    static Dictionary<int, string> ProcessNames()
    {
        var d = new Dictionary<int, string>();
        foreach (var p in Process.GetProcesses()) { try { d[p.Id] = p.ProcessName; } catch { } finally { p.Dispose(); } }
        return d;
    }

    public static HashSet<string> RunningFamilies() => ProcessNames().Values.Select(FamilyOfProcess).Where(f => f != "").ToHashSet();

    /// <summary>"jtdx" -> "JTDX"; "" for programs whose settings ShackPorts does not read.</summary>
    public static string FamilyOfProcess(string process) => process.ToLowerInvariant() switch
    {
        "jtdx" => "JTDX", "wsjtx" => "WSJT-X", "js8call" => "JS8Call",
        var p when p.StartsWith("gridtracker") => "GridTracker",
        var p when p.StartsWith("log4om") || p == "l4ong" => "Log4OM",   // Log4OM 2 runs as L4ONG.exe
        _ => ""
    };

    // ---------- putting the two together ----------

    static bool IsLocal(string host) => host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "0.0.0.0" || IPAddress.TryParse(host, out var a) && IPAddress.IsLoopback(a);
    static bool IsMulticast(string host) => IPAddress.TryParse(host, out var a) && a.GetAddressBytes() is { Length: 4 } b && b[0] is >= 224 and <= 239;

    public static List<NetLane> Analyse(List<NetUse> uses, List<NetOpen> open, HashSet<string> running)
    {
        var lanes = new List<NetLane>();
        // "127.0.0.1", "localhost" and "any address" are all this PC
        string Key(NetUse u) => u.Listens && !IsMulticast(u.Host) || IsLocal(u.Host) ? "this PC" : u.Host;
        bool anyListener = uses.Any(u => u.Listens);
        foreach (var g in uses.GroupBy(u => (host: Key(u), u.Proto, u.Port)).OrderBy(g => g.Key.Port).ThenBy(g => g.Key.Proto))
        {
            var lane = new NetLane { Proto = g.Key.Proto, Port = g.Key.Port, Host = g.Key.host };
            bool here = lane.Host == "this PC", multi = IsMulticast(lane.Host);
            var live = here || multi ? open.Where(o => o.Proto == lane.Proto && o.Port == lane.Port).Select(o => o.Process).Distinct().ToList() : new();
            var liveKnown = live.Select(FamilyOfProcess).Where(f => f != "").ToHashSet();

            foreach (var s in g.Where(u => !u.Listens).GroupBy(u => AppConfigs.Family(u.Program)))
            {
                var setups = s.Select(u => u.Program).Distinct().Select(p => p.Length > s.Key.Length ? p[s.Key.Length..].Trim(' ', '-') : "main").ToList();
                bool run = running.Contains(s.Key);
                lane.Senders.Add(new() { Program = s.Key + (setups.Count > 1 || setups[0] != "main" ? $" ({string.Join(", ", setups)})" : ""), Sub = s.First().What, Running = run });
            }
            var listeners = g.Where(u => u.Listens).GroupBy(u => AppConfigs.Family(u.Program)).ToList();
            foreach (var l in listeners)
            {
                bool run = running.Contains(l.Key), has = liveKnown.Contains(l.Key);
                var end = new NetEnd { Program = l.Key, Running = run };
                end.Sub = has ? "listening now" : run ? "\u26A0 running, but not listening here" : "not running now";
                end.Warn = run && !has || listeners.Count > 1 && !multi;
                if (run && !has)
                    lane.Warnings.Add($"{l.Key} is set to listen on {lane.Port} and is running, but does not have the port open. " +
                        (live.Count > 0 ? $"{string.Join(", ", live)} has it instead." : "Check that its connection is switched on, or restart it."));
                lane.Listeners.Add(end);
            }
            // something else has the port open right now
            foreach (var p in live.Where(p => !listeners.Any(l => l.Key == FamilyOfProcess(p))))
                lane.Listeners.Add(new() { Program = FamilyOfProcess(p) is { Length: > 0 } f ? f : p, Sub = listeners.Count > 0 ? "\u26A0 has this port open instead" : "listening now", Running = true, Warn = listeners.Count > 0 && !multi });

            if (listeners.Count > 1 && !multi)
                lane.Warnings.Add($"{string.Join(" and ", listeners.Select(l => l.Key))} are both set to listen on {lane.Port}. Usually only one of them gets the messages. " +
                    "Give one a different port, and have the first program pass messages on to it.");
            else if (live.Count > 1 && !multi)
                lane.Warnings.Add($"{string.Join(" and ", live)} both have {lane.Port} open. Usually only one of them gets the messages.");

            if (lane.Listeners.Count == 0 && lane.Senders.Count > 0)
            {
                if (!here) lane.Note = multi ? "Sent to a group address, so several programs can listen." : $"Sent to another address ({lane.Host}), which ShackPorts cannot check.";
                else if (!lane.Senders.Any(s => s.Running) && (g.Any(u => u.Deliberate) || anyListener))
                    lane.Note = "Nothing has this port open at the moment, and none of the programs ShackPorts reads is set to listen on it.";
                else if (g.Any(u => u.Deliberate) || anyListener)
                    lane.Warnings.Add($"Nothing is listening on {lane.Port}, as far as ShackPorts can see. If another program should be, start it or check its port number.");
                else lane.Note = "Nothing is set to listen. That is normal if you don't use a program such as GridTracker.";
            }
            if (lane.Senders.Count == 0 && lane.Proto == "UDP" && lane.Listeners.Count > 0 && lane.Warnings.Count == 0)
                lane.Note = "None of the programs ShackPorts reads is set to send here.";
            lanes.Add(lane);
        }
        return lanes;
    }

    /// <summary>Checks the warnings on made-up setups. Returns one line per case.</summary>
    public static string SelfTest()
    {
        var sb = new System.Text.StringBuilder();
        NetUse Jt = new("JTDX - ic7610", false, "UDP", "127.0.0.1", 2237, "x", false), Gt = new("GridTracker", true, "UDP", "127.0.0.1", 2237, "x"),
            Fw = new("GridTracker", false, "UDP", "localhost", 2238, "x"), L7 = new("Log4OM", true, "UDP", "127.0.0.1", 2237, "x"), L8 = L7 with { Port = 2238 };
        void Case(string name, int warnings, NetUse[] uses, NetOpen[]? open = null, params string[] run)
        {
            var lanes = Analyse(uses.ToList(), (open ?? Array.Empty<NetOpen>()).ToList(), run.ToHashSet());
            int got = lanes.Sum(l => l.Warnings.Count);
            sb.AppendLine($"{(got == warnings ? "ok  " : "FAIL")} {name}: {got} warning(s) {string.Join(" / ", lanes.SelectMany(l => l.Warnings))}");
        }
        var g37 = new NetOpen("UDP", 2237, "GridTracker2"); var l38 = new NetOpen("UDP", 2238, "L4ONG");
        Case("good chain, nothing running", 0, new[] { Jt, Gt, Fw, L8 });
        Case("good chain, all running", 0, new[] { Jt, Gt, Fw, L8 }, new[] { g37, l38 }, "JTDX", "GridTracker", "Log4OM");
        Case("both listen on 2237", 1, new[] { Jt, Gt, Fw, L7 });
        Case("Log4OM running without its port", 1, new[] { Jt, Gt, Fw, L8 }, new[] { g37 }, "GridTracker", "Log4OM");
        Case("WSJT-X alone is normal", 0, new[] { Jt });
        Case("forward to nobody, not running", 0, new[] { Jt, Gt, Fw });
        Case("forward to nobody, running", 1, new[] { Jt, Gt, Fw }, new[] { g37 }, "GridTracker");
        Case("another program has the port", 1, new[] { Jt, Gt }, new[] { new NetOpen("UDP", 2237, "other") }, "GridTracker");
        Case("multicast shared", 0, new[] { Jt with { Host = "224.0.0.1" }, Gt with { Host = "224.0.0.1" }, L7 with { Host = "224.0.0.1" } });
        Case("other computer", 0, new[] { Jt with { Host = "192.168.1.9" } });
        return sb.ToString();
    }
}
