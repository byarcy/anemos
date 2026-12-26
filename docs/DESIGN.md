# Design

**The fans do the cooling. The CPU temperature limit is only a safety net.** Each mode has a target temperature, and the fans
speed up or slow down to hold it. The limit is always at least 8 °C above the target, because it lowers the temperature only by
taking power from the CPU.

## Parts

| Folder | What it does |
|---|---|
| `src/Anemos/Config` | Modes, profiles, options and their safe ranges |
| `src/Anemos/Control` | Decisions: fans, CPU limits, GPU clock, lights, activity log. No hardware calls of its own |
| `src/Anemos/Hardware` | Acer WMI, Intel XTU, the lighting chip, `nvidia-smi`, sensors |
| `src/Anemos/Display` | Refresh rates |
| `src/Anemos/Setup` | Installer, guard, read-only probe, guided hardware test |
| `src/Anemos/UI` | Window, tray icon, overlay, colors |
| `src/AppIcon` | Runs only in the build. It draws the icon that goes inside the programs, the same one for light and dark |
| `src/Starter` | Small program in Windows' list of startup apps. It runs the scheduled task that opens Anemos, so there is no UAC prompt. While Anemos is closed, it waits for the Predator key |
| `src/NoDirect3D` | Empty `d3d9.dll`. It keeps the graphics driver out of Anemos, so that the NVIDIA GPU can sleep |
| `tests/Anemos.Tests` | Tests with simulated hardware |

Anemos is one process with administrator rights. Calls to XTU and everything about the screen run in short child processes of
the same executable: a broken XTU channel only recovers in a new process, and a process with a window can crash when a graphics
driver restarts.

## Ranges

| Value | Range |
|---|---|
| Sustained power | 15 to 65 W |
| Short power | the sustained value to 140 W, and never less than 25 W |
| Time window | the values that XTU accepts, 1 to 56 s |
| Target temperature | 65 to 85 °C |
| CPU temperature limit | 78 to 97 °C, and at least 8 °C above the target |
| Extra fan speed | 0 to 100 %. The highest one is at least 20 % |
| GPU clock limit | 900 to 2500 MHz in steps of 50, or none |

- **Too low is the dangerous side.** A laptop that is too slow cannot raise its own limits, because XTU needs the CPU to do it. With a limit
  of 65 °C the test laptop became almost unusable. So the limit never goes under 78 °C, the power never goes under 15 W, and a new limit must be
  confirmed in 30 s.
- The highest values are the factory ones in Acer's Balanced.
- The limits are only watts and degrees. Anemos never changes voltages or the clock of the CPU.
- The way out of a mode that is too slow: restart, and choose another mode in the first 15 s of Anemos.

## Fans

The laptop accepts an extra speed from 0 to 100 % on top of its own curve, so the fans never run slower than in Auto.

| Rule | Value |
|---|---|
| Input | Difference to the target, the larger of CPU and GPU. The target of the GPU is never above 80 °C, except while the noise ceiling is lifted |
| Control | Proportional-integral, every 3 s: 3 % per °C, plus 0.03 % per °C and second |
| Filter | First order, about 30 s, so short bursts do not move the fans |
| Dead band | 1.5 °C around the target |
| Steps | 5 %. At most +10 % every 6 s and -5 % every 15 s |
| Change of mode | Sent at once. With a higher minimum the fans jump to it |
| Noise ceiling | The highest extra speed of the mode. It is lifted when the CPU stays at its limit for 60 s. The targets are then 5 °C under the limit for the CPU and 85 °C for the GPU |
| Emergency | 100 % after two readings in a row with the GPU at 88 °C, or with the CPU at 96 °C or 2 °C above its limit, whichever is higher |
| No reading | Three bad CPU readings in a row: fans to Auto |
| Stuck sensor | The same CPU temperature for 150 s while the CPU power changes by 4 W or more: at least 60 % of extra speed, and a notice |
| Another program | The mode of the fans is checked every 15 s. After five times in ten minutes, Anemos stops insisting |

## Change of mode

The keyboard blinks for about two seconds each time the laptop's own mode is written. XTU writes nothing during the blink, nor
while the lights are sent.

| Seconds | What happens |
|---|---|
| 0 | The laptop's own mode, the fans and the GPU clock limit. XTU gets ready |
| 2.25 to 2.75 | The CPU limits, if XTU is ready |
| 3 | The lights |
| 3.75 | The CPU limits, if XTU was not ready before |

