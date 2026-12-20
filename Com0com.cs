using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace ShackPorts;

public sealed record VPair(int Index, string PortA, string PortB);

/// <summary>Front end for com0com's setupc.exe. The com0com driver does the real work;
/// this only creates, renumbers and removes its pairs.</summary>
static class Com0com
{
    public static string? Folder
    {
        get
        {
            foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
            {
                var f = Path.Combine(pf, "com0com");
                if (File.Exists(Path.Combine(f, "setupc.exe"))) return f;
            }
            return null;
        }
    }

    public static List<VPair> Pairs()
    {
        var list = new List<VPair>();
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\com0com\Parameters");
        if (k == null) return list;
        foreach (var name in k.GetSubKeyNames().Where(n => n.StartsWith("CNCA", StringComparison.OrdinalIgnoreCase)))
        {
            if (!int.TryParse(name[4..], out int n)) continue;
            list.Add(new VPair(n, Port(k, $"CNCA{n}"), Port(k, $"CNCB{n}")));
        }
        return list.OrderBy(p => p.Index).ToList();
    }

    static string Port(RegistryKey k, string sub)
    {
        using var s = k.OpenSubKey(sub);
        return (s?.GetValue("PortName") as string)?.ToUpperInvariant() ?? "";
    }

    /// <summary>COM names in use right now or remembered by Windows (so a new pair doesn't collide).</summary>
    public static HashSet<int> UsedComNumbers(IEnumerable<DeviceRecord> records)
    {
        var used = new HashSet<int>();
        void Add(string? s) { if (s != null && s.StartsWith("COM", StringComparison.OrdinalIgnoreCase) && int.TryParse(s[3..], out int n)) used.Add(n); }
        using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM"))
            if (k != null) foreach (var v in k.GetValueNames()) Add(k.GetValue(v) as string);
        foreach (var r in records) Add(r.LastCom);
        foreach (var p in Pairs()) { Add(p.PortA); Add(p.PortB); }
        return used;
    }

    public static int NextFree(HashSet<int> used, int from = 30)
    {
        int n = from;
        while (used.Contains(n) || used.Contains(n + 1)) n++;
        return n;
    }

    /// <summary>Runs setupc elevated in its own folder (it needs its .inf beside it). Calls done() on exit.</summary>
    public static void Run(string setupcArgs, Control owner, Action done)
    {
        var folder = Folder;
        if (folder == null) { MessageBox.Show(owner, "com0com is not installed (setupc.exe not found).", "ShackPorts"); return; }
        string script = $"Set-Location -LiteralPath '{folder.Replace("'", "''")}'; " +
                        $"& .\\setupc.exe --silent {setupcArgs}; " +
                        "if ($LASTEXITCODE -ne 0) { Write-Host ''; Write-Host 'setupc reported a problem (see above).' -ForegroundColor Yellow; Read-Host 'Press Enter to close' }";
        try
        {
            var p = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -Command \"{script.Replace("\"", "\\\"")}\"")
            { UseShellExecute = true, Verb = "runas" });
            if (p == null) return;
            p.EnableRaisingEvents = true;
            p.Exited += (_, _) => { try { owner.BeginInvoke(done); } catch { } };
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            MessageBox.Show(owner, "Administrator permission was declined, so nothing was changed.", "ShackPorts");
        }
    }
}

/// <summary>Create a pair, or change the numbers of an existing one.</summary>
public sealed class PairDialog : Form
{
    public readonly NumericUpDown A, B;
    public readonly ComboBox Box;
    public readonly TextBox Use;

    public PairDialog(string title, int a, int b, IEnumerable<string> boxes, string box, string use, HashSet<int> used)
    {
        Text = title;
        Icon = App.AppIcon;
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(480, 290);

        var t = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2 };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var expl = new Label
        {
            AutoSize = true, MaximumSize = new Size(450, 0), Margin = new Padding(0, 0, 0, 10),
            Text = "A virtual COM pair is two COM ports joined back to back. Point the port-sharing program (Win4IcomSuite) at one end, and the logging or data program (Log4OM, JTDX…) at the other end."
        };
        t.Controls.Add(expl, 0, 0); t.SetColumnSpan(expl, 2);

        A = new NumericUpDown { Minimum = 1, Maximum = 255, Value = a, Width = 80 };
        B = new NumericUpDown { Minimum = 1, Maximum = 255, Value = b, Width = 80 };
        t.Controls.Add(new Label { Text = "End 1:  COM", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 1);
        t.Controls.Add(A, 1, 1);
        t.Controls.Add(new Label { Text = "End 2:  COM", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 2);
        t.Controls.Add(B, 1, 2);

        Box = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown, Text = box };
        Box.Items.AddRange(boxes.Cast<object>().ToArray());
        t.Controls.Add(new Label { Text = "For radio:", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 3);
        t.Controls.Add(Box, 1, 3);
        Use = new TextBox { Dock = DockStyle.Fill, Text = use };
        t.Controls.Add(new Label { Text = "Used by:", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 4);
        t.Controls.Add(Use, 1, 4);

        var warn = new Label { AutoSize = true, ForeColor = Color.FromArgb(180, 90, 0), MaximumSize = new Size(450, 0), Margin = new Padding(0, 8, 0, 0) };
        t.Controls.Add(warn, 0, 5); t.SetColumnSpan(warn, 2);
        void Check()
        {
            var bad = new[] { (int)A.Value, (int)B.Value }.Where(n => used.Contains(n)).Select(n => "COM" + n).ToList();
            warn.Text = A.Value == B.Value ? "The two ends need different numbers."
                : bad.Count > 0 ? $"{string.Join(" and ", bad)} already used or remembered by Windows. Pick another or remove the old entry first." : "";
        }
        A.ValueChanged += (_, _) => Check();
        B.ValueChanged += (_, _) => Check();
        Check();

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(8) };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90 };
        buttons.Controls.Add(cancel); buttons.Controls.Add(ok);
        AcceptButton = ok; CancelButton = cancel;
        ok.Click += (_, _) => { if (A.Value == B.Value) DialogResult = DialogResult.None; };
        Controls.Add(t);
        Controls.Add(buttons);
    }
}
