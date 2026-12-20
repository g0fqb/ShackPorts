using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ShackPorts;

[StructLayout(LayoutKind.Sequential)]
struct DEVPROPKEY
{
    public Guid fmtid;
    public uint pid;
    public DEVPROPKEY(string g, uint p) { fmtid = new Guid(g); pid = p; }
}

static class Native
{
    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Get_Device_ID_List_SizeW(out uint len, string? filter, uint flags);

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Get_Device_ID_ListW(string? filter, [Out] char[] buffer, uint len, uint flags);

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Locate_DevNodeW(out uint devInst, string id, uint flags);

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Get_DevNode_PropertyW(uint devInst, ref DEVPROPKEY key, out uint type, byte[]? buf, ref uint size, uint flags);

    [DllImport("CfgMgr32.dll")]
    public static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint devInst, uint flags);
}

/// <summary>Live facts about one Windows device node.</summary>
public sealed class DevInfo
{
    public string InstanceId = "";
    public bool Present;
    public string Name = "";
    public string Class = "";
    public string BusDesc = "";
    public string Manufacturer = "";
    public string Parent = "";
    public string[] HardwareIds = Array.Empty<string>();
    public string LocationInfo = "";
    public string DriverProvider = "", DriverVersion = "", DriverInf = "", DriverDesc = "";
    public DateTime? DriverDate, FirstInstall, LastArrival, LastRemoval;
    public uint Problem;
    public string Com = "";
    public string VidPid = "";
    public string Serial = "";
    public string UsbNode = "";
    public string Hub = "";
    public string Kind = "";
    public string PairCom = "";   // com0com: the other end of the virtual cable
    public List<string> ParentChain = new();

    public bool IsAudioInput => Class.Equals("AudioEndpoint", StringComparison.OrdinalIgnoreCase) && InstanceId.Contains("{0.0.1.");
    public bool IsAudioOutput => Class.Equals("AudioEndpoint", StringComparison.OrdinalIgnoreCase) && InstanceId.Contains("{0.0.0.");
}

/// <summary>Reads the Windows device tree through CfgMgr32. Make a new one per scan (it caches).</summary>
public sealed class DeviceScanner
{
    const int CR_SUCCESS = 0, CR_BUFFER_SMALL = 0x1A;
    const uint CM_GETIDLIST_FILTER_PRESENT = 0x100;
    const uint DN_HAS_PROBLEM = 0x400;

    const string G_DEV = "a45c254e-df1c-4efd-8020-67d146a850e0";
    const string G_REL = "4340a6c5-93fa-4706-972c-7b648008a5a7";
    const string G_DRV = "a8b865dd-2e3d-4094-ad97-e593a70c75d6";
    const string G_TIME = "83da6326-97a6-4088-9453-a1923f573b29";

    static readonly DEVPROPKEY K_Name = new("b725f130-47ef-101a-a5f1-02608c9ebac0", 10);
    static readonly DEVPROPKEY K_DeviceDesc = new(G_DEV, 2);
    static readonly DEVPROPKEY K_HardwareIds = new(G_DEV, 3);
    static readonly DEVPROPKEY K_Class = new(G_DEV, 9);
    static readonly DEVPROPKEY K_Mfg = new(G_DEV, 13);
    static readonly DEVPROPKEY K_Friendly = new(G_DEV, 14);
    static readonly DEVPROPKEY K_LocationInfo = new(G_DEV, 15);
    static readonly DEVPROPKEY K_Bus = new("540b947e-8b40-45bc-a8a2-6a0b894cbda2", 4);
    static readonly DEVPROPKEY K_Parent = new(G_REL, 8);
    static readonly DEVPROPKEY K_DrvDate = new(G_DRV, 2);
    static readonly DEVPROPKEY K_DrvVer = new(G_DRV, 3);
    static readonly DEVPROPKEY K_DrvDesc = new(G_DRV, 4);
    static readonly DEVPROPKEY K_DrvInf = new(G_DRV, 5);
    static readonly DEVPROPKEY K_DrvProvider = new(G_DRV, 9);
    static readonly DEVPROPKEY K_FirstInstall = new(G_TIME, 101);
    static readonly DEVPROPKEY K_LastArrival = new(G_TIME, 102);
    static readonly DEVPROPKEY K_LastRemoval = new(G_TIME, 103);

