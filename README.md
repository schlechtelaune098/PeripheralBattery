# PeripheralBattery

[Download PeripheralBattery.exe](https://github.com/schlechtelaune098/PeripheralBattery/releases/latest/download/PeripheralBattery.exe) · [Releases](https://github.com/schlechtelaune098/PeripheralBattery/releases) · [Windows Build](https://github.com/schlechtelaune098/PeripheralBattery/actions/workflows/windows.yml)

Run the unsigned EXE on Windows. One tray icon shows the battery level, updated every minute.
Click it to refresh, switch between mice or exit. Blue means external power, `?` means no reading.
The app warns at 15%. No installer, admin rights or network connection required.

## Mouse support

The app checks USB IDs and HID interfaces, then asks each mouse for its battery level.
It shows one mouse per brand, preferring a USB cable over a receiver.

| Tested over wireless USB | Battery reading |
| --- | --- |
| Pulsar Feinmann F01 Noctua via LINK 2 (`3710:5504`) | Observed in **5% steps** (95% → 90%). The app displays the reported value unchanged. |
| Razer DeathAdder V3 Pro (`1532:00C3`) | Raw level from 0 to 255 converted to the nearest percent. |

Experimental: USB cables, other listed receivers, Pulsar X2/X3 CrazyLight, Razer Viper V3 Pro and Basilisk V3 Pro.
Bluetooth is unsupported. [Pulsar reference](https://github.com/packerlschupfer/pulsar-mouse-linux) · [Razer reference](https://github.com/xzeldon/razer-battery-report)

## Start with Windows

Press **Win + R**, open `shell:startup` and create a shortcut to the EXE without arguments.
Delete the shortcut to disable startup. Skip this step if you only use HASS.Agent.

## Optional HASS.Agent sensor

In [Custom sensors](https://hass-agent.com/sensors/custom/), use **Command (program)**, **Tray** only,
**Service** off and **Normal** (60 seconds by default). Adjust the path and click **Test**.

| Sensor | Command | Unit |
| --- | --- | --- |
| MausPC | `"C:\Apps\PeripheralBattery.exe" --percent` | % |
| MausPCStrom | `"C:\Apps\PeripheralBattery.exe" --status` | None |

With both brands connected, append `--pulsar` or `--razer` to each command to keep sensors separate.
For example, `--percent --razer` reads only Razer. Without a filter, the first responding mouse wins
(Pulsar first), independent of the tray selection. Use `--info` to list both readings.

### Mouse power source

`--status` returns `battery`, `external_power` (USB power or reported charging) or `unavailable`.
A missing reading produces no percentage. The tray app caches readings for up to 60 seconds.

## Build locally

In PowerShell on Windows with .NET Framework 4.8, run

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /out:PeripheralBattery.exe App.cs Hid.cs Pulsar.cs Razer.cs
```
