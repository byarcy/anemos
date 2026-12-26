# Anemos

Windows tray app that controls the fans, CPU power limits, lights, screen and graphics of one laptop: the
**Acer Predator Helios Neo 16S AI (PHN16S-71)** with an Intel Core Ultra 9 275HX and an NVIDIA RTX 5070 Ti Laptop GPU.

Its goal is to keep the temperatures as low as possible without neglecting performance and noise. It does not need
PredatorSense.

> **Read this first.** Anemos is an independent project, not made or endorsed by Acer, Intel or NVIDIA. It changes power
> limits, fan speeds and screen timings. It was tested on one laptop only. It comes without any warranty: you use it at
> your own risk.

## What it does

- **Three modes:** Daily, Games and Maximum. The laptop's mode key, the tray icon and the window change between them.

  | | Daily | Games | Maximum |
  |---|---|---|---|
  | CPU power, sustained / short | 25 / 35 W | 35 / 50 W | 65 / 140 W |
  | Target temperature | 72 °C | 82 °C | 85 °C |
  | CPU temperature limit | 84 °C | 92 °C | 95 °C |
  | Extra fan speed | 0 to 50 % | 15 to 60 % | 30 to 100 % |
  | Laptop mode | Quiet | Balanced | Turbo |

  Every value can be edited, inside safe ranges, and saved under a name as a profile.
- **Fans** that follow a target temperature, always on top of the factory curve and never below it.
- **GPU clock limit**, fixed or automatic, for a cooler and quieter laptop in games.
- **GPU mode:** Optimus, Automatic or NVIDIA only. A change needs a restart.
- **Lights** of the keyboard (four zones), the lid logo and the mode key. The lid logo has its own effect, and the keyboard can go
  dark when nobody types.
- **Refresh rates:** 60, 75, 100, 120, 144 and 165 Hz besides the 240 Hz of the factory.
- **Battery charge limit** of 80 %.
- **Power use** in watts, also with the charger: measured by the battery without it, and an estimate with it.
- **Noise of the fans** in dB, calculated from their speed. The Modes tab shows it while you choose the extra speed.
- **Monitoring:** charts, temperatures in the tray, an overlay for games with its own shortcuts, and an activity log that stays on the laptop.
- **Special keys:** the Predator key opens and closes Anemos, or changes the overlay. Caps Lock, Num Lock, the lock of the Windows key, the
  touchpad, the keyboard light and the microphone show a short notice on the screen.
- **Fn lock:** F1 to F8 and F10 do what is drawn on them without Fn, such as volume and brightness. Fn + B turns it
  on and off, and an icon in the tray shows which it is.
- **Light and dark**, as Windows is set, with metallic icons and fans.

When Anemos is closed, or ends by accident, it leaves the laptop with safe values. See [docs/DESIGN.md](docs/DESIGN.md).

## Requirements

- The laptop above, with that processor. On any other one Anemos only shows its readings, writes nothing and cannot be installed.
- Windows 11. The .NET Framework 4.8 that Anemos needs is part of it.
- [Intel Extreme Tuning Utility](https://www.intel.com/content/www/us/en/download/17881/intel-extreme-tuning-utility-intel-xtu.html)
  (Intel XTU), for the CPU limits. Tested with version 10.0.1.248. Its window can stay closed.
- The NVIDIA driver, for the GPU clock limit.

Close PredatorSense while you use Anemos. If both are open, both answer to the mode key and change the fans.

## Install

Download the executable from the [latest release](https://github.com/byarcy/anemos/releases/latest) and double-click it. Windows asks
for administrator rights, and then Anemos asks what to do: choose "Install". A newer file updates the installed copy in the same
way and keeps the settings.

The file is not signed, so Windows SmartScreen may show a warning first. "More info" and then "Run anyway" opens it.

Anemos copies itself to `C:\Program Files\Anemos` and starts with Windows. The About tab and Task Manager can turn that off.
To remove it, use "Installed apps" in the Windows settings: the fans and the CPU limits go back to the factory values. The settings
and the logs stay in `C:\ProgramData\Anemos` until you delete that folder.

To see the readings without installing Anemos, choose "Only look". It writes nothing to the hardware, and leaves only its folder in
`C:\ProgramData`, with a log.

## Build

Everything goes to `%LOCALAPPDATA%\Anemos`, outside the repository. Intel XTU must be installed, because the compiler
reads its libraries. They are never copied.

1. Open PowerShell in the folder of the repository. Windows does not run scripts by default, so allow them in that window only:
   `Set-ExecutionPolicy -Scope Process Bypass`.
2. `.\tools\get-sdk.ps1` downloads a portable .NET SDK and checks it.
3. Create the folder `%LOCALAPPDATA%\Anemos\tools` and save there `PresentMon-2.6.1-x64.exe` from
   [Intel's release](https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.1). The build checks it.
4. `.\tools\build.ps1` builds one executable and runs the tests. They need no special hardware and write nothing to it.

## Documentation

- [docs/SAFETY.md](docs/SAFETY.md): what Anemos may write to the hardware. Read it before changing the code.
- [docs/DESIGN.md](docs/DESIGN.md): how it works and why.
- [docs/HARDWARE.md](docs/HARDWARE.md): the interfaces of the laptop, with the values that were checked.

## Privacy

Anemos sends nothing to the Internet. Every ten seconds, the activity log saves:

- the readings of the laptop: temperatures, fans, load, power, battery, memory, refresh rate and the frame rate of games
- the mode in use
- the file name of the program in front
- how long nobody has used the keyboard or the mouse

It never saves window titles, pages or keys. It stays in `C:\ProgramData\Anemos` and can be turned off. While Anemos runs, it
deletes the files older than 30 days. After an uninstall, the last ones stay.

While the keyboard is set to turn off by itself, Windows tells Anemos that a key was pressed. Anemos does not ask which one, and
saves nothing about it.

There is one exception. The Predator key and the lock of the Windows key look the same to Windows. When one of them is pressed, Anemos reads
the messages of the keyboard for 1.5 seconds at most, only to find out which of the two it was. It keeps and saves nothing about other keys.
After
you quit Anemos, its starter does the same while it waits for the Predator key. Turning off the key and the on-screen display, both in
the Look tab, avoids it.

## Third parties

The executable includes [PresentMon](https://github.com/GameTechDev/PresentMon) 2.6.1 by Intel, unchanged, under the MIT
License ([text](src/Anemos/Setup/PresentMon-LICENSE.txt)). It only counts the frames of games.

Predator and PredatorSense are trademarks of Acer. Intel and Intel Core are trademarks of Intel. NVIDIA, GeForce and Optimus
are trademarks of NVIDIA.
