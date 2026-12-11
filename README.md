# UltiMacro

Windows macro tool. Record or build step lists (clicks, mouse movement, key combinations, typing, waits,
find-image-on-screen, open/close apps), add logic (if/else, loops, conditions on the screen and on windows),
drop in ready-made blocks such as automatic ad skipping, bind macros to global hotkeys or start triggers, and
play them back through either software injection or a USB board that acts as a real keyboard and mouse.

## Install with WTU

UltiMacro is a [WTU](https://github.com/Sulpharus/WTU) addon: in WTU open **Addons** and add `Sulpharus/UltiMacro`.
WTU installs the latest release into `Addons\ultimacro\`, adds a Start menu entry and keeps it updated.
Updates replace only `UltiMacro.exe`; your macros in `data\` stay where they are.

You can also download `UltiMacro.exe` from the [releases](https://github.com/Sulpharus/UltiMacro/releases) and run it
from any writable folder. Pass `--nosplash` to skip the intro animation.

## Building a macro

A macro is a list of steps, shown on the right of the window. **+ Add step** has the actions (mouse click, move,
scroll, key press or combination, type text, wait, find image on screen, open app, close app, focus window, run
another macro); select a step to edit it in the panel beside the list. **Record** captures what you do, including
the path the mouse takes, and turns it into steps; the stop hotkey ends the recording.

- **Mouse speed** is how fast the cursor travels between points, in pixels per second (0 jumps).
- **Imperfection** (0 to 100 %) adds run-to-run variation to timing, click aim and the path of the mouse. At 0
  everything replays exactly. It is plain random variation, not modelled on or tested against any detection system.
- **Repeat** runs the whole list that many times (0 = until stopped).
- Recorded paths replay point for point, whatever the imperfection setting.

### Logic

**+ Logic** adds flow control: **If … End** with an optional **Else**, **Loop … End** (a fixed count, while a
condition holds, or until stopped), **Leave the loop**, **Wait until…** and **Stop the macro**. Steps inside a block
are indented. Conditions test the screen or the open windows: an image is visible or missing, a pixel has or has not a
given colour, a window is open, closed or focused.

### Where on the screen

Image steps can search a **region** instead of the whole screen. Set a macro's **Target window** (part of a window
title) and every position and region in it is measured from that window's content area, so the macro keeps working
after the window moves; recording and the position pickers follow the same setting.

### Macro blocks

**+ Blocks** holds ready-made, parameterised pieces of macro for jobs that come up again and again. A block is
either one smart step or a short sequence of ordinary steps, and you edit its settings like any other step.

#### Auto ad skip

For long or looping macros in apps and on sites that throw up popup ads. From the **Auto ad skip: start watching**
step onwards, the run keeps an eye out for ads and closes them; it lasts until the macro ends or an **Auto ad skip:
stop watching** step.

1. Add the block, then **Capture one…** and drag a box around an ad's close or skip button. Capture one image per
   kind of ad you run into; the block watches for all of them.
2. **Close after (ms)**: 0 closes an ad at the first chance. For sites that need the ad to play out, enter its
   length: the ad must have been on screen that long before it is closed, and the timer starts over if it goes away.
3. **Then**: click the image, or press a key (for example Esc) instead.
4. Optional: move the cursor back afterwards (on by default), how often to check the screen, an attempt limit with a
   pause between attempts (an ad that will not close is left alone until it has gone and a new one appears), colour
   tolerance, and a search region.

It only looks while the macro is idle: between steps and during Wait, Wait until and Find image. It never cuts into
a click, a held-down drag, a replayed mouse path or typing, so a long recorded path or Type text step is not
interrupted; put a short Wait after one if you want ads handled in between. It matches pixels, so capture the image
at the same zoom, scale and theme you run the macro in. It closes an ad after it has appeared; it does not block ads.

#### When something happens: run a macro

An event handler, for anything unpredictable (popups, error screens, a dialog that sometimes shows up). Put the
reaction in its own macro, then add **When something happens: run a macro** to the main one and pick that macro.
From that step on, whenever the event happens (an image or window appears or disappears, a pixel changes colour)
the handler macro runs as a sub-loop and the main macro carries on afterwards. A handler macro can itself be
an Auto ad skip setup, a few clicks, or anything else.

- By default it runs once per appearance and re-arms when the event has gone. Tick **Run again while it is still
  true** to repeat it, with the pause you set between runs.
- **It must have lasted (ms)** makes it wait until the event has been there that long, for things that need to play
  out first.
- Like Auto ad skip it only looks while the macro is idle, and never during a held drag.
- A **Stop** step inside the handler macro ends the whole run, which is handy for "if the error screen shows up,
  give up". **When: stop all handlers** removes every handler.
- Handlers don't run inside other handlers, and a missing macro or image is reported at the step.

#### More blocks

All of these are in the **+ Blocks** menu. The ones that watch the screen or windows work like Auto ad skip: they act
only while the macro is idle, never during a held drag, and have a matching stop step where it makes sense.

- **Retry until success** inserts a counted loop with an If/Break inside. Put your steps between the Loop and the If,
  and set the If to whatever means success.
- **Wait for page ready** waits until the screen, or a region you pick, has stopped changing for a set time (with a
  timeout). Choose a region without clocks or animations for a steadier result.
- **Dismiss cookie banners** is Auto ad skip with banner-friendly defaults: capture the Reject or Close button once.
  Stop it with Auto ad skip: stop watching.
- **Auto-close popup windows** asks windows to close by part of their title (`Update; Rate us`), at once or after a delay,
  with an attempt limit. A window that asks to save first stays open. Use specific titles: a title that also matches
  your own work window will close it.
- **Keep session alive** nudges the mouse a pixel and back, or presses a harmless key such as Shift, at an interval, so
  idle timeouts and screen savers don't kick in during a long run.
- **Click every match** clicks every place an image shows up, top to bottom, looking again after each click so lists
  that shift up are handled. A click that changes nothing counts against that spot, and after that many it is skipped.
- **Error recovery** is a When handler with the reaction built in: on an error image or window it closes a process,
  starts a program again, waits for it to come up, and runs the macro again from its first step, up to a restart limit
  so a permanent fault can't loop forever.
- **Stuck watchdog** ends the run with an error if the screen (or region) hasn't changed for too long. A deliberately
  long wait on a still screen counts as stuck, so set the time above your longest wait or stop the watchdog before it.
- **Notify when done** shows a tray notification and/or plays a sound. Put it at the end of a macro, or inside a
  handler macro to hear about errors.

To add a block of your own, add an entry to `Engine/BlockCatalog.cs`; a block that needs behaviour while a macro runs
also needs a step class in `Models/Steps.cs` and a case in `Engine/MacroRunner.cs`.

### Editing

Select several steps with Ctrl or Shift. Duplicate (Ctrl+D), copy and paste (Ctrl+C, Ctrl+V), enable or disable
(Ctrl+E; disabled steps stay but are skipped), delete (Del), undo (Ctrl+Z), and drag steps to reorder them. All of
it is also in the right-click menu. **Export…** saves a macro and its images into one `.ultimacro` file and
**Import…** adds one to your list.

## Hotkeys and triggers

- A macro's hotkey: click its hotkey box and press the combination. **Toggle** mode starts and stops the macro on
  each press; **Hold** mode runs it only while the key is held.
- The stop hotkey (default `Ctrl+Alt+X`) stops any running macro and finishes a recording. Change it in the
  settings (gear icon in the title bar).
- **Start when** runs a macro by itself while UltiMacro is open: daily at a time, when a window appears, or when an
  image appears on screen.

## Tray, marker and settings

The settings popup (gear icon) also has: minimise to the notification area (on by default; hotkeys and triggers keep
working, and on Windows 11 the icon may sit under the **^** arrow), a small marker at the top of the screen while a
macro runs or records (it is hidden from screen captures, so it cannot affect image matching), and recording
options (record mouse movement or only clicks, merge typed keys into text steps).

## Privacy note

Recorded typing is saved as plain text in `data\macros.json` (and inside exported `.ultimacro` files).
Don't record passwords, and treat `.ultimacro` files from other people like programs: a macro can start apps.

## Build and run

```
dotnet run --project src/UltiMacro
dotnet test
```

Portable build for a USB stick (macros and images live in `data\` beside the exe):

```
dotnet publish src/UltiMacro -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

## Input modes

- **Software** uses `SendInput`. Works with most apps; it cannot reach elevated windows unless UltiMacro
  itself runs as administrator, and some apps ignore injected input.
- **Hardware HID board** sends commands over serial to a Raspberry Pi Pico, which the PC sees as an ordinary
  USB keyboard and mouse. Use it for apps that ignore software input. **Test board** in the status bar checks the
  connection.

### Flashing the Pico

1. Install CircuitPython 9 or newer on the Pico (hold BOOTSEL while plugging in, drop the `.uf2` on the drive).
2. Copy `firmware/pico/boot.py` and `firmware/pico/code.py` to the `CIRCUITPY` drive.
3. Unplug and replug it (`boot.py` only runs on power-up).
4. In UltiMacro set **Input** to *Hardware HID board*; it finds the board's serial port itself.

## Licence

[PolyForm Noncommercial 1.0.0](LICENSE): free to use, share and modify for personal, educational and other noncommercial purposes. Commercial use is not covered; ask for permission first.
