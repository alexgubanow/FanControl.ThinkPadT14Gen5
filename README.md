# FanControl.ThinkPadT14Gen5

[FanControl](https://github.com/Rem0o/FanControl.Releases) plugin for the **Intel ThinkPad T14 Gen 5** (machine types 21ML and 21MM). It adds the fan speed, the CPU temperature and a fan control.

> [!WARNING]
> **Work in progress.** Tested on one laptop. Sleep and longer everyday use are not proven yet, and there is no release. The plugin writes to the laptop's embedded controller (EC): use it at your own risk.

## Install

You need Windows 11, FanControl, a current [PawnIO](https://pawnio.eu) (`winget install namazso.PawnIO`) and the .NET SDK 10 or later.

Run as administrator:

```powershell
git clone https://github.com/alexgubanow/FanControl.ThinkPadT14Gen5
cd FanControl.ThinkPadT14Gen5
powershell -ExecutionPolicy Bypass -File .\verify.ps1
```

This builds and installs the plugin, tests it on your laptop for about 2 minutes, and turns fan control on only if everything passes. The fan gets loud for a few seconds. If FanControl is not in `Program Files (x86)`, add `-FanControlDir "D:\Apps\FanControl"`.

The test reads the EC as fast as it can while Windows reads battery and temperature from it, and fails if the battery disappears or a value is wrong. Then it runs the fan at full speed, kills the controlling process and checks that the fan goes back to auto.

**Turn control off:** delete `T14Fan.enable-control` from FanControl's `Plugins` folder and restart FanControl. The plugin then only reads.

**Uninstall:** exit FanControl and delete `FanControl.ThinkPadT14Gen5.dll`, `T14FanWatchdog.exe` and `T14Fan.enable-control` from the same folder.

To only build and run the simulated tests, use `build.ps1`.

## Fan levels

The fan has seven fixed levels, spread evenly over 0-99 %, and full speed at 100 %. 0 % is level 1: the plugin never switches the fan off. Firmware auto does stop it at times.

## When the firmware takes over

- at 92 °C, until the CPU is down to 82 °C
- when the display is off or the laptop sleeps
- when FanControl exits or the control is switched off
- when the temperature cannot be read, or the fan does not accept a level
- when FanControl crashes, or hangs for 10 seconds: `T14FanWatchdog.exe`, a separate process, does this. Killing the whole process tree kills it too; a fan left at a fixed level is released at the next start.

The plugin stays off on other machine types, or if level, temperature and RPM do not look plausible.

## How it reaches the EC

ThinkPads have two EC interfaces that take the same commands. Windows uses ports `0x62`/`0x66`, for battery status among other things. This plugin uses only the other one, `0x1600`/`0x1604`, so the two do not mix. coreboot [does the same](https://github.com/coreboot/coreboot/blob/main/src/mainboard/lenovo/x230/smihandler.c) on older ThinkPads. Whether Lenovo's own software or firmware also uses it is not known.

Registers, from the DSDT of 21MMS42N00 with BIOS N47ET32W (1.21):

| Offset | DSDT name | Meaning |
|---|---|---|
| `0x2F` | `HFSP` | Fan level: `0x01`-`0x07` fixed, `0x40` full speed, bit 7 auto (normally `0x80`) |
| `0x78` | `TMP0` | CPU temperature in °C |
| `0x84`, `0x85` | `HSPD` | Fan RPM, 16-bit little endian |

## Code

| Folder | Content |
|---|---|
| `shared` | EC access and registers, compiled into every program |
| `plugin` | The FanControl plugin |
| `watchdog` | Restores auto if FanControl dies |
| `verify` | The hardware test |
| `test` | Tests against a simulated EC |

`FanControl.Plugins.dll` comes from your FanControl installation, because its licence does not allow redistribution.

## Licence

MIT, see [LICENSE](LICENSE). `third_party/LpcThinkpadEC.bin` is the unmodified signed module from [PawnIO.Modules 0.2.12](https://github.com/namazso/PawnIO.Modules/releases/tag/0.2.12), under [LGPL-2.1](third_party/LpcThinkpadEC.LICENSE.txt) ([source](https://github.com/namazso/PawnIO.Modules/blob/0.2.12/LpcThinkpadEC.p)). It is embedded in the binaries.

Not affiliated with Lenovo, FanControl or PawnIO.