Every write of the CPU limits is read back, and they are checked again 10 s after the change. Only at sign-out there is no time
for it: the next start of Anemos reads them.

## Lights

- The keyboard and the lid logo have separate effects. A single light only has static, breathing and neon. The brightness is the same for both.
- **Turn off when unused:** the keyboard goes dark after 3 seconds to 15 minutes without a key. The mouse, the touchpad and game
  controllers do not count. While this option is on, Windows sends Anemos a message for each key (raw input). Anemos only notes the
  time: it does not ask what is in the message, so it does not know which key it was ([one exception](#special-keys)). While the keyboard is dark, it looks five times
  per second whether somebody types again. A change of mode or of the lights also lights it.
- On the lock screen Windows gives the keys to nobody else. There any use counts, also the mouse.
- The lid logo and the mode key stay on.
- The chip keeps its last message, so Anemos lights the keyboard before it closes. If it is killed while the keyboard is dark, the
  light comes back when Anemos opens again.

## Special keys

- The Predator key opens and closes the window of Anemos, changes the overlay, or does nothing. The choice is in the Look tab. A window behind
  others comes to the front first.
- **While Anemos is closed**, the key opens it again. When the user quits Anemos, a scheduled task runs the starter, which waits for the key without
  administrator rights and ends when Anemos opens. It does not wait after a sign-in in which Anemos did not start, or after Anemos was killed.
- **On-screen display:** Caps Lock, Num Lock, the lock of the Windows key, the touchpad, the keyboard light and the microphone. Anemos only shows what
  happened, as Acer's programs did. It does not do the work of these keys. One switch turns them all off, and then none is watched.
- Windows says that a key without a name was pressed (the Predator key or the lock of the Windows key), but not which one. Only then does Anemos look into
  the messages of the keyboard, until that key is released or for 1.5 s. It checks if each one is about that key and keeps nothing of
  the others. There is no keyboard hook.
- Both keys go to the same program. For another program to use the Predator key, turn off the key and the on-screen display.
- **Fn lock:** F1 to F8 and F10 do what is drawn on them without Fn. The keyboard cannot do it, so Anemos asks Windows for those keys and does their
  work: volume, microphone, brightness of the screen, choice of displays, wireless displays (F8) and touchpad. A switch in the Look tab and a shortcut
  change it.
  - With Ctrl, Alt or Shift they are still F keys. The key alone does not reach other programs while the lock is on, for example F5 to reload a page.
  - The usual shortcut is Fn + B. The keyboard sends the Pause key for it, so the Pause key of another keyboard does the same, and other programs do
    not get that key.
  - An icon in the tray shows it: "Fn" in the color of the mode while the lock is on, and in gray while it is off. It says what the
    keys really do, so it stays off when other programs have all of them. The menu of the tray hides it.
  - F9, F11 and F12 stay as they are. Windows has no public way for the flight mode and keeps F12 for itself.
  - F10 uses the shortcut of Windows for the touchpad, and Fn + F10 the switch of the laptop. They are separate: if one of them turned the touchpad
    off, the same one turns it on.
- Caps Lock and Num Lock are read about seven times per second, because Windows announces no change.
- The level of the keyboard light cannot be read, so the notice only says brighter or dimmer. At the next change of mode or of the lights, Anemos
  writes its own brightness again.

## Installation

A double click on a copy outside `C:\Program Files\Anemos` opens a question. Before it, Windows asks for administrator rights, and
Anemos prepares its data folder and the safe copy described below. Nothing is installed before the answer:

| Situation | What it offers |
|---|---|
| Another laptop or processor | Only look |
| Intel XTU is missing | Open Intel's page |
| Not installed | Install, or only look |
| An older version is installed | Update |
| The same or a newer version is installed | Open it, or install this one |

"Only look" is the option `--read-only`. `--install` and `--uninstall` work without the question.

**Administrator rights and other programs.** Any program can write in a folder such as Downloads, and Anemos has more rights than they do:

- A copy outside the installation folder only copies itself to a new folder in `C:\ProgramData\Anemos`, where only administrators can write. That
  copy does the work, and it is removed when it ends. So another program cannot replace the file while Anemos is open, or put a library next to it.
- Such a copy opens the app only with `--read-only`. Only the installed one controls the laptop.
- Anemos uses its data folder only if it belongs to the administrators or to Windows. Another one, or a link to another place, is renamed to
  `Anemos.untrusted-...` and stays there, and Anemos starts with a new folder. The log says so.
- PresentMon runs only from the installation folder, and the libraries of Windows that Anemos calls are loaded only from `System32`.

- Only one process controls the laptop, also with several users. It keeps the file `in-use` open in the data folder, where other programs cannot
  write or read it. Windows deletes the file when the process ends, also when it is killed.
- The copies of Anemos talk to each other through named events of Windows. Anemos does not listen to one that another program made first. The log
  says so.
- A second copy first asks the open one to show its window, and only tries to get the lock if nobody hears it or if the open one is closing.

Nothing of this helps if the file, or the folder where it is opened, was changed before Anemos starts. The program is not signed.

**Uninstall:** the files go after the last message is closed, because Windows does not delete a program that is open. The configuration and the log stay.

## Configuration file

- If the file is in use, Anemos tries for a second. If it cannot be read, or it is damaged, Anemos uses its tested values and says so.
- That file is copied to `.bad` before anything replaces it. If it cannot be copied, Anemos does not save, and it says so.
- A new file is written to the disk completely before it replaces the last one.

## Start with Windows

The fans are under control as soon as Anemos opens. The rest of the first mode waits 15 s: Windows loads its programs with the factory limits,
Acer's program for the lights has time to finish, and there is a way out of a mode that is too slow.

Anemos starts in Daily or in the last mode used, as chosen in the About tab.

Windows may start Anemos before Acer's interface answers. Anemos then tries again every 3 s, and every 30 s after a minute. Until it
answers, Anemos controls nothing, and the window says so.

The service of Intel XTU can hang while it starts with Windows (see [HARDWARE.md](HARDWARE.md)). The fans and the laptop's own mode still work, but
the CPU keeps its factory limits. When a change of the CPU limits fails and the log of the service shows that it hangs, Anemos starts the service
again and gives the limits all their attempts again. It does this once per start of Windows ([SAFETY.md](SAFETY.md)). If it hangs again, the window
says that Windows needs a restart.

## Sleep

The laptop can lose the values of the mode while it sleeps: after one sleep, the CPU temperature limit was the factory one again.
Windows tells Anemos about hibernation, but not about the usual sleep of this laptop (Modern Standby). So a gap of more than 20 s
between two passes of the control counts as a sleep too.

- After either, Anemos checks the battery limit and sets the GPU clock limit again. 10 s later it writes the laptop's own mode and
  the CPU limits again, and the keyboard blinks once.
- The GPU clock limit is removed before hibernation. It stays during the usual sleep, because nothing tells Anemos that it comes.

## When Anemos ends

**The safe values:** 35 / 50 W, 16 s, 92 °C, fans in Auto, Acer's Balanced and no GPU clock limit. They are fixed and never come from
the configuration. A restart brings the factory values back.

| End | What happens |
|---|---|
| The user quits it | Anemos sets the safe values |
| Sign-out | The same, in 3.5 s at most. If XTU is slower, the CPU limits of the mode stay |
| Restart or shutdown | The fans go to Auto, the GPU clock limit is removed and Acer's mode goes to Balanced. The restart removes the CPU limits |
| Five passes of the control fail in a row | Anemos stays open and sets the safe values. The window says so, and no mode can be chosen until it is opened again |
| It fails or is killed | The guard sets the safe values |

- **A single error** does not end anything. It goes to the log, and the control continues with the next pass. If a change that the user
  asked for fails, a notice says so.
- **The guard** is the same executable, run by a scheduled task every five minutes and when the screen is unlocked. The task is on
  only while Anemos is open. It never opens Anemos. It does not notice an Anemos that is open but does not answer.
- `--hardware-test` does not start while Anemos is open. If it fails or is killed, the guard sets the safe values, if Anemos is installed.
- After an unexpected end, Anemos asks at its next start whether to keep the values of the user or to use the tested ones. It does not
  ask if the modes already have the tested ones.

## GPU clock limit

Anemos sets and checks a limit only while the GPU is awake, because every call to `nvidia-smi` wakes it. Two signs are needed: the
laptop's sensor shows a temperature and Windows does not say that the GPU sleeps. Removing a limit does not wait for them.

- A limit is set at the change of mode, each time the GPU wakes and after a [sleep](#sleep).
- It is checked 10 s later and then every 20 to 60 s. With a load of 50 % or more, the clock must not be more than 30 MHz above it.
  After three failed checks in a row Anemos removes it and says so.
- **Automatic:** when the fans are at their ceiling and the laptop is still above the target, the limit goes down in steps,
  never under the lowest clock that the user chose. It goes up again when there is margin.
- A marker file tells the next start to remove a limit left by a copy that was killed. The marker also stays while `nvidia-smi` has not said
  whether it set the limit, and Anemos removes that limit in its next pass.

## Screen

- **Intel GPU:** backup, undo task, write of `EDID_OVERRIDE`, read back, restart of the graphics driver, and a question for 15 s. Without
  "Keep", everything is undone.
- **NVIDIA GPU:** the driver keeps the rates through public NVAPI. Each one is shown, checked and saved, and then comes the question,
  for 5 minutes: the screen is already back at its own rate, so nobody waits in front of a dark one. Without "Keep", they are removed.
- The undo task uses only programs of Windows, so it works also if Anemos has crashed.
- Uninstalling Anemos leaves the added rates, because they work without it.

## Window

- The pages are in a bar on the left, and every page fits in the window without a scroll bar at 100 %. On a small screen the window shrinks down to 80 %.
- **Colors:** Anemos follows the light or dark mode that Windows has for apps, also while it is open. There is nothing to choose and nothing is saved.
  Windows does not change the colors of a program like this one, it only says which mode is on, so Anemos has a set for each. A set is a single
  dictionary that is made once and swapped, so the window is drawn again once and not once for each color. The color of the mode is only set when it
  changes.
- **Icons:** one set of solid shapes for light and dark. What changes is the metal: a face that reflects light, an edge and a shadow. The detail of an
  icon has the color of the mode. On a colored button the icon is flat.
- **Fans:** the picture is drawn in code, once for each size in light and in dark, and kept. It does not turn (see the animations below).
- While the window waits in the tray, a thread makes the icons and the picture of the fan (`DrawAhead.cs`). Made at the first opening, they
  delayed it by about 70 ms.
- `Anemos.Tests.exe --measure` says what the window costs, with a simulated laptop. It serves to compare two versions on the same computer.
- Every text except the signature has a contrast of at least 4.5 in light and in dark. In the window, a level of temperature has a word besides its color.
- The colors of the chart lines were checked for color blindness.
- There are no animations, and a minimized window is not drawn: the window is drawn by the processor, and this was most of the processor time of
  Anemos.
- When the window opens, Windows does not show it until it is drawn ("cloak" of the desktop). Without it, the window was a white sheet each time that
  it opened again, for as long as Anemos had other work first. After one second it is shown in any case.
- The notices of the keys and of a change of mode have no box: an icon and two lines with a thin edge in the background color of the window. Clicks go
  through them, and they never take the focus.
- Longer messages keep their box. They stay for 4 s and one more for each 10 characters, and at least 8 s. A second message does not
  take the place of the first one: both are shown.
- The overlay has two shortcuts for every program: one changes its view and the other moves it to the next corner, clockwise.
- The overlay uses the readings of the fan control. It reads no sensor and does not wake the GPU.

## Noise and power use

Both numbers help to choose the values of a mode. Nothing in the control uses them.

- **Noise:** calculated from the speed of the two fans ([formula](HARDWARE.md#noise-of-the-fans)). In the Modes tab, the minimum extra speed is on top of the
  factory speed of a cool laptop, and the maximum on top of the one under load. Under 26 dB the window only says so, because a room is usually louder.
- **Power use on battery:** the battery measures the total. The processor measures its part, and the rest is the difference.
- **Power use with the charger:** no sensor gives the total. Anemos adds the processor, the NVIDIA GPU and 9 W for the screen and the rest, and the
  window says that it is an estimate. A bright screen or something connected by USB uses more. What charges the battery is not included.
- The GPU is only asked for its power while the window shows readings and its load is 5 % or more, and every 6 s at most, because `nvidia-smi` would wake
  one that sleeps. Awake with less load it counts as 14 W, and asleep as 0.

## Activity log

One line every 10 s in a CSV file per day, in `C:\ProgramData\Anemos\activity`. While Anemos runs, it deletes the files older than
30 days. Only the user and the administrators can read the folder. The frames of games come from PresentMon, which runs only while a
game fills the screen. It cost about 0.5 % of the frames in the one game that was measured.
