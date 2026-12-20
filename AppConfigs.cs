using System.Text.RegularExpressions;

namespace ShackPorts;

/// <summary>One saved setup of a digital-modes program (JTDX, WSJT-X, JS8Call), read from its .ini. Read-only.</summary>
public sealed record ProgramSetup(string Program, string InName, string OutName, string CatPort, string Rig, string IniPath,
    string PttMethod = "", string PttPort = "");

/// <summary>A program's saved settings name this COM port. What = what it uses it for.</summary>
public sealed record PortUse(string Program, string Com, string What, string Source, int Slot = -1, string Tag = "");

public static class AppConfigs
{
    static readonly Regex Dir = new(@"^(JTDX|WSJT-X|JS8Call)( - .+)?$", RegexOptions.IgnoreCase);

    public static List<ProgramSetup> Load()
    {
        var list = new List<ProgramSetup>();
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        try
        {
            foreach (var d in Directory.GetDirectories(root))
            {
                var name = Path.GetFileName(d);
                if (!Dir.IsMatch(name)) continue;
                var ini = Path.Combine(d, name + ".ini");      // the live file; "old.*.ini" copies are ignored
                if (!File.Exists(ini)) continue;
                string Get(string key)
                {
                    foreach (var line in File.ReadLines(ini))
                        if (line.StartsWith(key + "=", StringComparison.Ordinal)) return line[(key.Length + 1)..].Trim();
                    return "";
                }
                list.Add(new(name, Get("SoundInName"), Get("SoundOutName"), Get("CATSerialPort"), Get("Rig"), ini,
                    Get("PTTMethod"), Get("PTTport")));
            }
        }
        catch { }
        return list.OrderBy(p => p.Program).ToList();
    }

    static readonly Regex ComRx = new(@"^COM(\d+)$", RegexOptions.IgnoreCase);
    static string Com(string v) { var m = ComRx.Match(v.Trim()); return m.Success ? "COM" + int.Parse(m.Groups[1].Value) : ""; }

    /// <summary>Every COM port named in the saved settings of the radio programs ShackPorts knows. Read-only.</summary>
    public static List<PortUse> PortUses(IEnumerable<string>? ignored)
    {
        var skip = new HashSet<string>(ignored ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        return PortUses().Where(u => !skip.Contains(u.Program) && !skip.Contains(Family(u.Program))).ToList();
    }

    public static List<PortUse> PortUses()
    {
        var list = new List<PortUse>();
        void Add(string prog, string port, string what, string src, int slot = -1, string tag = "") { var c = Com(port); if (c != "") list.Add(new(prog, c, what, src, slot, tag)); }
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        // JTDX / WSJT-X / JS8Call
        foreach (var p in Load())
        {
            if (!p.Rig.Equals("None", StringComparison.OrdinalIgnoreCase) && p.Rig != "")   // Rig=None: the CAT port is not used
                Add(p.Program, p.CatPort, "CAT (rig control)", p.IniPath);
            // the PTT port only matters when PTT is keyed by DTR or RTS
            if (Regex.IsMatch(p.PttMethod, "DTR|RTS")) Add(p.Program, p.PttPort, "PTT (DTR/RTS)", p.IniPath);
        }

        // Win4IcomSuite: one settings file per install; newest per radio model
        try
        {
            var w4 = Path.Combine(local, "VA2FSQ");
            if (Directory.Exists(w4))
            {
                var files = Directory.GetFiles(w4, "user.config", SearchOption.AllDirectories)
                    .Where(f => f.Contains("Win4IcomSuite", StringComparison.OrdinalIgnoreCase))
                    .Select(f => (f, x: ReadDotNetSettings(f), t: File.GetLastWriteTime(f)))
                    .GroupBy(v => v.x.GetValueOrDefault("IcomModel", ""))
                    .Select(g => g.OrderByDescending(v => v.t).First());
                foreach (var (f, x, _) in files)
                {
                    var model = x.GetValueOrDefault("IcomModel", "");
                    var prog = model != "" ? $"Win4IcomSuite ({model})" : "Win4IcomSuite";
                    Add(prog, x.GetValueOrDefault("ComPort", ""), "to the radio", f, 0);
                    for (int i = 1; i <= 6; i++)
                    {
                        string n = i == 1 ? "" : i.ToString();
                        if (!string.Equals(x.GetValueOrDefault("AUXPresent" + n, ""), "True", StringComparison.OrdinalIgnoreCase)) continue;
                        var tag = x.GetValueOrDefault($"AuxCat{i}Tag", "");
                        Add(prog, x.GetValueOrDefault("AUXComPort" + n, ""), tag != "" ? $"shares the radio (\u201C{tag}\u201D)" : $"shares the radio (AUX {i})", f, i, tag);
                    }
                }
            }
        }
        catch { }

        // OmniRig (used by Log4OM and others): [RIGn] Port=N means COMN
        try
        {
            var om = Path.Combine(roaming, "Afreet", "Products", "OmniRig", "OmniRig.ini");
            if (File.Exists(om))
            {
                string sect = "", type = "";
                foreach (var raw in File.ReadLines(om))
                {
                    var line = raw.Trim();
                    if (line.StartsWith('[')) { sect = line.Trim('[', ']'); type = ""; continue; }
                    if (line.StartsWith("RigType=", StringComparison.OrdinalIgnoreCase)) type = line[8..];
                    if (line.StartsWith("Port=", StringComparison.OrdinalIgnoreCase) && sect.StartsWith("RIG", StringComparison.OrdinalIgnoreCase)
                        && int.TryParse(line[5..], out int n) && n > 0)
                        Add($"OmniRig Rig {sect[3..]}{(type != "" ? $" ({type})" : "")}", "COM" + n, "CAT for Log4OM etc.", om);
                }
            }
        }
        catch { }

        // Log4OM 2: COM ports saved in its CAT / keyer settings (any profile)
        try
        {
            var l4 = Path.Combine(roaming, "Log4OM2", "user", "config.json");
            if (File.Exists(l4))
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(l4));
                void Walk(System.Text.Json.JsonElement e)
                {
                    if (e.ValueKind == System.Text.Json.JsonValueKind.Object)
                        foreach (var prop in e.EnumerateObject())
                        {
                            if (prop.Value.ValueKind == System.Text.Json.JsonValueKind.String && prop.Name.Contains("ComPort", StringComparison.OrdinalIgnoreCase)
                                || prop.Value.ValueKind == System.Text.Json.JsonValueKind.String && prop.Name.Equals("COMPTTPort", StringComparison.OrdinalIgnoreCase))
                                Add("Log4OM", prop.Value.GetString() ?? "", prop.Name.Contains("PTT", StringComparison.OrdinalIgnoreCase) ? "PTT (saved in a profile)"
                                    : prop.Name.Contains("Key", StringComparison.OrdinalIgnoreCase) ? "CW keying (saved in a profile)" : "CAT (saved in a profile)", l4);
                            else Walk(prop.Value);
                        }
                    else if (e.ValueKind == System.Text.Json.JsonValueKind.Array)
                        foreach (var item in e.EnumerateArray()) Walk(item);
                }
                Walk(doc.RootElement);
            }
        }
        catch { }

