# FanControl.ThinkPadT14Gen5

[FanControl](https://github.com/Rem0o/FanControl.Releases) plugin for the **Intel ThinkPad T14 Gen 5** (machine types 21ML and 21MM): fan speed, CPU temperature and fan control through the embedded controller (EC).

> [!WARNING]
> **Work in progress, tested on one laptop.** Version 0.3 passed the hardware test below, but sleep and longer everyday use are not proven yet. There is no release. It is read-only until the test has passed on your machine. Do not use 0.2.x, see below.

## Which EC interface

ThinkPads expose the EC on two port pairs:

| Ports | Used by |
|---|---|
| `0x62` / `0x66` | Windows' ACPI driver, including battery status |
| `0x1600` / `0x1604` | A separate ThinkPad window that takes the same commands |

**Up to 0.2.1 this plugin used `0x62`/`0x66`.** That was a mistake: Windows does not share those ports, so transactions could mix. The test laptop logged ACPI event 15 ("The embedded controller (EC) returned data when none was requested") at the plugin's first reads, and later lost sight of its battery for a while. The battery fault was not proven to come from the plugin.

**Since 0.3 it uses only `0x1600`/`0x1604`,** through PawnIO's signed `LpcThinkpadEC` module, with no fallback to the old pair. [coreboot](https://github.com/coreboot/coreboot/blob/main/src/mainboard/lenovo/x230/smihandler.c) uses this window on ThinkPads "to prevent races with userspace", and [TPFanCtrl2](https://github.com/Shuzhengz/TPFanCtrl2) tries it first. This laptop's DSDT reserves the port range.

Test result on 21MMS42N00 (25 Dec 2026, `verify.ps1`): about 492,000 register reads through the window with none bad, while Windows read the battery 8,636 times without a dropout or an implausible value. After the controlling process was killed at full speed, the watchdog restored firmware auto in 0.2 s.

An earlier run, started with the fan stopped, had 1,739 bad rounds out of 225,795. The cause is not confirmed; implausible RPM values while the fan spins up are the best guess.

Still open: sleep, longer use, and whether Lenovo's own software or firmware uses the window too.

## Build and install

Needs Windows 11, FanControl, an up-to-date PawnIO and the .NET SDK 10 or later. `FanControl.Plugins.dll` is taken from your FanControl installation because its licence does not allow redistribution.

```powershell
.\build.ps1            # test and build into dist\
.\build.ps1 -Install   # the same, then copy to FanControl\Plugins (as administrator, FanControl closed)
```

If FanControl is installed elsewhere, add `-FanControlDir "D:\Apps\FanControl"`. If scripts are blocked, run `powershell -ExecutionPolicy Bypass -File .\build.ps1`.

## Test and enable control

The plugin is read-only until it has been tested on your laptop: the control card is there but does nothing. This builds, installs and tests it, and enables control only if everything passes (as administrator, about 2 minutes):

```powershell
powershell -ExecutionPolicy Bypass -File .\verify.ps1
```

It reads the EC window as fast as it can while Windows keeps reading battery and temperature from the same EC, and fails if the battery disappears, a value is implausible or Windows logs an EC error. Then it runs the fan at full speed, kills the controlling process and checks that the watchdog restores firmware auto.

Control is enabled by the file `T14Fan.enable-control` next to the plugin DLL. Delete it and restart FanControl to go back to read-only.

## Safeguards

At start the plugin checks the machine type and that level, temperature and RPM look plausible. Otherwise it stays off.

With control enabled, the fan goes back to firmware auto:

- at 92 °C, until the CPU is down to 82 °C
- on sleep, on exit and when the control is switched off
- when the temperature cannot be read, or writes to the fan level do not stick
- when `T14FanWatchdog.exe` is not running

The watchdog is a separate process that restores auto if FanControl crashes, or hangs for 10 seconds. Killing the whole process tree kills it too.

Fan levels are 1-7, and full speed at 100 %. 0 % is level 1: the plugin never switches the fan off.

## Registers

From the DSDT of 21MMS42N00, BIOS N47ET32W (1.21).

| Offset | DSDT name | Meaning |
|---|---|---|
| `0x2F` | `HFSP` | Fan level: `0x01`-`0x07` fixed, `0x40` full speed, bit 7 auto (normally `0x80`) |
| `0x78` | `TMP0` | CPU temperature in °C, used by the ACPI thermal zone |
| `0x84`, `0x85` | `HSPD` | Fan RPM, 16-bit little endian |

## Third-party files

`third_party/LpcThinkpadEC.bin` is the unmodified signed module from [PawnIO.Modules 0.2.12](https://github.com/namazso/PawnIO.Modules/releases/tag/0.2.12), licensed under LGPL-2.1 ([text](third_party/LpcThinkpadEC.LICENSE.txt), [source](https://github.com/namazso/PawnIO.Modules/blob/0.2.12/LpcThinkpadEC.p)). It is embedded in both binaries.

Not affiliated with Lenovo, FanControl or PawnIO.
