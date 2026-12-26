# Hardware safety rules

These rules decide what Anemos may write to the laptop. Every change to the code must keep them.

## Always

- Use only Acer's WMI interface, the libraries that Intel XTU installs and, for the lights, the screen and the GPU clock, what
  the sections below allow.
- Never write EC registers or physical memory. Never install, bundle or use a kernel driver.
- Support only the model PHN16S-71 with the Core Ultra 9 275HX. On any other one, or if one of them cannot be read, never write
  (`Support.cs`).
- Clamp every value that can be edited, also when the configuration file is loaded. The ranges are in [DESIGN.md](DESIGN.md).
- Read every value back after writing it. An answer of "success" is not proof. There are only three exceptions:
  - The lights, because their chip cannot be read.
  - The GPU clock limit, because no reading shows it. The clock under load proves it (see [GPU clock](#gpu-clock)).
  - The safe CPU limits at sign-out, because there is no time. The next start of Anemos reads them.
- Give the fans back to Auto on exit, on error and when the CPU temperature cannot be read.
- Never measure a wait or a time limit with the clock of Windows: it can go back, and then the checks stop. `SteadyClock.cs` only
  counts.
- Only one process changes the laptop at a time. Anemos, the guard and the hardware test take the lock of `RunLock.cs` first. The
  uninstaller does not take it: it waits until nobody has it, and removes the scheduled tasks before it writes.
- Probe a new interface read-only first. Know how a write is undone before it runs for the first time.

## Service of Intel XTU

- Anemos closes the process of this service and starts it again only when it hangs: its log says that it waited in vain at least twice and that it
  never got ready. Such a service has not written anything, so nothing is left half done.
- At most once per start of Windows. A file remembers it, and without that file Anemos does not do it.
- Right before it closes the process, it checks again that it is the one of XTU and that the log is of that start (`XtuRestart.cs`).

## Battery

- Only the 80 % charge limit, with the function mask 1. The mask 2 starts a battery calibration that takes hours: never send it.

## Lights

- Only the HID feature report `0xA4` to the `ENEK5130` chip, and only the effects that were tested on this model.
  `LightReport.Check` refuses everything else. Other effects can leave the keyboard dark, unstable or frozen.

## Screen

- Only the panel `SDC41AB`, and only 60, 75, 100, 120, 144, 165 and 240 Hz.
- Only the display functions of Windows, the `EDID_OVERRIDE` key of that panel with a restart of the Intel graphics driver, and
  custom timings through NVIDIA's public NVAPI.
- The brightness, only with the Fn lock and at each press of F5 or F6: `WmiSetBrightness` of Windows, in steps of 10 % between 0 and 100, read back
  after each change (`ScreenBrightness.cs`). The slider of Windows undoes it.
- Rates are added or removed only after a click of the user. Without a clear "Keep", the new rates are removed.
- On the Intel GPU, the undo task is ready before the new rates are written. The NVIDIA GPU has none, because a restart always returns to
  the mode that Windows saved (`NvidiaChanger.cs`).

## GPU clock

- Only the documented clock lock of the RTX 5070 Ti Laptop GPU, with `nvidia-smi -lgc` and `-rgc`.
- Only to lower the highest graphics clock, to a value from 900 to 2500 MHz. The lowest clock stays the one of the GPU.
- Never memory clocks, clock offsets, voltages, power limits or undocumented NVIDIA calls.
- A mode has a limit only if the user chose it, fixed or automatic.
- Remove the limit on exit, on error, at the end of the Windows session, before hibernation and in a mode without one.
- During the usual sleep (Modern Standby) the limit stays, because Windows does not tell Anemos that it comes. After it, set the limit
  again, or remove it if the mode no longer needs it.
- Check under load that the clock stays at or below the limit. If that cannot be checked, remove it.
- If `nvidia-smi` does not say whether it set a limit, treat it as set, and remove it.
- Do not use it together with another tool that sets GPU clocks: the last one wins.

## GPU mode

- Only the three values that were tested (Optimus, Automatic and NVIDIA only), and only after a click of the user.