    static readonly Regex ComRx = new(@"\((COM\d+)\)", RegexOptions.IgnoreCase);
    static readonly Regex VidPidRx = new(@"VID_([0-9A-F]{4})[&+]PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
    // Icom style serial: IC-7610_12345678_A  (model _ serial _ port letter)
    public static readonly Regex RigSerialRx = new(@"^([A-Z0-9][A-Z0-9\-]{2,})_(\d{5,})_([A-Z])$", RegexOptions.IgnoreCase);

    readonly Dictionary<string, DevInfo?> cache = new(StringComparer.OrdinalIgnoreCase);

    public static List<string> ListIds(bool presentOnly)
    {
        uint flags = presentOnly ? CM_GETIDLIST_FILTER_PRESENT : 0;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (Native.CM_Get_Device_ID_List_SizeW(out uint len, null, flags) != CR_SUCCESS) return new();
            var buf = new char[len];
            int cr = Native.CM_Get_Device_ID_ListW(null, buf, len, flags);
            if (cr == CR_BUFFER_SMALL) continue;
            if (cr != CR_SUCCESS) return new();
            return new string(buf).Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.ToUpperInvariant()).Distinct().ToList();
        }
        return new();
    }

    static byte[]? Raw(uint dn, DEVPROPKEY key, out uint type)
    {
        uint size = 0;
        int cr = Native.CM_Get_DevNode_PropertyW(dn, ref key, out type, null, ref size, 0);
        if (cr != CR_BUFFER_SMALL || size == 0) return null;
        var buf = new byte[size];
        if (Native.CM_Get_DevNode_PropertyW(dn, ref key, out type, buf, ref size, 0) != CR_SUCCESS) return null;
        return buf;
    }

    static string Str(uint dn, DEVPROPKEY k)
    {
        var b = Raw(dn, k, out var t);
        if (b == null) return "";
        if (t == 0x12) return Encoding.Unicode.GetString(b).TrimEnd('\0').Trim();
        if (t == 0x2012) return string.Join("; ", StrList(b));
        return "";
    }

    static string[] StrList(byte[] b) =>
        Encoding.Unicode.GetString(b).Split('\0', StringSplitOptions.RemoveEmptyEntries);

    static string[] List(uint dn, DEVPROPKEY k)
    {
        var b = Raw(dn, k, out var t);
        return b != null && t == 0x2012 ? StrList(b) : Array.Empty<string>();
    }

    static DateTime? Time(uint dn, DEVPROPKEY k)
    {
        var b = Raw(dn, k, out var t);
        if (b == null || t != 0x10 || b.Length < 8) return null;
        long ft = BitConverter.ToInt64(b, 0);
        if (ft <= 0) return null;
        try { return DateTime.FromFileTimeUtc(ft).ToLocalTime(); } catch { return null; }
    }

    /// <summary>Full info for one device, present or remembered by Windows. Null if unknown.</summary>
    public DevInfo? Get(string id)
    {
        id = id.ToUpperInvariant();
        if (cache.TryGetValue(id, out var cached)) return cached;
        cache[id] = null; // guards against parent loops

        bool present = Native.CM_Locate_DevNodeW(out uint dn, id, 0) == CR_SUCCESS;
        if (!present && Native.CM_Locate_DevNodeW(out dn, id, 1) != CR_SUCCESS) return null;

        var d = new DevInfo { InstanceId = id, Present = present };
        d.Class = Str(dn, K_Class);
        d.Name = Str(dn, K_Friendly);
        if (d.Name == "") d.Name = Str(dn, K_Name);
        if (d.Name == "") d.Name = Str(dn, K_DeviceDesc);
        d.BusDesc = Str(dn, K_Bus);
        d.Manufacturer = Str(dn, K_Mfg);
        d.Parent = Str(dn, K_Parent).ToUpperInvariant();
        d.HardwareIds = List(dn, K_HardwareIds);
        d.LocationInfo = Str(dn, K_LocationInfo);
        d.DriverProvider = Str(dn, K_DrvProvider);
        d.DriverVersion = Str(dn, K_DrvVer);
        d.DriverDesc = Str(dn, K_DrvDesc);
        d.DriverInf = Str(dn, K_DrvInf);
        d.DriverDate = Time(dn, K_DrvDate);
        d.FirstInstall = Time(dn, K_FirstInstall);
        d.LastArrival = Time(dn, K_LastArrival);
        d.LastRemoval = Time(dn, K_LastRemoval);
        if (present && Native.CM_Get_DevNode_Status(out uint st, out uint prob, dn, 0) == CR_SUCCESS && (st & DN_HAS_PROBLEM) != 0)
            d.Problem = prob;

        var m = ComRx.Match(d.Name);
        if (m.Success) d.Com = m.Groups[1].Value.ToUpperInvariant();
        else if (d.Class.Equals("Ports", StringComparison.OrdinalIgnoreCase)) d.Com = ReadPortName(id);
        if (id.StartsWith(@"COM0COM\PORT\CNC", StringComparison.OrdinalIgnoreCase))
        {
            var leaf = id[(id.LastIndexOf('\\') + 1)..];               // CNCA0
            d.Com = ReadCom0comPort(leaf);
            var other = (leaf[3] == 'A' ? "CNCB" : "CNCA") + leaf[4..];
            d.PairCom = ReadCom0comPort(other);
        }

        cache[id] = d;

        // Walk up to the physical USB device and its hub.
        string cur = id;
        for (int i = 0; i < 8 && cur != ""; i++)
        {
            if (cur.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) && !cur.Contains("&MI_"))
            {
                d.UsbNode = cur;
                break;
            }
            var p = cur == id ? d : Get(cur);
            if (p == null || p.Parent == "") break;
            d.ParentChain.Add(p.Parent);
            cur = p.Parent;
        }
        if (d.UsbNode != "")
        {
            var node = d.UsbNode == id ? d : Get(d.UsbNode);
            d.Hub = node?.Parent ?? "";
            var seg = d.UsbNode[(d.UsbNode.LastIndexOf('\\') + 1)..];
            if (!seg.Contains('&')) d.Serial = seg;
        }
        var vm = VidPidRx.Match(d.UsbNode != "" ? d.UsbNode : id);
        if (vm.Success) d.VidPid = $"{vm.Groups[1].Value}:{vm.Groups[2].Value}".ToUpperInvariant();

        d.Kind = KindOf(d);
        return d;
    }

    static string ReadPortName(string id)
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{id}\Device Parameters");
            return (k?.GetValue("PortName") as string)?.ToUpperInvariant() ?? "";
        }
        catch { return ""; }
    }

    static string ReadCom0comPort(string leaf)
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\com0com\Parameters\{leaf}");
            var v = (k?.GetValue("PortName") as string)?.ToUpperInvariant() ?? "";
            return v.StartsWith("COM") ? v : "";
        }
        catch { return ""; }
    }

    static string KindOf(DevInfo d)
    {
        string c = d.Class;
        if (c.Equals("Ports", StringComparison.OrdinalIgnoreCase))
            return d.InstanceId.StartsWith("BTHENUM", StringComparison.OrdinalIgnoreCase) ? "Bluetooth COM" : "COM port";
        if (d.InstanceId.StartsWith(@"COM0COM\PORT", StringComparison.OrdinalIgnoreCase)) return "Virtual COM";
        if (IsIcomIq(d)) return "I/Q output";
        if (d.IsAudioInput) return "Audio input";
        if (d.IsAudioOutput) return "Audio output";
        if (c.Equals("Modem", StringComparison.OrdinalIgnoreCase)) return "Modem";
        if (c.Contains("libusb", StringComparison.OrdinalIgnoreCase) || c.Equals("USBDevice", StringComparison.OrdinalIgnoreCase)) return "USB (WinUSB/libusb)";
        if (c.Equals("Camera", StringComparison.OrdinalIgnoreCase) || c.Equals("Image", StringComparison.OrdinalIgnoreCase)) return "Camera";
        if (c.Equals("HIDClass", StringComparison.OrdinalIgnoreCase)) return "HID";
        if (c.Equals("Net", StringComparison.OrdinalIgnoreCase)) return "Network";
        if (c.Equals("DiskDrive", StringComparison.OrdinalIgnoreCase)) return "Drive";
        if (c == "") return "Unknown (no driver)";
        return c;
    }

    static readonly HashSet<string> AlwaysClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Ports", "Modem", "AudioEndpoint", "USBDevice", "libusbK USB Devices", "libusb-win32 devices", "Image", "Camera"
    };

    static readonly HashSet<string> NeverClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "USB", "System", "SoftwareDevice", "Volume", "VolumeSnapshot", "Keyboard", "Mouse", "MEDIA", "Biometric", "Bluetooth", "Display", "Monitor"
    };

    /// <summary>Is this a device the shack cares about (COM ports, audio, programming / SDR / DFU gadgets)?</summary>
    /// <summary>An Icom radio's I/Q stream port (IC-7610 / IC-9700 style): a raw USB 3 device, not a COM port.</summary>
    public static bool IsIcomIq(DevInfo d) =>
        d.InstanceId.Contains("VID_0C26", StringComparison.OrdinalIgnoreCase)
        && (d.Name.Contains("I/Q", StringComparison.OrdinalIgnoreCase) || d.Name.Contains("FIFO Bridge", StringComparison.OrdinalIgnoreCase)); // with or without Icom's driver

    public static bool IsRigDevice(DevInfo d)
    {
        if (IsIcomIq(d)) return true;
        bool usbRoot = d.InstanceId.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) && !d.InstanceId.Contains("&MI_");
        bool usbAny = d.InstanceId.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase);
        if (AlwaysClasses.Contains(d.Class)) return true;
        if (d.InstanceId.StartsWith(@"COM0COM\PORT\", StringComparison.OrdinalIgnoreCase)) return true;
        if (usbAny && (d.Problem != 0 || d.Class == "")) return true; // missing / broken driver: always worth a popup
        if (NeverClasses.Contains(d.Class)) return false;
        return usbRoot; // other USB gadgets: HID, drives, network adapters...
    }

    public static string ProblemText(uint code) => code switch
    {
        0 => "",
        1 => "not configured correctly (code 1)",
        10 => "device cannot start (code 10)",
        18 => "drivers need reinstalling (code 18)",
        22 => "disabled (code 22)",
        28 => "no driver installed (code 28)",
        31 => "driver failed to load (code 31)",
        39 => "driver corrupted or missing (code 39)",
        43 => "device reported a problem (code 43)",
        52 => "driver not signed (code 52)",
        _ => $"problem code {code}"
    };
}
