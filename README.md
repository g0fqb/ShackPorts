# ShackPorts

**What is plugged in where - for the radio shack.**

A small Windows tray app for anyone with a radio, a few USB leads and a growing pile of
COM ports and "USB Audio CODEC" devices. It tells you which COM port and which sound device
belongs to which radio, warns you when something changes, and helps put it right when a
driver goes wrong.

![Wiring diagram](docs/wiring.png)

*The Wiring tab: how each radio is reached, read from the programs' own settings. Amber marks the
things to check: here a logging program is set to the wrong end of a virtual pair, and two programs
are set to talk to the radio directly instead of going through Win4IcomSuite.*

![Devices tab](docs/devices.png)

## What it does

- **Knows your radios.** Radios that report their model and serial over USB (Icom, for
  example) are recognised automatically. Each radio's COM ports and its audio are grouped
  under its name, so "COM8" becomes "IC-7610 - CAT / CI-V" and "2- USB Audio CODEC" becomes
  "IC-9700 - RX audio".
- **Your own labels and notes.** Name anything else yourself: rotator, TNC, programming
  cable. The labels stay with the device, even when Windows renumbers it.
- **Pop-up when something is plugged in or removed.** It shows what the device is, which COM
  port or sound device it got, and warns you if the driver failed to start. Right-click a
  device and tick **Don't tell me about this device** to silence one that comes and goes a lot,
  such as a TV on HDMI. (With many handheld programming cables the USB chip is in the cable, so
  you get the pop-up when the cable is plugged in, not when the radio is switched on.)
- **"COM port lost" warning.** If a device that used to be a COM port is now on a different
  driver (for example after a firmware tool installed a generic USB driver), ShackPorts tells
  you which COM number disappeared. It also offers to put the old driver back.
- **Fix it panel.** Plain-English help for driver errors, and a list of the drivers Windows
  already has for the device, with the right one marked. This covers common
  problems such as old Prolific PL2303 cables that stop working on Windows 11.
- **Virtual COM port pairs, made easy.** A friendly front end for com0com: create, renumber,
  label and remove pairs (for example Win4IcomSuite on one end and JTDX or Log4OM on the other)
  without the command line.
- **Audio - who is using what.** Every sound device, the programs sending to it or
  recording from it, and a live level bar. While this tab is open ShackPorts listens to your
  radios' receive audio so the bars work with no other program running; nothing is recorded or
  transmitted, and it stops when you leave the tab. The audio is shared, so JTDX and WSJT-X keep
  working; if a program that needs the device all to itself cannot open it, switch to another
  tab. It also:
  - warns you if a radio is the Windows default output, because system sounds or a
    video call could then be transmitted. One click moves the default to another device;
  - reads your JTDX, WSJT-X and JS8Call setups (including extra copies started with
    `--rig-name`), shows which device each one uses, and warns you if one points at a device
    that is no longer there.
- **Wiring diagram.** One picture of the whole chain for each radio: the radio's USB port,
  the program that talks to it (e.g. Win4IcomSuite), each Aux/CAT port it shares and its tag,
  the virtual COM pair, and the program at the far end. The radio's audio is shown too.
  Mistakes are drawn in amber: a program on the wrong end of a pair, a pair end nobody
  uses, or a program bypassing the hub program. **Save picture...** keeps a copy for your notes.
- **Program messages (UDP / TCP).** Which numbered network ports JTDX, WSJT-X, JS8Call,
  GridTracker 2 and Log4OM 2 use to pass messages to each other: who sends, who listens, and
  which are open right now. It warns you when two programs are set to listen on the same port,
  or when messages go to a port nothing is listening on. It only looks: it opens no ports and
  changes no settings.
- **Knows what your programs are set to.** ShackPorts reads the saved settings of
  Win4IcomSuite, OmniRig, Log4OM, flrig, JTDX, WSJT-X and JS8Call, and shows next to each
  COM port which programs are set to use it. It warns you when:
  - two different programs are set to the same COM port (only one can have it open at a time);
  - one end of a virtual COM pair has no program set to use it. That usually means the other
    program is pointing at the wrong port.
  It only reads these settings and never changes them.
- **History and export.** A plug / unplug log and a CSV export of everything you have labelled.
- **Tells you about new versions.** A bar at the top of the window and one note by the clock,
  with a button to the download page. It never downloads or installs anything by itself.

![Program messages tab](docs/messages.png)

![Audio tab](docs/audio.png)

![Virtual COM port pairs](docs/com0com.png)

## Download and run

1. Download **ShackPorts.exe** from the [latest release](../../releases/latest).
2. Put it anywhere you like (for example `Documents\ShackPorts`) and run it. Nothing to install.
3. Windows may show **"Windows protected your PC"** because the program is not code-signed.
   Click **More info -> Run anyway**.

**To update:** right-click the tray icon, choose **Exit**, and replace the old `ShackPorts.exe`
with the new one. Your device names are kept.

ShackPorts lives by the clock (the system tray). On first run it sets itself to start with
Windows, quietly in the tray. Untick **Start with Windows** in its tray menu if you'd rather
it didn't.

**Needs:** Windows 10 or 11, 64-bit. No .NET install needed; it is all in the one file.
**Optional:** [com0com](https://sourceforge.net/projects/com0com/files/com0com/3.0.0.0/)
for virtual COM port pairs. Take the signed 3.0.0.0 download.

## Is it safe to leave running with my radios?

- It **never opens your COM ports**, so it cannot key a radio or upset Win4IcomSuite,
  JTDX or anything else that is using them.
- It only reads what Windows already knows about your devices. Anything that changes a driver
  or a com0com pair happens only when you click it, and Windows asks for administrator
  permission first.
- Changing the Windows default sound device also only happens when you click it.
- Your labels and history are kept in `%APPDATA%\ShackPorts\devices.json` and are never sent
  anywhere.
- Once a day it asks GitHub for the newest version number. As with any web request GitHub sees
  your internet address, but nothing about you or your devices is sent. Untick
  **Tell me about new versions** in the tray menu to stop it.

## Status

MSHV, fldigi and VarAC settings are not read yet: if you use them, an example of their settings
file in an issue would help.

Early days. It has been used in one shack so far (IC-7610, IC-9700, a rotator, com0com pairs,
VB-Audio cables). Reports and suggestions are welcome: please open an
[issue](../../issues), especially for radios or cables it does not recognise yet.

## Building from source

Install the [.NET 9 SDK](https://dotnet.microsoft.com/download), then:

```
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

## Credits

- Written by Pete Watts, G0FQB - [g0fqb.org](https://g0fqb.org). Built with
  [Claude](https://claude.ai) by Anthropic.
- Virtual COM ports use [com0com](https://sourceforge.net/projects/com0com/) by Vyacheslav
  Frolov. ShackPorts drives its setup program; it contains none of its code.
- The Prolific PL2303 advice points to the
  [PL2303 Legacy Updater](https://github.com/johnstevenson/pl2303-legacy) by John Stevenson.
- Not affiliated with Icom, Silicon Labs, Prolific, FTDI, VB-Audio or the authors of JTDX,
  WSJT-X or JS8Call. Product names belong to their owners.

## Licence

MIT - see [LICENSE](LICENSE).
