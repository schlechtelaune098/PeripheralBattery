# PeripheralBattery

A small Windows tray app that shows the battery percentage of a wireless mouse.
Works locally. No installer, background service or network connection required.

## Run

Build from the project folder in PowerShell on Windows with .NET Framework 4.8.

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /out:PeripheralBattery.exe App.cs Pulsar.cs
```

Open **PeripheralBattery.exe**. Click its tray icon to see battery voltage, refresh or quit.
The app checks once a minute and warns at 15%. Blue indicates external power.
A question mark means no current reading. Wake the mouse and click **Jetzt aktualisieren**.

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
**Tray**, **Normal** and unit **%**. Adjust the example path to your copy.

```text
"C:\Apps\PeripheralBattery.exe" --percent
```

Use **Test** to check for a single number. A failed query returns exit code 1 without a number.
Use `--status` without a unit for `battery`, `external_power` or `unavailable`.
While the tray is running, both commands reuse readings for up to 60 seconds.
