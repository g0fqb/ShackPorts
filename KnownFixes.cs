namespace ShackPorts;

public sealed record FixLink(string Text, string Url);

public sealed record FixAdvice(string Title, string Explanation, List<FixLink> Links, Func<DriverChoice, bool>? Recommended = null);

/// <summary>Plain-English advice for chips and error codes common in the shack.</summary>
static class KnownFixes
{
    static readonly FixLink Pl2303Legacy = new("PL2303 Legacy Updater (download)", "https://github.com/johnstevenson/pl2303-legacy/releases");
    static readonly FixLink Pl2303Fork = new("Windows 11 notes for it (polachp fork)", "https://github.com/polachp/pl2303-legacy-w11");

    /// <summary>Advice for this device, or null when nothing specific is known.</summary>
    public static FixAdvice? For(DeviceRecord r)
    {
        string vid = r.VidPid.Length >= 4 ? r.VidPid[..4] : "";
        string vp = r.VidPid;

        if (vid == "067B")
            return new FixAdvice(
                "Prolific PL2303 cable",
                "Prolific's newer drivers (3.4 onwards, including 3.9 that Windows Update installs) refuse the older PL2303 HXA/XA " +
                "chips and the many copies of them, with error code 10 and \u201CPHASED OUT\u201D or \u201CPlease contact your supplier\u201D " +
                "in Device Manager. Most cheap programming cables use these chips.\n\n" +
                "Fix: install an older Prolific driver once with PL2303 Legacy Updater (free). After that the older driver stays on this PC, " +
                "and when Windows Update swaps it again this window lists it below, so you can pick it with one click.",
                new() { Pl2303Legacy, Pl2303Fork },
                d => d.Provider.Contains("Prolific", StringComparison.OrdinalIgnoreCase) && d.RawVersion < (3UL << 48 | 9UL << 32));

        if (vid == "1A86")
            return new FixAdvice("WCH CH340 / CH341 cable",
                "Windows normally finds this driver itself. If it shows no driver, install WCH's CH341SER driver. " +
                "These cables have no serial number, so each USB socket gives them a different COM number: keep each cable in the same socket.",
                new() { new("WCH CH341SER driver", "https://www.wch-ic.com/downloads/CH341SER_EXE.html") });

        if (vid == "10C4")
            return new FixAdvice("Silicon Labs CP210x (Icom radios, many interfaces)",
                "Uses the Silicon Labs CP210x driver. Icom radios also need it for their USB COM ports.",
                new() { new("Silicon Labs CP210x VCP drivers", "https://www.silabs.com/developer-tools/usb-to-uart-bridge-vcp-drivers"),
                        new("Icom USB driver page", "https://www.icomjapan.com/support/firmware_driver/") });

        if (vp == "0403:0000")
            return new FixAdvice("FTDI copy with its USB ID wiped",
                "USB ID 0403:0000 means an FTDI copy chip that FTDI's 2014 driver deliberately set to zero. Windows can no longer match a driver. " +
                "FTDI's FT_Prog tool can write the ID 6001 back; after that the normal driver works.",
                new() { new("FTDI FT_Prog", "https://ftdichip.com/utilities/#ft_prog") });

        if (vid == "0403")
            return new FixAdvice("FTDI cable / interface",
                "Uses FTDI's VCP driver (Windows Update usually supplies it).",
                new() { new("FTDI VCP drivers", "https://ftdichip.com/drivers/vcp-drivers/") });

        if (vp == "0483:DF11")
            return new FixAdvice("STM32 in firmware-update (DFU) mode",
                "The radio or gadget is in firmware-update mode. Use the maker's update program, which normally installs its own driver. " +
                "Only if it tells you to: Zadig can attach the WinUSB driver.",
                new() { new("Zadig (WinUSB installer)", "https://zadig.akeo.ie/") });

        if (vid == "08BB")
            return new FixAdvice("Radio audio (TI USB Audio CODEC)",
                "Uses Windows' own audio driver, so there is nothing to download. If it shows a problem, restart the device or turn the radio off and on.",
                new());

        return null;
    }

    /// <summary>Generic advice per Device Manager error code.</summary>
    public static string ForCode(uint code) => code switch
    {
        0 => "Windows reports this device as working.",
        10 => "The device or its driver failed to start. Try \u201CRestart device\u201D, then an older driver from the list below.",
        22 => "The device is disabled. Use \u201CEnable device\u201D.",
        28 => "No driver is installed. Pick one below if Windows already has one, or download one from the links and use \u201CInstall from .inf\u201D.",
        31 or 39 or 18 or 1 => "The driver is damaged or did not load. Choose a driver from the list below, or reinstall it from the maker's download.",
        43 => "The device reported a fault. Unplug it and plug it in again, try another socket or a powered hub, then use \u201CRestart device\u201D.",
        52 => "Windows blocked the driver because it is not signed. Get a signed version from the maker.",
        _ => $"Windows error code {code}. Try \u201CRestart device\u201D, then another driver from the list below."
    };
}