        // flrig: flrig.prefs names the radio, <radio>.prefs holds its ports
        try
        {
            var fd = Path.Combine(home, "flrig.files");
            var main = Path.Combine(fd, "flrig.prefs");
            if (File.Exists(main))
            {
                var xcvr = File.ReadLines(main).FirstOrDefault(l => l.StartsWith("xcvr_name:"))?[10..].Trim() ?? "";
                var rp = Path.Combine(fd, xcvr + ".prefs");
                if (xcvr != "" && File.Exists(rp))
                    foreach (var l in File.ReadLines(rp))
                    {
                        var kv = l.Split(':', 2);
                        if (kv.Length < 2) continue;
                        var what = kv[0] switch { "xcvr_serial_port" => "to the radio", "aux_serial_port" => "aux port", "sep_serial_port" => "separate PTT port", _ => "" };
                        if (what != "") Add($"flrig ({xcvr})", kv[1].Trim(), what, rp);
                    }
            }
        }
        catch { }

        return list.DistinctBy(u => (u.Program, u.Com, u.What)).ToList();
    }

    /// <summary>The setting="value" pairs of a .NET user.config file.</summary>
    static Dictionary<string, string> ReadDotNetSettings(string path)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var x = System.Xml.Linq.XDocument.Load(path);
            foreach (var st in x.Descendants("setting"))
                d[(string?)st.Attribute("name") ?? ""] = st.Element("value")?.Value ?? "";
        }
        catch { }
        return d;
    }

    /// <summary>Program family, so "JTDX - ic9700" and "JTDX - ic7610" count as one program.</summary>
    public static string Family(string program) => Regex.Replace(program, @"( - .*| \(.*| Rig \d.*)$", "");

    /// <summary>Audio names compared loosely: case, spacing.</summary>
    public static bool Same(string a, string b) => Norm(a) == Norm(b);
    static string Norm(string s) => Regex.Replace(s, @"\s+", " ").Trim().ToUpperInvariant();

    /// <summary>The name with Windows' "2- ", "3- " duplicate number taken out: "Speakers (2- USB Audio CODEC )" -> "SPEAKERS (USB AUDIO CODEC )".</summary>
    public static string Base(string s) => Norm(Regex.Replace(s, @"\(\s*\d+\s*-\s*", "("));

    /// <summary>"Default Input Device" etc.: the program follows the Windows default, it names no device.</summary>
    public static bool IsDefaultWord(string s) => s.Length == 0 || s.StartsWith("Default ", StringComparison.OrdinalIgnoreCase);
}
