## New Features

- **A new installer that keeps JoinFS up to date.** Setup asks whether to install JoinFS just for you or for everyone on this PC, and shows the license to accept. It removes the older JoinFS for you and keeps your settings. If needed, it also installs Microsoft .NET 10. From now on, JoinFS tells you when a new version is out and downloads it. Click "Install" and JoinFS closes, updates itself and starts again.

- **Read the ATIS in the chat.** Type `.atis LSZH` to read the frequency, information letter and text of the ATIS at an airport, or `.atis` to see which ATIS stations are in your session. The controller, you and the hub or relay in between all need this version; otherwise you may see "no ATIS text received".
- **ATIS on the hub's webhook.** A CONSOLE hub started with `--comswebhookuri` now also sends the session's ATIS stations, with their frequency and text, and says when one goes offline, for example to a tool that opens a voice channel for each ATIS frequency. **If you receive this webhook:** the ATIS stations come in `comsupdate` bodies of their own, as entries with `"online"` and `"text"` and without `"nickname"` and `"com2"`, so skip the entries with `"online"` if you only want the pilots' COM frequencies. The hub must run this version, and so must the hubs and relays between it and the controller. `Old-Readme.txt` in the CONSOLE package describes both bodies.

## Bug Fixes

- **Other aircraft move properly on the ground.** Since 26.8, other pilots' aircraft could bounce on the tarmac, move in steps on a sloping runway, and stay stuck to the runway for some seconds after take-off. Tail-draggers sometimes sat level instead of on their tail wheel. JoinFS now shows the wheels as high above your ground as the other pilot's wheels are above theirs, so taxiing, take-off and landing look the way they are flown. Helicopters on buildings and platforms stay where they are. This applies to MSFS, FSX and P3D; X-Plane will follow.
- **No more jerk every 2 seconds.** When the simulator ignored a cockpit setting that JoinFS wrote to another pilot's aircraft, JoinFS wrote it again every 2 seconds, and the aircraft could jerk each time. JoinFS now stops after 3 tries, until the other pilot changes that setting, and notes in the log which setting the simulator ignored.


## Limitations

The `FSX` and `P3D` variants are built for the x86 (32bit) architecture. Since the Microsoft.ML package does not currently offer a x86 variant, the AI-enchanced model matching is not included for `FSX` or `P3D`.

## Known Issues

- The installer is not signed yet, so Windows may show "Windows protected your PC" when you start it. Click "More info", then "Run anyway".

## Installation

Please follow the instructions for your simulator.

### .NET 10

JoinFS now needs Microsoft .NET 10 instead of .NET 8. .NET is free software from Microsoft that JoinFS runs on. Microsoft stopped supporting .NET 8 in November 2026, so it no longer gets security fixes. .NET 10 is supported until November 2028. The installer downloads .NET 10 from Microsoft and installs it if it is missing, so most users have nothing to do. You can keep .NET 8 if other programs use it: it does no harm, but JoinFS no longer needs it.

### Upgrading

This time, download the installer yourself: JoinFS 26.8 and earlier can't update themselves. From 26.9 on, JoinFS offers each new version on its own.

When you upgrade, the installer removes JoinFS 25.x to 26.8 first, and your settings are kept. It also removes JoinFS 3.2.x for MSFS2024, MSFS2020 and P3D. For FSX and XPLANE, please uninstall a `3.2.x` version before installing the new one.

### MSFS2024 or MSFS2020

Download the installer corresponding to your simulator version (`JoinFS-FS2024-Setup-26.9.exe` or `JoinFS-FS2020-Setup-26.9.exe`) and run it.

### FSX or P3D

Download the installer corresponding to your simulator version (`JoinFS-FSX-Setup-26.9.exe` or `JoinFS-P3D-Setup-26.9.exe`) and run it.

Please make sure that you have the SimConnect SDK installed for your simulator version.

### XPLANE

Download the installer (`JoinFS-XPLANE-Setup-26.9.exe`) and run it.

If you are installing JoinFS for the first time, start JoinFS before starting XPLANE. From JoinFS install the plugin into XPLANE using the "Install XPLANE Plugin" button in the settings dialog.

### CONSOLE

The `CONSOLE` variant is available for `x64` and `ARM64` architectures. It does not update itself.

Please make sure that you have the .NET 10.0 runtime installed: the .NET 8 runtime that earlier versions used is no longer enough, and there is no installer to add it for you. You can download it from the [.NET download page](https://dotnet.microsoft.com/en-us/download/dotnet/10.0).

Download the ZIP file for your architecture (`JoinFS-CONSOLE-x64-26.9.zip` or `JoinFS-CONSOLE-ARM64-26.9.zip`) and extract it to a folder of your choice. Follow the instructions in the `Old-Readme.txt` file.
