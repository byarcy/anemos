# Hardware notes: PHN16S-71

Checked on one laptop: Core Ultra 9 275HX, RTX 5070 Ti Laptop GPU, BIOS V1.28, Intel XTU 10.0.1.248, NVIDIA driver 621.47,
Windows 11. Another BIOS or processor may behave differently. What was not checked here says so.

## CPU limits through Intel XTU

The service of XTU must run; its window can stay closed. The libraries are in
`C:\Program Files\Intel\Intel(R) Extreme Tuning Utility\Client`.

1. Set the current directory to that folder, and load `IntelOverclockingSDK.dll` and `ProfilesApi.dll` from it.
2. `new ProfilesApi.XtuProfiles().Initialize()` starts the service.
3. `TuningLibrary.Instance`, then `InitializeCheck()`.
4. Call `GetAvailableControls()` once, through the interface `ITuningLibrary`.
5. `RefreshActiveValuesFromHardwareAccess(false)`, then read `GetControl(id).ActiveValue`.
6. `ProposeChange(list, out delta, out requiresReboot, false, false)` with the values that differ, then `ApplyChanges(false)`. After a
   failure, `DiscardChanges()`.
7. Refresh, read back and compare. The log of the service has a new line "Proposal changes N control(s)".

| Control | Setting | XTU's default |
|---|---|---|
| 48 | Sustained power (PL1), W | 64 |
| 47 | Short power (PL2), W | 140 |
| 49 | Short power on | 1 |
| 66 | Time window, s | 56 |
| 32006 | CPU temperature limit, °C | 97 |

- A change needs no restart of Windows. A restart brings the factory values back: 65 / 140 W, 56 s and 97 °C in Acer's Balanced.
- XTU accepts up to 4095 W, so it does not protect from a wrong value. The program must.
- The service gets ready 7 to 17 s after it starts, and its log then says "Initializing XTU tuning system". Seen once: after a start of Windows it
  never did. It waited for Intel's Innovation Platform Framework, 45 s each time ("Timed out waiting for Platform.SOC.Overclocking"), and
  `InitializeCheck()` answered false. It did not stop when Windows asked, for more than three minutes. After its process was closed and the service
  started again, it was ready in 7 s.
- When the process of the service is closed, the CPU temperature limit goes back to the one of the laptop's own mode (105 °C in Turbo). The power
  limits stay. So the limits must be applied again after it. Seen once, with a healthy service.
- The time window accepts 1 to 8, 10, 12, 14, 16, 20, 24, 28, 32, 40, 48 and 56 s, and longer steps.

## Acer WMI

`root\WMI`, class `AcerGamingFunction`, with administrator rights. Bits 0 to 7 of each answer are the status; 0 is success.

### Sensors

`GetGamingSysInfo(0x0001 | id << 8)`, with the value in bits 8 to 23.

| Id | Sensor |
|---|---|
| 1 | CPU, °C |
| 10 | GPU, °C. 0 while it sleeps, and sometimes for a moment |
| 3 | Very likely a system temperature, °C. Its place inside the laptop is not known |
| 2 | CPU fan, RPM |
| 6 | GPU fan, RPM |

The CPU sensor got stuck once at 25 °C, in this interface and in Windows. The fans almost stopped, because their own curve uses it.
A full shutdown solved it. The cause is not known. In about 7400 readings of 10 s, no real temperature stayed the same for more than 90 s while the
power of the CPU changed by 4 W or more.

The SSD gives its temperature to Windows: `IOCTL_STORAGE_QUERY_PROPERTY` with the property 52 on `\\.\PhysicalDrive0`, opened without any access
right. The temperature of the memory modules needs a kernel driver, so Anemos does not show it.

### Fans

| Action | Call |
|---|---|
| Auto | `SetGamingFanBehavior(0x410009)` |
| Custom | `SetGamingFanBehavior(0xC30009)` |
| Extra speed | `SetGamingFanSpeed(percent << 8 \| fan)`, fan 1 (CPU) or 4 (GPU) |
| Read the mode | `GetGamingFanBehavior(1)` bits 8-9 (CPU), `GetGamingFanBehavior(8)` bits 14-15 (GPU): 1 Auto, 2 Max, 3 Custom |
| Read the extra speed | `GetGamingFanSpeed(fan)`, bits 8-15. Only means something in Custom |

