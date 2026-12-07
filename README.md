# Rainbow keyboard

Rainbow (and other) lighting for the RGB keyboard on HP Victus / OMEN laptops,
written for this machine: **HP Victus 15-fa2xxx**.

## Why this exists

The keyboard is exposed to Windows as a HID LampArray, but HP's `OMENLighting.sys`
accepts LampArray feature reports and then drops them — writing to it does
nothing. The only interface that actually reaches the LEDs is HP's BIOS firmware
mailbox:

```
root\wmi : hpqBIntM
  Sign        = "SECU"
  Command     = 0x20009
  CommandType = 0x01  lighting supported
                0x02  read  colour table (128 bytes, zone i = bytes 25+3i .. 27+3i)
                0x03  write colour table (128 bytes)
                0x04  read  backlight byte (bit 7 = on, low bits = level)
                0x05  write backlight byte
  keyboard type = 0x20008 / 0x2B, reply byte 0:
    0 none, 1 four zones + numpad, 2 four zones, 3 per-key (inert),
    4 one zone + numpad, 5 one zone
```

This laptop reports **type 4: single-zone RGB**, so the whole keyboard shows one
colour and the rainbow effect cycles that colour through the spectrum. On
four-zone models the same script automatically spreads the hue across the zones.

The mailbox is administrator-only, so the script relaunches itself elevated
(hence the UAC prompt). It also suspends Windows Dynamic Lighting for this
keyboard while it runs, because Dynamic Lighting owns the keyboard otherwise and
re-applies its own static colour.

## Usage

### Executable (recommended)

Double-click **`RainbowKeyboard.exe`** and approve the UAC prompt. It is a
standalone .exe (source: `RainbowKeyboard.cs`, compiled with the built-in .NET
Framework compiler; the admin manifest is embedded, so double-clicking is all
it takes). Press Ctrl+C in its window to stop and restore.

Command-line options mirror the script:

```text
RainbowKeyboard.exe [--mode rainbow|breathe|static|off] [--speed 0.35]
                    [--brightness 100] [--color #RRGGBB] [--fps 30]
                    [--duration 0] [--keep] [--probe]
```

e.g. `RainbowKeyboard.exe --mode static --color #00A3FF`, or with single
dashes like PowerShell: `RainbowKeyboard.exe -Mode breathe -Speed 0.25`.

### PowerShell version

Double-click **Rainbow Keyboard.cmd**, or:

```powershell
# animated rainbow until Ctrl+C
.\rainbow.ps1

# slower / dimmer
.\rainbow.ps1 -Speed 0.2 -Brightness 60

# pulse a single hue
.\rainbow.ps1 -Mode breathe -Speed 0.25

# solid colour
.\rainbow.ps1 -Mode static -Color '#00A3FF'

# run for 30 s, then leave the last frame on
.\rainbow.ps1 -Duration 30 -Keep

# turn the backlight off
.\rainbow.ps1 -Mode off
```

Press **Ctrl+C** to stop. By default the previous colour table, backlight byte and
Windows Dynamic Lighting state are restored on exit. Use `-Keep` to leave the
last frame instead.

`.\rainbow.ps1 -Probe` prints the keyboard type, current colours and a
write-speed benchmark without animating.

## Notes

- UAC: expected. The firmware mailbox is admin-only; there is no way around it.
- If the keyboard suddenly stops animating, something else took the mailbox
  back — close OMEN Light Studio / SignalRGB, or re-run the script.
- `-Duration N` is handy for a timed demo; `0` (default) means run until Ctrl+C.
