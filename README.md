# PeripheralBattery

A small Windows tray app that shows the battery percentage of a wireless mouse.
Works locally. No installer, background service or network connection required.

## Download and run

[Download PeripheralBattery.exe for Windows](https://github.com/schlechtelaune098/PeripheralBattery/releases/latest/download/PeripheralBattery.exe)
from the [latest release](https://github.com/schlechtelaune098/PeripheralBattery/releases/latest).
The app is in English and the executable is unsigned.

Open **PeripheralBattery.exe**. Click its tray icon to see battery voltage, refresh or quit.
The app checks once a minute and warns at 15%. Blue indicates external power.
A question mark means no current reading. Wake the mouse and click **Refresh now**.

## Start with Windows

To see the tray icon and receive low battery warnings whenever you sign in, add a
[Windows startup shortcut](https://support.microsoft.com/en-us/windows/experience/startup-boot/configure-startup-applications-in-windows)
for your account. No administrator rights are needed.

1. Keep `PeripheralBattery.exe` in a permanent folder.
2. Press **Win + R**, enter `shell:startup` and press **Enter**.
3. Right-click an empty area in the folder and choose **New → Shortcut**.
4. Browse to `PeripheralBattery.exe`, leave out any command-line arguments and select **Next → Finish**.

Double-click the shortcut to test it. To stop automatic startup, delete only the shortcut from `shell:startup`.

**Using only Home Assistant?** Skip the shortcut. [HASS.Agent](#optional-hassagent-sensor)
runs the battery command on demand while its tray app is running.

## Build locally

[Windows Build](https://github.com/schlechtelaune098/PeripheralBattery/actions/workflows/windows.yml)
compiles the app and runs the battery tests on each push. For a test build, sign in
to GitHub and download **PeripheralBattery-Windows** under **Artifacts** on a successful run.

Run this in PowerShell from the project folder on Windows with .NET Framework 4.8.

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /out:PeripheralBattery.exe App.cs Pulsar.cs
```

## Mouse support

The first responding mouse is used, with USB cables checked before receivers.

| Pulsar mouse | Tested | Experimental |
| --- | --- | --- |
| Feinmann F01 Noctua | LINK 2 receiver | USB cable |
| X2 CrazyLight | – | USB cable and 8K receiver |
| X3 LHD CrazyLight Medium | – | USB cable and shared 8K receiver |

Experimental entries are based on [documented USB IDs and protocol support](https://github.com/packerlschupfer/pulsar-mouse-linux).
Only status and battery queries are sent. Other brands and keyboards are currently unsupported.

## Optional HASS.Agent sensor

In [Custom sensors](https://hass-agent.com/sensors/custom/), choose **Command (program)**,
profile **Normal** and unit **%**. Enable **Tray** and leave **Service (Svc)** unchecked
to run the command as your signed-in user. Adjust the example path to your copy.

```text
"C:\Apps\PeripheralBattery.exe" --percent
```

Use **Test** to check for a single number. A failed query returns exit code 1 without a number.

### Mouse power source

Keep the existing `MausPC` sensor (`--percent`) unchanged. Add `MausPCStrom` as a separate
**Command (program)** text sensor. Leave the unit blank, enable **Tray** only and select
**Normal** ([60 seconds by default](https://hass-agent.com/sensors/profiles/), shared by all sensors on this profile).

```text
"C:\Apps\PeripheralBattery.exe" --status
```

| State | Meaning |
| --- | --- |
| `battery` | Running on battery |
| `external_power` | Power cable connected, even if the battery is full |
| `unavailable` | Mouse unreachable or no valid reading |

While the PeripheralBattery tray app is running, both commands reuse readings for up to 60 seconds.
