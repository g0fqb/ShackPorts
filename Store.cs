using System.Text.Json;

namespace ShackPorts;

public sealed class DeviceRecord
{
    public string InstanceId { get; set; } = "";
    public string Box { get; set; } = "";       // the physical thing: "IC-7610", "Anytone cable"
    public string Role { get; set; } = "";      // what this entry is for: "CI-V / CAT", "RX audio"
    public string Notes { get; set; } = "";
    public bool UserLabelled { get; set; }
    /// <summary>No plug/unplug pop-ups or history for this device (a lost COM port is still reported).</summary>
    public bool Muted { get; set; }

    public string LastName { get; set; } = "";
    public string LastCom { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Class { get; set; } = "";
    public string VidPid { get; set; } = "";
    public string Serial { get; set; } = "";
    public string Hub { get; set; } = "";
    public string Driver { get; set; } = "";
    public string DriverVersion { get; set; } = "";
    public uint Problem { get; set; }

    // The driver this device had while it was a working COM port (to put back after Zadig etc.)
    public string ComDriver { get; set; } = "";
    public string ComDriverVersion { get; set; } = "";
    public string ComDriverInf { get; set; } = "";

    /// <summary>Was a COM port, now on some other driver (WinUSB / libusb via Zadig...), so its COM number is gone.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool LostCom => ComDriver != "" && Kind != "" && Kind != "COM port";
    public bool Present { get; set; }

    public DateTime? FirstSeen { get; set; }
    public DateTime? LastConnected { get; set; }
    public DateTime? LastDisconnected { get; set; }

    public string Display =>
        Box != "" ? (Role != "" ? $"{Box} – {Role}" : Box)
                  : (Role != "" ? Role : LastName);

    /// <summary>The name a program shows: COM number for ports, Windows name for audio.</summary>
    public string Address => LastCom != "" ? LastCom : (Kind.StartsWith("Audio") ? LastName : "");
}

public sealed class EventRecord
{
    public DateTime Time { get; set; }
    public string Action { get; set; } = "";
    public string InstanceId { get; set; } = "";
    public string Description { get; set; } = "";
    public string Address { get; set; } = "";
}

public sealed class AppSettings
{
    public bool PopupKnown { get; set; } = true;
    public bool PopupRemoval { get; set; } = true;
    public int PopupSeconds { get; set; } = 12;
    public bool FirstRunDone { get; set; }
    /// <summary>Ask GitHub every few hours whether there is a newer version.</summary>
    public bool CheckUpdates { get; set; } = true;
    /// <summary>The newest version the user has been told about by the clock, so it is said once only.</summary>
    public string ToldVersion { get; set; } = "";
    /// <summary>Programs the user told ShackPorts to leave out (e.g. one that is installed but not used).</summary>
    public List<string> IgnoredPrograms { get; set; } = new();
}

public sealed class StoreData
{
    public Dictionary<string, DeviceRecord> Devices { get; set; } = new();
    public List<EventRecord> Events { get; set; } = new();
    public AppSettings Settings { get; set; } = new();
}

public sealed class Store
{
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ShackPorts");
    static string FilePath => Path.Combine(Folder, "devices.json");
    static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    public StoreData Data { get; private set; } = new();

    public void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Data = JsonSerializer.Deserialize<StoreData>(File.ReadAllText(FilePath), Opts) ?? new();
        }
        catch (Exception ex)
        {
            // keep the damaged file for inspection, start fresh
            try { File.Copy(FilePath, FilePath + $".bad-{DateTime.Now:yyyyMMdd-HHmmss}", true); } catch { }
            MessageBox.Show($"Could not read the device list ({ex.Message}). A copy was kept and a new list started.", "ShackPorts");
            Data = new();
        }
        // normalise keys
        Data.Devices = Data.Devices.Values
            .GroupBy(r => r.InstanceId.ToUpperInvariant())
            .ToDictionary(g => g.Key, g => { var r = g.First(); r.InstanceId = g.Key; return r; });
    }

    /// <summary>Set by the diagnostic modes: a second copy must not write over the running copy's file.</summary>
    public static bool ReadOnly;

    public void Save()
    {
        if (ReadOnly) return;
        Directory.CreateDirectory(Folder);
        if (Data.Events.Count > 5000) Data.Events.RemoveRange(0, Data.Events.Count - 5000);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Data, Opts));
        if (File.Exists(FilePath)) File.Copy(FilePath, FilePath + ".bak", true);
        File.Move(tmp, FilePath, true);
    }
}