- `RPM = factory speed + percent * (maximum - factory speed)`, within 5 %. The maximum is about 6800 (CPU) and 6400 (GPU), and
  the fastest speed seen was 6830.
- PredatorSense and a change of the charger can put the fans back in Auto.
- The fans need one to two minutes to show their full effect.

With the CPU fully loaded at 45 W, three minutes each:

| Fans | CPU | GPU, idle | CPU fan | GPU fan |
|---|---|---|---|---|
| Auto | 83 °C | 71 °C | 3166 RPM | 3163 RPM |
| 60 % of extra speed | 74 °C | 61 °C | 5074 RPM | 4832 RPM |

**Thermal model** for the simulated tests, fitted to that recording with an average error of 1.2 °C: `T = 44 + x`, with
`160 * dx/dt = 64 - 1.6 * (RPM / 3000)^0.6 * x`. The 64 W are 45 from the CPU and 19 from the idle GPU. Other loads are extrapolated,
assuming a room at 25 °C.

### Noise of the fans

The laptop has no sensor for it. Measured with a phone at the place of the user, both fans at about the same speed:

| Speed | Measured | Formula |
|---|---|---|
| 2700 RPM | 35 dB | 35.0 dB |
| 3850 RPM | 44 dB | 44.2 dB |
| 5940 RPM | 56 dB | 55.5 dB |
| 6490 RPM | 58 dB | 57.9 dB |

- `35 + 10 * log10(((CPU fan / 2700)^6 + (GPU fan / 2700)^6) / 2)`, the usual law of fans: 60 dB for ten times the speed.
- The phone was not calibrated, so the differences are better than the numbers. Two fans at different speeds were not measured.
- In the activity log, the factory speed was about 1800 RPM in a cool laptop and 3170 RPM under load.

### Laptop mode

`SetGamingMiscSetting(0x0B | mode << 8)` and `GetGamingMiscSetting(0x0B)`: 0 Quiet, 1 Balanced, 4 Performance, 5 Turbo, 6 Eco.
`GetGamingMiscSetting(0x0A)` gives the supported ones as a bit mask.

What each mode sets when PredatorSense changes it:

| | Quiet | Balanced | Performance | Turbo |
|---|---|---|---|---|
| CPU power, sustained / short | 55 / 140 W | 65 / 140 W | 75 / 140 W | 85 / 140 W |
| CPU temperature limit | 97 °C | 97 °C | 105 °C | 105 °C |
| GPU power limit, single readings | 55 to 68 W | 84 W | 94 to 95 W | 107 W |

- A write through WMI changes the GPU power limit, and leaves the fans and almost always the CPU limits as they are. Quiet can lower a higher
  sustained limit to 55 W.
- CPU and GPU share a power budget, so the GPU limit moves by itself.
- The reading does not see the changes made by PredatorSense.
- The keyboard blinks for about two seconds in the color of the mode after each write. No way was found to stop it.

### GPU mode

`GetGamingMiscSetting(0x02)` and `SetGamingMiscSetting(0x02 | value << 8)`: 1 Optimus, 2 NVIDIA only, 3 Automatic. It needs a restart. Until
then the reading already gives the new value.

With NVIDIA only, the NVIDIA GPU never sleeps: about 13 W at rest.

### Battery charge limit

