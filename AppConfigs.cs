using System.Text.RegularExpressions;

namespace ShackPorts;

/// <summary>One saved setup of a digital-modes program (JTDX, WSJT-X, JS8Call), read from its .ini. Read-only.</summary>
public sealed record ProgramSetup(string Program, string InName, string OutName, string CatPort, string Rig, string IniPath);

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
                list.Add(new(name, Get("SoundInName"), Get("SoundOutName"), Get("CATSerialPort"), Get("Rig"), ini));
            }
        }
        catch { }
        return list.OrderBy(p => p.Program).ToList();
    }

    /// <summary>Audio names compared loosely: case, spacing.</summary>
    public static bool Same(string a, string b) => Norm(a) == Norm(b);
    static string Norm(string s) => Regex.Replace(s, @"\s+", " ").Trim().ToUpperInvariant();

    /// <summary>The name with Windows' "2- ", "3- " duplicate number taken out: "Speakers (2- USB Audio CODEC )" -> "SPEAKERS (USB AUDIO CODEC )".</summary>
    public static string Base(string s) => Norm(Regex.Replace(s, @"\(\s*\d+\s*-\s*", "("));

    /// <summary>"Default Input Device" etc.: the program follows the Windows default, it names no device.</summary>
    public static bool IsDefaultWord(string s) => s.Length == 0 || s.StartsWith("Default ", StringComparison.OrdinalIgnoreCase);
}
