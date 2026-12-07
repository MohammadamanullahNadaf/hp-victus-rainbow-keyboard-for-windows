# Victus Rainbow Keyboard

![Windows](https://img.shields.io/badge/Windows-10%2F11-blue)
![PowerShell](https://img.shields.io/badge/PowerShell-5.1-blue)
![Hardware](https://img.shields.io/badge/HP-Victus%20%2F%20OMEN-green)
![Hotkeys](https://img.shields.io/badge/Hotkeys-Ctrl%2BAlt%2BArrows-orange)

Rainbow RGB keyboard lighting for **HP Victus / OMEN laptops**, with animated
colour modes, silent background autostart, and global hotkeys to switch modes
without touching the mouse.

Tested on an **HP Victus 15-fa2xxx** (single-zone RGB). Four-zone models are
supported automatically — the hue/palette is spread across the zones.

- [Features](#features)
- [Compatibility](#compatibility)
- [Requirements](#requirements)
- [Quick Start](#quick-start)
- [Modes and Options](#modes-and-options)
- [Hotkeys (Ctrl+Alt+↑ / ↓)](#hotkeys-ctrlalt--down)
- [Background Autostart at Logon](#background-autostart-at-logon)
- [Working Flow](#working-flow)
- [How It Works](#how-it-works)
- [Repository Layout](#repository-layout)
- [Building from Source](#building-from-source)
- [Troubleshooting](#troubleshooting)
- [Safety and Disclaimer](#safety-and-disclaimer)
- [License](#license)

## Features

- 🌈 **10 modes** — rainbow, party, fire, ocean, sunset, pastel, aurora, breathe, static colour, off
- ⌨️ **Global hotkeys** — `Ctrl+Alt+↑` / `Ctrl+Alt+↓` cycle modes from anywhere
- 🚀 **Silent autostart** — a logon scheduled task starts the rainbow elevated with **no UAC popup** and no window
- 🎛️ **Full control** — speed, brightness, FPS, timed runs, solid colours
- 🔄 **Clean restore** — stopping normally puts your previous colour, backlight level and Windows Dynamic Lighting back exactly as they were
- 🖥️ **No drivers, no installs** — talks to the firmware through Windows' built-in WMI ACPI interface

## Compatibility

The keyboard type is read from the firmware (`0x20008 / 0x2B`):

| Type | Meaning | Supported |
|---|---|---|
| 0 | No RGB keyboard | ❌ |
| 1 | 4 zones + numpad | ✅ |
| 2 | 4 zones | ✅ |
| 3 | Per-key RGB | ❌ WMI lighting interface is inert on these — use Windows Dynamic Lighting instead |
| 4 | 1 zone + numpad | ✅ (tested: Victus 15-fa2xxx) |
| 5 | 1 zone | ✅ |

> [!NOTE]
> On single-zone keyboards (types 4/5) the whole keyboard shows one colour at a
> time, so the rainbow effect cycles that colour through the spectrum. On
> four-zone keyboards the colours are spread across the zones.

## Requirements

- Windows 10 or 11 (64-bit)
- HP Victus / OMEN laptop whose BIOS exposes the `hpqBIntM` WMI mailbox (`ACPI\PNP0C14`)
- Administrator rights (UAC) — the firmware mailbox is admin-only; every launch shows **Yes** once unless started by the logon tasks below
- For the `.ps1` version: Windows PowerShell 5.1 (built into Windows)
- For hotkeys: the included `RainbowHotkeys.exe` (.NET Framework, built into Windows)

Remove/close competing lighting apps first if colours look stuck: **SignalRGB**,
**OMEN Light Studio / OMEN Gaming Hub**.

## Quick Start

### Option A — Prebuilt exe (recommended)

1. Clone/download this repo.
2. Double-click **`rainbow.exe`**.
3. Click **Yes** on the UAC prompt (needed to talk to the firmware).
4. The keyboard starts cycling rainbow. Press **Ctrl+C** in its window to stop — your previous lighting is restored.

### Option B — PowerShell script

```powershell
powershell -ExecutionPolicy Bypass -File .\rainbow.ps1
# or, already in PowerShell:
.\rainbow.ps1 -Mode sunset -Speed 0.2 -Brightness 80
```

The script relaunches itself elevated (one UAC prompt). `Rainbow Keyboard.cmd`
is a double-click launcher for the script.

### Option C — Background helpers

| Double-click | What it does |
|---|---|
| `Rainbow Background Start.cmd` | Starts `rainbow.exe` **hidden** (party mode, speed 0.8). Approve UAC once. |
| `Rainbow Background Stop.cmd` | Stops the background rainbow **and** the hotkey daemon, then re-enables Windows Dynamic Lighting. |

There is also a Desktop shortcut, **Rainbow Background**, pointing at the Start helper.

## Modes and Options

All of these work identically in `rainbow.exe` and `rainbow.ps1`:

| Mode | Effect |
|---|---|
| `rainbow` | Hue cycles smoothly through the full spectrum *(default)* |
| `party` | Fast vivid palette: pink → orange → yellow → green → cyan → blue → purple → white |
| `fire` | Reds/oranges/yellows with flickering flame brightness |
| `ocean` | Deep blues and teals |
| `sunset` | Pink, orange, gold and purple |
| `pastel` | Soft light colours |
| `aurora` | Northern-lights greens, cyans and violets |
| `breathe` | One hue pulsing in brightness |
| `static` | One fixed colour (`-Color`) |
| `off` | Backlight off |

Palette colours blend smoothly (smoothstep) between stops, so animations pass
through intermediate shades, not just the palette colours themselves.

| Parameter | Default | Meaning |
|---|---|---|
| `-Mode` | `rainbow` | See table above |
| `-Speed` | `0.35` | Cycles per second (0.02–10) |
| `-Brightness` | `100` | 0–100 % (colours are scaled) |
| `-Color` | `#FF0044` | `#RRGGBB` for `-Mode static` |
| `-Fps` | `30` | Frames per second pushed to firmware (5–60; the link tops out ≈70–88 fps) |
| `-Duration` | `0` | Stop after N seconds (0 = run until Ctrl+C) |
| `-Keep` | off | Leave the last frame on instead of restoring previous lighting |
| `-Probe` | off | Print keyboard type, colours, backlight and a write-speed benchmark, then exit |

Examples:

```powershell
rainbow.exe -Mode rainbow                       # classic rainbow until Ctrl+C
rainbow.exe -Mode fire -Speed 0.5               # flames
rainbow.exe -Mode ocean -Speed 0.15             # slow calm waves of blue
rainbow.exe -Mode sunset -Brightness 70         # dimmer sunset
rainbow.exe -Mode static -Color '#00A3FF'       # solid colour
rainbow.exe -Mode party -Duration 30 -Keep      # 30 s party, leave it on
rainbow.exe -Mode off                           # backlight off
rainbow.exe -Probe                              # diagnostics only
```

Palette modes use per-mode speed multipliers internally (e.g. party runs at
`2 × -Speed`, pastel at `0.5 × -Speed`), fire adds a brightness flicker, and on
four-zone keyboards every zone is phase-offset so the palette waves across the
keyboard.

## Hotkeys (Ctrl+Alt+↑ / ↓)

| Keys | Action |
|---|---|
| `Ctrl+Alt+↑` | Next mode |
| `Ctrl+Alt+↓` | Previous mode |

Cycle order: `rainbow → party → fire → ocean → sunset → pastel → aurora → breathe →` (wraps).

`RainbowHotkeys.exe` is a silent, windowless daemon that registers these globally.
On each press it stops the current `rainbow.exe`, resets Dynamic Lighting state,
starts the new mode hidden with a per-mode default speed, and records the choice
in `rainbow-mode.txt` / `rainbow-hotkeys.log` (next to the exe).

> [!IMPORTANT]
> **Why not Fn+↑ / Fn+↓?** Tested with the included `KeyProbe` diagnostic: on
> this keyboard Fn+↑/↓ send *exactly the same codes as plain ↑/↓* and the Fn key
> itself never reaches Windows (the Victus backlight key is Fn+F4). No Windows
> program can distinguish Fn+arrow from a plain arrow, so Ctrl+Alt+arrow is the
> closest reliable equivalent.

## Background Autostart at Logon

Two scheduled tasks (highest privileges, so **no UAC popup at logon**):

| Task | Trigger | Action |
|---|---|---|
| `RainbowKeyboardBackground` | At logon (+10 s) | Starts `rainbow.exe -Mode party -Speed 0.8` hidden |
| `RainbowHotkeys` | At logon (+15 s) | Starts `RainbowHotkeys.exe` (the hotkey daemon) |

> [!WARNING]
> The tasks created on the original machine point at `C:\Keyboard\…`. If you
> clone the repo somewhere else, adjust `$exePath` / the daemon path in the
> commands below to your clone folder.

Create/repair both tasks once from an **elevated** PowerShell:

```powershell
$clonePath = 'C:\Keyboard'                       # <-- your clone folder
$exePath   = Join-Path $clonePath 'rainbow.exe'
$userId    = "$env:USERDOMAIN\$env:USERNAME"

# --- Rainbow task (party mode at logon) ---
$command = "Start-Process -FilePath '$exePath' -WindowStyle Hidden -ArgumentList '-Mode','party','-Speed','0.8'"
$action  = New-ScheduledTaskAction -Execute 'powershell.exe' `
    -Argument "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command `"$command`""
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $userId
$trigger.Delay = 'PT10S'
$principal = New-ScheduledTaskPrincipal -UserId $userId -LogonType Interactive -RunLevel Highest
$settings  = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries -StartWhenAvailable -ExecutionTimeLimit ([TimeSpan]::Zero)
try { $settings.Hidden = $true } catch {}
Register-ScheduledTask -TaskName 'RainbowKeyboardBackground' -Action $action `
    -Trigger $trigger -Principal $principal -Settings $settings -Force

# --- Hotkey daemon task ---
$action2  = New-ScheduledTaskAction -Execute (Join-Path $clonePath 'RainbowHotkeys.exe')
$trigger2 = New-ScheduledTaskTrigger -AtLogOn -User $userId
$trigger2.Delay = 'PT15S'
Register-ScheduledTask -TaskName 'RainbowHotkeys' -Action $action2 `
    -Trigger $trigger2 -Principal $principal -Settings $settings -Force
```

Start/stop them anytime with `Start-ScheduledTask` / `Stop-ScheduledTask`, or
see them in Task Scheduler (`taskschd.msc`).

## Working Flow

### Main animation flow

```mermaid
flowchart TD
    A["Launch rainbow.exe or rainbow.ps1<br/>Approve UAC (admin required)"] --> B["Bind hpqBIntM by path<br/>ACPI PNP0C14 instance"]
    B --> C["Query keyboard type<br/>0x20008 / 0x2B"]
    C --> D{"Supported type?<br/>1, 2, 4 or 5"}
    D -- "No (0 or 3)" --> X["Stop with explanation"]
    D -- "Yes" --> E["Read colour table + backlight<br/>0x20009 / 0x02 and 0x04"]
    E --> F["Save originals<br/>Suspend Dynamic Lighting (Ambient = 0)"]
    F --> G["Animation loop, ~30 fps<br/>HSV or palette - bytes 25+3i"]
    G --> H["Write 128-byte colour table<br/>0x20009 / 0x03"]
    H --> G
    G --> I["Ctrl+C, or -Duration elapsed"]
    I --> J{"-Keep?"}
    J -- "No" --> K["Restore original colour table,<br/>backlight byte, Dynamic Lighting"]
    J -- "Yes" --> L["Leave last frame on keyboard"]
```

### Hotkey switching flow

1. You press **Ctrl+Alt+↑/↓** anywhere in Windows.
2. `RainbowHotkeys.exe` receives `WM_HOTKEY` and steps to the next/previous mode.
3. It stops the running `rainbow.exe` and resets Dynamic Lighting to *enabled*.
4. It starts a new hidden `rainbow.exe` in the selected mode (per-mode default speed).
5. The choice is logged to `rainbow-hotkeys.log` and saved in `rainbow-mode.txt`,
   so the daemon stays in sync across restarts.

### Logon autostart flow

1. Log on → **RainbowKeyboardBackground** fires after 10 s → party rainbow, hidden.
2. 5 s later → **RainbowHotkeys** fires → hotkeys become active.
3. No UAC prompt and no windows appear, because both tasks run with
   *Run level: Highest privileges* using your already-approved credentials.

## How It Works

The keyboard is advertised to Windows as a HID LampArray, but HP's
`OMENLighting.sys` silently drops LampArray writes — so the only interface that
reaches the LEDs is **HP's BIOS firmware mailbox** in WMI, the same one OMEN
Gaming Hub / Light Studio use:

```text
root\wmi : hpqBIntM        (bind by path: ACPI\PNP0C14\0_0 — enumeration is not supported)
  Sign        = "SECU"
  Command     = 0x20008  CommandType 0x2B   keyboard type (reply byte 0)
  Command     = 0x20009  CommandType 0x02   read  colour table (128 bytes)
                         CommandType 0x03   write colour table (128 bytes)
                         CommandType 0x04   read  backlight byte (bit 7 = on)
                         CommandType 0x05   write backlight byte (0xE4 on / 0x64 off)
  Zone i colour = table bytes 25+3i .. 27+3i (R, G, B); all other bytes preserved
```

Key points:

- **Admin-only:** the mailbox instances are invisible to non-admins, hence UAC.
  `rainbow.exe` embeds a `requireAdministrator` manifest; `rainbow.ps1`
  relaunches itself elevated.
- **Dynamic Lighting arbitration:** while Windows Dynamic Lighting owns the
  keyboard (`HKCU\Software\Microsoft\Lighting\Devices\<…HID_DEVICE_SYSTEM_VHF…>\AmbientLightingEnabled = 1`)
  it re-applies its own colour. The app therefore saves that value, sets it to
  `0` while running, and restores it on exit (unless `-Keep`).
- **Animation:** frames are computed on the CPU (HSV or palette interpolation)
  and pushed as full 128-byte table writes. Measured write cost ≈ 11–14 ms,
  so 30 fps is smooth; `-Fps` up to 60 is accepted.
- **No flash writes:** only the volatile colour table is written — nothing is
  committed to keyboard flash, and exit restores the exact previous table and
  backlight byte.
- The C# hotkey daemon (`RainbowHotkeys.cs`) uses `RegisterHotKey` for
  Ctrl+Alt+↑/↓, kills/restarts `rainbow.exe` per mode change, and runs as a
  windowless WinForms app (off-screen, transparent, single-instance via mutex).

## Repository Layout

```text
C:\Keyboard\ (repo root)
├── rainbow.exe                  # prebuilt app (PS2EXE build of rainbow.ps1) — start here
├── rainbow.ps1                  # the app as a PowerShell script (same options)
├── rainbow.ico / rainbow.manifest
├── RainbowHotkeys.exe           # Ctrl+Alt+↑/↓ mode-switch daemon (prebuilt)
├── RainbowHotkeys.cs            # daemon source
├── Rainbow Background Start.cmd # start rainbow hidden (party mode)
├── Rainbow Background Stop.cmd  # stop rainbow + daemon, re-enable Dynamic Lighting
├── Rainbow Keyboard.cmd         # double-click launcher for rainbow.ps1
├── KeyProbe.cs / KeyProbe.exe   # optional diagnostic: logs keys Windows receives (Fn investigation)
├── RainbowKeyboard.cs/.exe      # legacy standalone C# port (earlier 4-mode implementation, optional)
├── rainbow.ps1.bak              # pre-palette-mode backup of the script
├── README.md
└── .gitignore                   # logs/state/backups ignored; shipped exes kept
```

Runtime files created next to the exes (git-ignored): `rainbow-mode.txt`,
`rainbow-hotkeys.log`, `keyprobe.log`.

## Building from Source

### `rainbow.exe` (PS2EXE)

```powershell
Set-PSRepository -Name PSGallery -InstallationPolicy Trusted
Install-PackageProvider -Name NuGet -MinimumVersion 2.8.5.201 -Scope CurrentUser -Force
Install-Module ps2exe -Scope CurrentUser -Force
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
Import-Module ps2exe
Invoke-ps2exe -inputFile .\rainbow.ps1 -outputFile .\rainbow.exe `
    -iconFile .\rainbow.ico -title 'Rainbow Keyboard' -requireAdmin
```

### `RainbowHotkeys.exe` (built-in .NET Framework compiler)

```powershell
& 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe' /nologo /target:winexe /platform:x64 `
    /out:RainbowHotkeys.exe /win32manifest:rainbow.manifest `
    /reference:System.Windows.Forms.dll RainbowHotkeys.cs
```

### Legacy `RainbowKeyboard.exe` (optional)

```powershell
& 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe' /nologo /target:exe /platform:x64 `
    /out:RainbowKeyboard.exe /win32manifest:rainbow.manifest `
    /reference:System.Management.dll RainbowKeyboard.cs
# usage: RainbowKeyboard.exe --mode rainbow --speed 0.5  (older 4-mode version, double-dash options)
```

## Troubleshooting

| Problem | Likely cause | Fix |
|---|---|---|
| UAC **Yes/No** popup on manual launch | Expected — admin is required | Click **Yes**. For popup-free launches use the logon tasks or `Rainbow Background Start.cmd` |
| Colours stuck / don't change | Dynamic Lighting or another lighting app owns the keyboard (SignalRGB, OMEN Light Studio), or two instances are fighting | Stop everything (`Rainbow Background Stop.cmd`), close those apps, then start once. Run `rainbow.exe -Probe` to check the mailbox answers |
| "Could not open the HP BIOS WMI mailbox" | Non-HP-WMI board, or not elevated | Run as Administrator; `-Probe` prints the return code. Type 0/3 keyboards are unsupported (see Compatibility) |
| Ctrl+Alt+↑/↓ does nothing | Daemon not running, or the combo is taken by another app | Check the `RainbowHotkeys` task is enabled/running and read `rainbow-hotkeys.log` (`Ctrl+Alt+Up=False` means the combo is registered elsewhere) |
| No autostart at logon | Task points at a moved clone folder, or task disabled | Update the task action paths (see Autostart above) or re-run the registration commands; check Task Scheduler history |
| Keyboard stays on last colour after Stop helper | Stop helper hard-kills the process | It also resets Dynamic Lighting to on, so Windows repaints within a moment. For a graceful restore use the foreground window's Ctrl+C |
| PowerShell script blocked | Execution policy | Use the provided `.cmd` launchers or `powershell -ExecutionPolicy Bypass -File .\rainbow.ps1` |

## Safety and Disclaimer

- Requires administrator rights and writes to the firmware colour table /
  backlight byte only — no flash/memory commits, and defaults restore the
  previous state on exit.
- Use at your own risk; test on your own hardware first with `-Probe`.
- Not affiliated with HP. Victus/OMEN trademarks belong to their owners.

## License

No license has been specified yet (all rights reserved by default). Add a
`LICENSE` file (e.g. MIT) before redistributing or accepting contributions.