Class `BatteryControl`, as in the [Linux kernel documentation](https://docs.kernel.org/wmi/devices/acer-wmi-battery.html).

- Read: `GetBatteryHealthControlStatus` with `uBatteryNo = 1`, `uFunctionQuery = 1`, `uReserved = [0, 0]`. `uFunctionStatus[0]` is 1 with the limit on.
- Write: `SetBatteryHealthControl` with `uBatteryNo = 1`, `uFunctionMask = 1`, `uFunctionStatus = 1` (80 %) or `0` (100 %), and five zero bytes in
  `uReservedIn`.
- **`uFunctionMask = 2` starts a battery calibration that takes hours.**

## Power use

- **Battery:** `CallNtPowerInformation(SystemBatteryState)` gives the power of the battery in mW, negative while it feeds the laptop. In light use the
  whole laptop took about 14.5 W with the NVIDIA GPU asleep, and about 23 W with it awake and idle.
- **Charger:** no sensor was found for the total. With the charger, the battery only says how fast it charges.
- **CPU:** the energy counter of Windows measures only the processor package.

## Lights

One chip for the keyboard (four zones), the lid logo and the mode key: `HID\ENEK5130`, VID `0CF2`, PID `5130`, usage page `0xFF5A`. Acer's WMI
calls for the lights answer "success" and change nothing on this model.

Feature report `0xA4`, 11 bytes:

| Byte | Field |
|---|---|
| 1 | `0x21` keyboard, `0x83` lid logo, `0x65` mode key |
| 2 | Effect |
| 3 | Brightness, 0 to 100 |
| 4 | Speed, 0 to 9. Anemos sends 5 at most to the lid logo |
| 5 | Direction: 1, or 2 for the wave to the left |
| 6-8 | R, G, B |
| 9 | Zones: `0x01`, `0x02`, `0x04`, `0x08` from left to right, all `0x0F` |
| 10 | 0 |

- Effects that were tested: static `0x02`, breathing `0x04`, neon `0x05` and, only on the keyboard, wave `0x07`, zoom `0x09`, meteor `0x0A`
  and twinkle `0x0B`. The moving ones use their own colors and ignore the one that is sent.
- **Do not send** `0x01`, `0x03`, `0x06`, `0x08` or `0x0C` to the keyboard. Others report lights off, flashes, or an unstable or frozen
  keyboard.
- The light cannot be read back.
- The chip loses messages that come too close together, and Windows still reports success. 100 ms between two messages is enough; shorter times
  were not tested with several lights.
- The colors are lost when the laptop powers off. The mode key gets its own color at each change of the laptop mode.
- The moving effects stopped once, also in PredatorSense, and came back after a restart without the charger. The cause is not known.

Sources: [kbrgb](https://github.com/shwetankg07/kbrgb/blob/main/PROTOCOL.md) and
[omarchy-predatorsense-lite](https://github.com/johwconst/omarchy-predatorsense-lite/blob/main/PROTOCOLO.md).

## Mode key

A HID report of the laptop's own keyboard device, usage page `0x0088`, usage `0x01`: `04 85 FF` at each press. Raw input receives it
also in the background, without a keyboard hook. It does not seem to arrive while the keyboard blinks.

## Special keys

Windows or the laptop does what these keys say. They only announce it, each one in its own way:

| Key | How it is heard |
|---|---|
| Predator key, next to Num Lock | Keyboard key with the number `0xFF`, scan code `E0 75` |
| Fn + Windows key | The same number, scan code `E0 59` when it locks the Windows key and `E0 62` when it unlocks it |
| F10, touchpad | WMI event `APGeEvent` in `root\WMI`, `EventDetail` `01 82 02` and `01 82 00`, one after the other. Bit 1 set means that the touchpad is on now. The setting of Windows does not change |
| Fn + F11 and Fn + F12, keyboard light | Reports of the same device as the mode key: `04 7D FF` dimmer, `04 7C FF` brighter. The level cannot be read |
| F4, microphone | Windows mutes its default microphone |
| Caps Lock and Num Lock | `IOCTL_KEYBOARD_QUERY_INDICATORS` on the laptop's own keyboard, opened without any access right |
| F8 | The keyboard itself sends Windows + L |

- F1 to F12 are plain F keys, and do what is drawn on them only with Fn. Fn + Esc changes nothing: it is a plain Esc.
- Fn alone sends nothing. With most keys it changes nothing either: the other letters, Tab, Caps Lock, Space, Backspace, Delete, the arrows, the
  Predator key and the mode key send the same as without it. The manual does not mention these three:
  - Fn + B is the Pause key.
  - Fn + S is Scroll Lock. It turns on and off also when a program has the key as its shortcut.
  - Fn + Q is Print Screen, with scan code `54`.
- Windows refuses F12 alone in `RegisterHotKey` (error 1409).
- `RegisterHotKey` accepts the number `0xFF`. It hears the Predator key and Fn + Windows key without a hook, but it does not say which one. After
  it, raw input only gets the release of the key, and its scan code says it.
- The two share that number, so Windows gives both to one program.

## NVIDIA GPU

- Is it awake? Device property `DEVPKEY_Device_PowerData`, 32-bit integer at byte 4, minus 1: 0 is awake (D0) and 3 asleep (D3). It wakes
  nothing. The laptop's own sensor is late: it can show a temperature while the GPU sleeps.
- `nvidia-smi` wakes the GPU.
- Clock lock: `nvidia-smi -lgc <lowest>,<highest>`, and `-rgc` removes it at once. The supported clocks go from 180 to 3090 MHz.
  - No reading shows the lock. Only the clock under load proves it.
  - It survives the sleep of the GPU. A restart removes it.
  - "0 MHz at 0 %" is a GPU that is awake but idle.
- The power limit cannot be changed with `nvidia-smi -pl` on this laptop.
- Its power: `nvidia-smi -i 0 --query-gpu=power.draw`, in about 0.1 s with the GPU awake. Single readings: 14.7 W awake and idle, 19 W just after waking.

What a lock does, in one scene of one game with Daily:

| Limit | Frames per second | GPU power | CPU | GPU | Extra fan speed |
|---|---|---|---|---|---|
| None | 58.9 | 68 W | 83 °C | 74 °C | 71 % |
| 1500 MHz | 51.3 | 53 W | 81 °C | 70 °C | 50 % |
| 1200 MHz | 40.7 | 41 W | 78 °C | 66 °C | 50 % |

## Screen

Samsung `ATNA60DL03-0` OLED, 2560x1600, hardware id `SDC41AB`. Its EDID has one timing: 1125.275 MHz, 2640x1776 in total, 240 Hz. A slower rate
keeps the clock and the lines, and makes the vertical front porch longer:

| Rate | Total lines | Front porch | Real rate |
|---|---|---|---|
| 60 | 7104 | 5486 | 60.000 |
| 75 | 5683 | 4065 | 75.003 |
| 100 | 4262 | 2644 | 100.010 |
| 120 | 3552 | 1934 | 120.000 |
| 144 | 2960 | 1342 | 144.000 |
| 165 | 2583 | 965 | 165.018 |
| 240 (factory) | 1776 | 158 | 240.000 |

**Intel GPU**
- The driver obeys `EDID_OVERRIDE` after `pnputil /restart-device`, which takes 4 to 6 s.
- That restart keeps the NVIDIA GPU awake until Windows restarts.
- The name of the screen changes at each restart of the driver.

**NVIDIA GPU**
- The factory state offers 100, 120 and 240 Hz. 100 and 120 Hz are variable rates over the timing of 240 Hz.
- `EDID_OVERRIDE` did nothing here after a restart of the driver.
- `NvAPI_DISP_TryCustomDisplay` and `SaveCustomDisplay` work. `TryCustomDisplay` sometimes refuses with `NVAPI_ERROR`, and the reason is not known.
- The saved rates survive a restart of Windows. `EnumDisplaySettings` hides them and the Windows settings show them.
- Use `SetDisplayConfig` with the exact timing to choose one. With `ChangeDisplaySettingsEx` the driver may keep the factory timing.
- `SetDisplayConfig` accepts invented timings in a validation, so a validation is not proof.
- From 120, 144 and 165 Hz the desktop can go down to 60 Hz without a dark moment. From 75, 100 and 240 Hz it cannot.

**A window can crash when a graphics driver restarts**, because WPF loads the driver into its process.
