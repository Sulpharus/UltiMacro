# UltiMacro

Windows macro tool: record or build step lists (clicks, key combinations, typing, waits, find-image-on-screen,
open/close apps), bind them to global hotkeys, and play them back through either software injection or a
USB board that acts as a real keyboard and mouse.

## Install with WTU

UltiMacro is a [WTU](https://github.com/Sulpharus/WTU) addon: in WTU open **Addons** and add `Sulpharus/UltiMacro`.
WTU installs the latest release into `Addons\ultimacro\`, adds a Start menu entry and keeps it updated.
Updates replace only `UltiMacro.exe`; your macros in `data\` stay where they are.

You can also download `UltiMacro.exe` from the [releases](https://github.com/Sulpharus/UltiMacro/releases) and run it
from any writable folder. Pass `--nosplash` to skip the intro animation.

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
  USB keyboard and mouse. Use it for apps that ignore software input.

### Flashing the Pico

1. Install CircuitPython 9 or newer on the Pico (hold BOOTSEL while plugging in, drop the `.uf2` on the drive).
2. Copy `firmware/pico/boot.py` and `firmware/pico/code.py` to the `CIRCUITPY` drive.
3. Unplug and replug it (`boot.py` only runs on power-up).
4. In UltiMacro set **Input** to *Hardware HID board*; it finds the board's serial port itself.

## Hotkeys

`Ctrl+Alt+X` stops any running macro and finishes a recording (change `StopHotkey` in `data\settings.json`).
A macro's own hotkey toggles it.

## Licence

[PolyForm Noncommercial 1.0.0](LICENSE): free to use, share and modify for personal, educational and other noncommercial purposes. Commercial use is not covered; ask for permission first.
