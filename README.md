# FanControl.ThinkPadT14Gen5

> [!CAUTION]
> **Work in progress. Do not install this.** It conflicts with Windows on the laptop's embedded controller (EC), and that is not solved. There is no release.
>
> - Windows and this plugin use the same EC ports, and Windows' ACPI driver cannot be locked out. On the test machine, Windows logged ACPI event 15 ("The embedded controller (EC) returned data when none was requested") within seconds of the plugin's first reads. That version only read registers.
> - On the evening it was developed, Windows stopped detecting the battery while the plugin was probably running. The battery came back later. The cause is not proven, but the plugin is the main suspect.
> - In a simulation, badly timed collisions gave Windows wrong values and sent bytes to the wrong EC registers, even when the plugin was only reading.
>
> Already installed it? Exit FanControl, delete `FanControl.ThinkPadT14Gen5.dll` and `T14FanWatchdog.exe` from FanControl's `Plugins` folder, then shut the laptop down fully.

[FanControl](https://github.com/Rem0o/FanControl.Releases) plugin for the **Intel ThinkPad T14 Gen 5** (machine types 21ML and 21MM). It adds:

- fan speed (RPM)
- the embedded controller's CPU temperature
- a fan control: levels 1-7, and full speed at 100 %

It talks to the embedded controller (EC) through [PawnIO](https://pawnio.eu) and its signed `LpcACPIEC` module.

It writes to the EC and has been run on one machine: 21MMS42N00, Core Ultra 5 125H, BIOS N47ET32W (1.21). It stays off on other machine types. Do not remove that check without verifying the registers in your own DSDT.

## Build and install (development only)

Needs Windows 11, FanControl, PawnIO and the .NET SDK 10 or later. `FanControl.Plugins.dll` is taken from your FanControl installation because its licence does not allow redistribution.

```powershell
.\build.ps1            # test and build into dist\
.\build.ps1 -Install   # the same, then copy to FanControl\Plugins (as administrator, FanControl closed)
```

If FanControl is installed elsewhere, add `-FanControlDir "D:\Apps\FanControl"`. If scripts are blocked, run `powershell -ExecutionPolicy Bypass -File .\build.ps1`.

## When the firmware takes over again

The plugin sets the fan back to firmware auto:

- at 92 °C, until the CPU is down to 82 °C
- on sleep, on exit and when the control is switched off
- when the temperature cannot be read, or writes to the fan level do not stick
- when `T14FanWatchdog.exe` is not running

The watchdog is a separate process that restores auto if FanControl crashes, or hangs for 10 seconds. To test it, set the control to 100 %, run `Stop-Process -Name FanControl -Force` as administrator, and listen for the fan slowing down.

The fan is never switched off by the plugin: 0 % is level 1.

## Known limits

- **Unsolved: EC collisions with Windows.** Windows' ACPI driver uses the same ports and ignores the `Access_EC` mutex, so either side can get wrong data or write to the wrong register. The plugin makes about five EC reads a second. Polling less often would lower the odds, not remove the problem.
- No Lenovo or WMI interface for a custom fan curve was found in this machine's firmware tables.
- Killing the whole process tree also kills the watchdog. Start FanControl again and switch the control on and off.
- The firmware changes the fan level itself in some cooling modes. The plugin reapplies your setting on the next update.

## Registers

From the DSDT of the machine above. EC ports are `0x62` (data) and `0x66` (command).

| Offset | DSDT name | Meaning |
|---|---|---|
| `0x2F` | `HFSP` | Fan level: `0x01`-`0x07` fixed, `0x40` full speed, bit 7 auto (normally `0x80`) |
| `0x78` | `TMP0` | CPU temperature in °C, used by the ACPI thermal zone |
| `0x84`, `0x85` | `HSPD` | Fan RPM, 16-bit little endian |

## Third-party files

`third_party/LpcACPIEC.bin` is the unmodified signed module from [PawnIO.Modules 0.2.11](https://github.com/namazso/PawnIO.Modules/releases/tag/0.2.11), licensed under LGPL-2.1 ([text](third_party/LpcACPIEC.LICENSE.txt), [source](https://github.com/namazso/PawnIO.Modules/blob/0.2.11/LpcACPIEC.p)). It is embedded in both binaries.

Not affiliated with Lenovo, FanControl or PawnIO.
