using System.ComponentModel;
using System.Diagnostics;

namespace ShackPorts;

static class DriverActions
{
    const int ERROR_CANCELLED = 1223;

    /// <summary>The Device Manager properties sheet for one device: update / roll back / uninstall driver,
    /// and for COM ports Port Settings &gt; Advanced to change the COM number. Elevated so the buttons work.</summary>
    public static void OpenProperties(string instanceId, IWin32Window? owner)
    {
        var args = $"devmgr.dll,DeviceProperties_RunDLL /DeviceID {instanceId}";
        try
        {
            Process.Start(new ProcessStartInfo("rundll32.exe", args) { UseShellExecute = true, Verb = "runas" });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_CANCELLED)
        {
            if (MessageBox.Show(owner, "Administrator permission was declined.\n\nOpen the properties read-only instead?",
                    "ShackPorts", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                Process.Start(new ProcessStartInfo("rundll32.exe", args) { UseShellExecute = true });
        }
    }

    /// <summary>Add a driver package from an .inf and install it on matching devices (pnputil, elevated).</summary>
    public static void InstallInf(IWin32Window? owner)
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Choose the driver .inf file (unzip the driver download first)",
            Filter = "Driver setup information (*.inf)|*.inf"
        };
        if (ofd.ShowDialog(owner) != DialogResult.OK) return;
        RunElevated($"pnputil /add-driver {Q(ofd.FileName)} /install", owner, null);
    }

    /// <summary>Remove a device entry Windows remembers but which is not plugged in. Frees its COM number.</summary>
    public static void RemoveDevice(string instanceId, IWin32Window? owner) =>
        RunElevated($"pnputil /remove-device {Q(instanceId)}", owner, null);

    static string Q(string s) => "'" + s.Replace("'", "''") + "'";

    /// <summary>Runs a command elevated in a visible window; pauses only if it failed. done() runs on the UI thread afterwards.</summary>
    public static void RunElevated(string command, IWin32Window? owner, Action? done)
    {
        var script = $"{command}; if ($LASTEXITCODE -ne 0) {{ Write-Host ''; Read-Host 'Something went wrong (see above) - press Enter to close' }} else {{ Start-Sleep 2 }}";
        try
        {
            var p = Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -Command \"{script.Replace("\"", "\\\"")}\"")
            { UseShellExecute = true, Verb = "runas" });
            if (p != null && done != null && owner is Control c)
            {
                p.EnableRaisingEvents = true;
                p.Exited += (_, _) => { try { c.BeginInvoke(done); } catch { } };
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_CANCELLED)
        {
            MessageBox.Show(owner, "Administrator permission was declined, so nothing was changed.", "ShackPorts");
        }
    }

    public static void OpenDeviceManager() =>
        Process.Start(new ProcessStartInfo("devmgmt.msc") { UseShellExecute = true });

    /// <summary>Classic Sound panel: Properties on an endpoint lets you rename "USB Audio CODEC" to e.g. "IC-7610 RX".</summary>
    public static void OpenSoundPanel() =>
        Process.Start(new ProcessStartInfo("control.exe", "mmsys.cpl") { UseShellExecute = true });
}
