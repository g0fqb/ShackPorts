using System.Runtime.InteropServices;

namespace ShackPorts;

/// <summary>One driver already on this PC that Windows says fits a device
/// (the same list as Device Manager's "Let me pick from a list").</summary>
public sealed record DriverChoice(string Description, string Provider, string Manufacturer, string Version, DateTime Date,
                                  string InfPath, ulong RawVersion, bool InUse)
{
    public string InfName => Path.GetFileName(InfPath);
}

/// <summary>SetupAPI access to the driver store. x64 layout (the app is published win-x64).</summary>
static class DriverStore
{
    const uint DIGCF_ALLCLASSES = 0x4;
    const uint SPDIT_COMPATDRIVER = 2;
    const int DETAIL_CBSIZE_X64 = 1584;       // sizeof(SP_DRVINFO_DETAIL_DATA_W) on x64
    const int DETAIL_INFNAME_OFFSET = 544;     // offset of InfFileName on x64

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SP_DRVINFO_DATA_V2
    {
        public int cbSize;
        public uint DriverType;
        public UIntPtr Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string MfgName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string ProviderName;
        public uint DateLow, DateHigh;
        public ulong DriverVersion;
    }

    [DllImport("setupapi.dll", SetLastError = true)]
    static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr classGuid, IntPtr hwnd);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool SetupDiOpenDeviceInfoW(IntPtr set, string instanceId, IntPtr hwnd, uint flags, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiBuildDriverInfoList(IntPtr set, ref SP_DEVINFO_DATA data, uint driverType);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool SetupDiEnumDriverInfoW(IntPtr set, ref SP_DEVINFO_DATA data, uint driverType, int index, ref SP_DRVINFO_DATA_V2 drv);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool SetupDiGetDriverInfoDetailW(IntPtr set, ref SP_DEVINFO_DATA data, ref SP_DRVINFO_DATA_V2 drv, byte[] buf, int size, out int required);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("newdev.dll", SetLastError = true)]
    static extern bool DiInstallDevice(IntPtr hwnd, IntPtr set, ref SP_DEVINFO_DATA data, ref SP_DRVINFO_DATA_V2 drv, uint flags, out bool needReboot);

    static string Ver(ulong v) => $"{v >> 48}.{(v >> 32) & 0xFFFF}.{(v >> 16) & 0xFFFF}.{v & 0xFFFF}";

    /// <summary>Walks the compatible-driver list for a device; the callback returns true to stop.</summary>
    static void Walk(string instanceId, Func<IntPtr, SP_DEVINFO_DATA, SP_DRVINFO_DATA_V2, string, bool> visit)
    {
        var set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
        if (set == new IntPtr(-1)) return;
        try
        {
            var dev = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
            if (!SetupDiOpenDeviceInfoW(set, instanceId, IntPtr.Zero, 0, ref dev)) return;
            if (!SetupDiBuildDriverInfoList(set, ref dev, SPDIT_COMPATDRIVER)) return;
            for (int i = 0; ; i++)
            {
                var drv = new SP_DRVINFO_DATA_V2 { cbSize = Marshal.SizeOf<SP_DRVINFO_DATA_V2>() };
                if (!SetupDiEnumDriverInfoW(set, ref dev, SPDIT_COMPATDRIVER, i, ref drv)) break;
                var buf = new byte[8192];
                BitConverter.GetBytes(DETAIL_CBSIZE_X64).CopyTo(buf, 0);
                string inf = "";
                if (SetupDiGetDriverInfoDetailW(set, ref dev, ref drv, buf, buf.Length, out _))
                {
                    inf = System.Text.Encoding.Unicode.GetString(buf, DETAIL_INFNAME_OFFSET, 520);
                    int z = inf.IndexOf('\0');
                    if (z >= 0) inf = inf[..z];
                }
                if (visit(set, dev, drv, inf)) break;
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    public static List<DriverChoice> Compatible(string instanceId, string currentInf, string currentVersion)
    {
        var list = new List<DriverChoice>();
        Walk(instanceId, (_, _, drv, inf) =>
        {
            long ft = ((long)drv.DateHigh << 32) | drv.DateLow;
            DateTime date = DateTime.MinValue;
            try { if (ft > 0) date = DateTime.FromFileTimeUtc(ft); } catch { }
            var ver = Ver(drv.DriverVersion);
            bool inUse = currentInf != "" && Path.GetFileName(inf).Equals(currentInf, StringComparison.OrdinalIgnoreCase) && ver == currentVersion;
            list.Add(new DriverChoice(drv.Description, drv.ProviderName, drv.MfgName, ver, date, inf, drv.DriverVersion, inUse));
            return false;
        });
        return list
            .GroupBy(d => (d.InfPath.ToUpperInvariant(), d.Version, d.Description))
            .Select(g => g.First())
            .OrderByDescending(d => d.RawVersion).ThenByDescending(d => d.Date).ToList();
    }

    /// <summary>Runs in the elevated copy of ShackPorts: put exactly this driver on exactly this device.</summary>
    public static (bool ok, string message) Install(string instanceId, string infPath, string version)
    {
        bool found = false, ok = false, reboot = false;
        int err = 0;
        Walk(instanceId, (set, dev, drv, inf) =>
        {
            if (!inf.Equals(infPath, StringComparison.OrdinalIgnoreCase) || Ver(drv.DriverVersion) != version) return false;
            found = true;
            ok = DiInstallDevice(IntPtr.Zero, set, ref dev, ref drv, 0, out reboot);
            if (!ok) err = Marshal.GetLastWin32Error();
            return true;
        });
        if (!found) return (false, $"Driver {version} ({Path.GetFileName(infPath)}) is no longer offered for this device. Is the device plugged in?");
        if (!ok) return (false, $"Windows refused to install it (error {err}: {new System.ComponentModel.Win32Exception(err).Message}).");
        return (true, reboot ? "Driver installed. Windows says a restart is needed to finish." : "Driver installed.");
    }
}
