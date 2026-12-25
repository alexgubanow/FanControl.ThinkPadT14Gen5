# Changelog

No version has been released. All testing was done on one 21MMS42N00.

## 0.3.2

- Log the hand-back at the moment the display turns off or the laptop sleeps, so it can be checked afterwards.

## 0.3.1

- Fix: hand the fan back when the display turns off, not only on the suspend message. In Modern Standby Windows freezes both the plugin and the watchdog, so a missed message would have left the fan at a fixed level during sleep.
- Fix: a fixed fan level left behind by a crash is released at the next start.
- Fix: the plugin no longer stays off if the RPM is briefly implausible at start, for example while the fan spins up.
- Fix: no more flapping between level 7 and full speed when a curve hovers around 99-100 %.
- Fix: `verify.ps1` starts FanControl again even if the build or test fails.
- The control card is blank while the firmware is in charge, instead of showing a speed that is not applied.
- Shared code moved to `shared/`, tests rewritten.

## 0.3.0

- Use the separate EC window at `0x1600`/`0x1604` instead of Windows' ports `0x62`/`0x66`.
- Read-only until `verify.ps1` has passed on the machine.
- `verify.ps1` result: about 492,000 register reads with none bad, while Windows read the battery 8,636 times without a dropout or an implausible value. The watchdog restored auto 0.2 s after the controlling process was killed.
- An earlier run that started with the fan stopped had 1,739 bad rounds out of 225,795. Not explained; implausible RPM while the fan started is the best guess.

## 0.1 to 0.2.1: do not use

These versions used ports `0x62`/`0x66`, which Windows' ACPI driver uses without sharing. Windows logged ACPI event 15 at the plugin's first reads, and later lost sight of the battery for a while. The battery fault was not proven to come from the plugin.
