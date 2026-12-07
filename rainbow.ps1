#Requires -Version 5.1
<#
.SYNOPSIS
    Rainbow lighting for HP Victus / OMEN laptops with an RGB keyboard.

.DESCRIPTION
    Drives the keyboard through HP's BIOS firmware mailbox (root\wmi:hpqBIntM,
    command 0x20009), the same interface OMEN Gaming Hub / OMEN Light Studio use.
    This is the only path that actually reaches the LEDs on these machines; the
    HID LampArray the driver advertises accepts writes but ignores them.

    Because the mailbox is admin-only, the script re-launches itself elevated.

    It also suspends Windows Dynamic Lighting for this keyboard while running
    (the "AmbientLightingEnabled" value Ohman/OMEN Gaming Hub flip for arbitration)
    and puts everything back when you stop it, unless -Keep is used.

.PARAMETER Mode
    rainbow  - hue cycles through the spectrum (default)
    breathe  - one hue pulsing in brightness
    static   - a single colour from -Color
    party    - fast cycling through a vivid palette incl. white flashes
    fire     - reds/oranges/yellows with flickering flame brightness
    ocean    - blues and teals like deep water
    sunset   - pink, orange, gold and purple like a sunset sky
    pastel   - soft light colours
    aurora   - northern-lights greens, cyans and violets
    off      - backlight off

.PARAMETER Speed
    Cycles per second for rainbow / breathe. 0.35 is a calm rainbow.

.PARAMETER Brightness
    0-100. Colours are scaled by this, so 0 is dark.

.PARAMETER Color
    #RRGGBB used by -Mode static.

.PARAMETER Fps
    Frames per second to push to the firmware (5-60). The firmware link tops out
    around 60-100 writes/s, so 30 is smooth and cheap.

.PARAMETER Duration
    Stop after N seconds (0 = run until Ctrl+C).

.PARAMETER Keep
    Do not restore the previous lighting / Dynamic Lighting state on exit.
    Use this if you want the keyboard to stay on the last frame.

.PARAMETER Probe
    Print keyboard type, backlight state and a write-speed benchmark, then exit.

.EXAMPLE
    .\rainbow.ps1

.EXAMPLE
    .\rainbow.ps1 -Mode breathe -Speed 0.2 -Brightness 70

.EXAMPLE
    .\rainbow.ps1 -Mode static -Color '#00A3FF'
#>
[CmdletBinding()]
param(
    [ValidateSet('rainbow', 'breathe', 'static', 'party', 'fire', 'ocean', 'sunset', 'pastel', 'aurora', 'off')]
    [string]$Mode = 'rainbow',

    [ValidateRange(0.02, 10.0)]
    [double]$Speed = 0.15,

    [ValidateRange(0, 100)]
    [int]$Brightness = 100,

    [ValidatePattern('^#?[0-9A-Fa-f]{6}$')]
    [string]$Color = '#FF0044',

    [ValidateRange(5, 60)]
    [int]$Fps = 30,

    [ValidateRange(0, 86400)]
    [int]$Duration = 0,

    [switch]$Keep,
    [switch]$Probe,
    [switch]$NoElevate
)

$ErrorActionPreference = 'Stop'

# --------------------------------------------------------------------------
#  Elevation
# --------------------------------------------------------------------------
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
$isAdmin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

if (-not $isAdmin) {
    if ($NoElevate) {
        Write-Error 'The HP firmware mailbox needs administrator rights. Re-run this script as Administrator.'
        exit 1
    }
    Write-Host 'Requesting administrator rights (UAC prompt)...' -ForegroundColor Yellow
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"{0}"' -f $PSCommandPath))
    foreach ($key in $PSBoundParameters.Keys) {
        $value = $PSBoundParameters[$key]
        if ($value -is [System.Management.Automation.SwitchParameter]) {
            if ($value.IsPresent) { $argList += "-$key" }
        } elseif ($value -is [bool]) {
            if ($value) { $argList += "-$key" }
        } else {
            $argList += "-$key"
            $argList += ('"{0}"' -f $value)
        }
    }
    try {
        Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $argList -Wait
    } catch {
        Write-Error 'Elevation was cancelled.'
        exit 1
    }
    exit 0
}

# --------------------------------------------------------------------------
#  HP BIOS WMI mailbox
# --------------------------------------------------------------------------
$script:Sign = [byte[]](0x53, 0x45, 0x43, 0x55)   # 'SECU'
$script:Bios = $null
$script:InData = $null
$script:InvokeOptions = New-Object System.Management.InvokeMethodOptions
$script:InvokeOptions.Timeout = [TimeSpan]::MaxValue

function Connect-HpBios {
    # The class cannot be enumerated on these boards; it must be opened by
    # object path, exactly like HP's own Light Studio does.
    $candidates = New-Object System.Collections.Generic.List[string]
    $candidates.Add("ACPI\PNP0C14\0_0")
    $candidates.Add("ACPI\PNP0C14\0")
    try {
        Get-PnpDevice -ErrorAction SilentlyContinue |
            Where-Object { $_.InstanceId -like 'ACPI\PNP0C14*' } |
            ForEach-Object {
                $candidates.Add($_.InstanceId)
                $candidates.Add(($_.InstanceId + '_0'))
            }
    } catch { }

    foreach ($name in ($candidates | Select-Object -Unique)) {
        try {
            $obj = [wmi]("root\wmi:hpqBIntM.InstanceName='" + $name + "'")
            $null = $obj.Get()
            Write-Verbose "bound hpqBIntM at $name"
            return [pscustomobject]@{ Object = $obj; Instance = $name }
        } catch { }
    }
    return $null
}

function Invoke-Secu {
    param(
        [int]$Command,
        [int]$CommandType,
        [byte[]]$Payload = @(),
        [string]$Method
    )
    $script:InData['Sign']        = $script:Sign
    $script:InData['Command']     = [uint32]$Command
    $script:InData['CommandType'] = [uint32]$CommandType
    $script:InData['hpqBData']    = [byte[]]$Payload
    $script:InData['Size']        = [uint32]$Payload.Length

    $params = $script:Bios.GetMethodParameters($Method)
    $params['InData'] = $script:InData
    $result = $script:Bios.InvokeMethod($Method, $params, $script:InvokeOptions)
    $out = $result['OutData']

    [pscustomobject]@{
        ReturnCode = [uint32]$out['rwReturnCode']
        Sign       = [Text.Encoding]::ASCII.GetString([byte[]]$out['Sign'])
        Data       = [byte[]]$out['Data']
    }
}

# --------------------------------------------------------------------------
#  Colour helpers
# --------------------------------------------------------------------------
function Convert-HsvToRgb {
    param([double]$Hue, [double]$Sat = 1.0, [double]$Val = 1.0)
    $h = $Hue % 1.0
    if ($h -lt 0) { $h += 1.0 }
    $scaled = $h * 6.0
    $i = [int][Math]::Floor($scaled) % 6
    $f = $scaled - [Math]::Floor($scaled)
    $p = $Val * (1.0 - $Sat)
    $q = $Val * (1.0 - $f * $Sat)
    $t = $Val * (1.0 - (1.0 - $f) * $Sat)
    switch ($i) {
        0 { $r = $Val; $g = $t;   $b = $p }
        1 { $r = $q;   $g = $Val; $b = $p }
        2 { $r = $p;   $g = $Val; $b = $t }
        3 { $r = $p;   $g = $q;   $b = $Val }
        4 { $r = $t;   $g = $p;   $b = $Val }
        5 { $r = $Val; $g = $p;   $b = $q }
    }
    [int][Math]::Round($r * 255), [int][Math]::Round($g * 255), [int][Math]::Round($b * 255)
}

function Convert-HexToRgb {
    param([string]$Hex)
    $Hex = $Hex.TrimStart('#')
    [Convert]::ToByte($Hex.Substring(0, 2), 16),
    [Convert]::ToByte($Hex.Substring(2, 2), 16),
    [Convert]::ToByte($Hex.Substring(4, 2), 16)
}

# Curated colour palettes for the palette modes. Each entry is an RGB triplet;
# colours blend smoothly from one entry to the next and wrap around.
$script:Palettes = @{
    party  = @(@(255, 0, 64), @(255, 128, 0), @(255, 230, 0), @(0, 255, 64), @(0, 220, 255), @(0, 80, 255), @(190, 0, 255), @(255, 255, 255))
    fire   = @(@(90, 0, 0), @(190, 10, 0), @(255, 60, 0), @(255, 140, 0), @(255, 200, 40), @(255, 120, 0), @(200, 30, 0), @(120, 0, 0))
    ocean  = @(@(0, 30, 130), @(0, 80, 255), @(0, 170, 255), @(0, 230, 210), @(0, 255, 160), @(0, 190, 255), @(0, 90, 220), @(0, 40, 160))
    sunset = @(@(255, 50, 110), @(255, 85, 45), @(255, 150, 55), @(255, 210, 85), @(255, 120, 130), @(200, 70, 180), @(120, 45, 190))
    pastel = @(@(255, 165, 205), @(255, 205, 165), @(255, 240, 165), @(175, 255, 200), @(165, 225, 255), @(205, 180, 255))
    aurora = @(@(0, 255, 170), @(0, 255, 230), @(90, 200, 255), @(140, 110, 255), @(210, 80, 255), @(0, 255, 190))
}

function Get-PaletteColor {
    param(
        [array]$Palette,
        [double]$Phase
    )
    $count = $Palette.Count
    $p = $Phase % 1.0
    if ($p -lt 0) { $p += 1.0 }
    $scaled = $p * $count
    $i = [int][Math]::Floor($scaled) % $count
    $f = $scaled - [Math]::Floor($scaled)
    $f = $f * $f * (3 - 2 * $f)   # smoothstep blend between neighbouring colours
    $a = $Palette[$i]
    $b = $Palette[($i + 1) % $count]
    [int][Math]::Round($a[0] + ($b[0] - $a[0]) * $f),
    [int][Math]::Round($a[1] + ($b[1] - $a[1]) * $f),
    [int][Math]::Round($a[2] + ($b[2] - $a[2]) * $f)
}

# --------------------------------------------------------------------------
#  Connect
# --------------------------------------------------------------------------
$binding = Connect-HpBios
if (-not $binding) {
    Write-Host ''
    Write-Host 'Could not open the HP BIOS WMI mailbox (hpqBIntM).' -ForegroundColor Red
    Write-Host 'This laptop may not expose keyboard lighting through WMI.' -ForegroundColor Red
    exit 1
}
$script:Bios = $binding.Object
$script:InData = ([wmiclass]'root\wmi:hpqBDataIn').CreateInstance()

# --------------------------------------------------------------------------
#  Capabilities
# --------------------------------------------------------------------------
$typeReply = Invoke-Secu -Command 0x20008 -CommandType 0x2B -Method 'hpqBIOSInt4'
if ($typeReply.ReturnCode -ne 0 -or $typeReply.Data.Length -eq 0) {
    Write-Host ("Keyboard type query failed (rc={0})." -f $typeReply.ReturnCode) -ForegroundColor Red
    exit 1
}
$keyboardType = [int]$typeReply.Data[0]

# 0 none | 1 4-zone + numpad | 2 4-zone | 3 per-key (inert over WMI) | 4 1-zone + numpad | 5 1-zone
$zoneCount = switch ($keyboardType) {
    1 { 4 }
    2 { 4 }
    4 { 1 }
    5 { 1 }
    default { 0 }
}

if ($keyboardType -eq 0) {
    Write-Host 'The firmware reports no RGB keyboard on this machine.' -ForegroundColor Red
    exit 1
}
if ($keyboardType -eq 3) {
    Write-Host 'The firmware reports a per-key keyboard, whose WMI lighting interface is inert.' -ForegroundColor Yellow
    Write-Host 'Use Windows Dynamic Lighting (Settings > Personalization > Dynamic Lighting) instead.' -ForegroundColor Yellow
    exit 1
}

$tableReply = Invoke-Secu -Command 0x20009 -CommandType 0x02 -Method 'hpqBIOSInt128'
if ($tableReply.ReturnCode -ne 0 -or $tableReply.Data.Length -lt 128) {
    Write-Host ("Could not read the colour table (rc={0}, {1} bytes)." -f $tableReply.ReturnCode, $tableReply.Data.Length) -ForegroundColor Red
    exit 1
}
$originalTable = [byte[]]$tableReply.Data

$backlightReply = Invoke-Secu -Command 0x20009 -CommandType 0x04 -Method 'hpqBIOSInt128'
$originalBacklight = if ($backlightReply.ReturnCode -eq 0 -and $backlightReply.Data.Length -gt 0) { [int]$backlightReply.Data[0] } else { 0xE4 }

# --------------------------------------------------------------------------
#  Windows Dynamic Lighting arbitration
# --------------------------------------------------------------------------
$lightingDeviceKey = $null
$originalDynamicLighting = $null
try {
    $lightingDeviceKey = Get-ChildItem 'HKCU:\Software\Microsoft\Lighting\Devices' -ErrorAction SilentlyContinue |
        Where-Object { $_.PSChildName -like '*HID_DEVICE_SYSTEM_VHF*' } |
        Select-Object -First 1
    if ($lightingDeviceKey) {
        $current = Get-ItemProperty -Path $lightingDeviceKey.PSPath -Name 'AmbientLightingEnabled' -ErrorAction SilentlyContinue
        if ($null -ne $current -and $null -ne $current.AmbientLightingEnabled) {
            $originalDynamicLighting = [int]$current.AmbientLightingEnabled
            if ($originalDynamicLighting -ne 0) {
                Set-ItemProperty -Path $lightingDeviceKey.PSPath -Name 'AmbientLightingEnabled' -Value 0
            }
        }
    }
} catch { }

# --------------------------------------------------------------------------
#  Apply / restore
# --------------------------------------------------------------------------
$zoneLabel = if ($zoneCount -eq 4) { 'four zones' } else { 'single zone' }

function Set-BacklightByte {
    param([int]$Value)
    [void](Invoke-Secu -Command 0x20009 -CommandType 0x05 -Payload ([byte[]]@([byte]$Value, 0, 0, 0)) -Method 'hpqBIOSInt4')
    # 0xE4 = on at full level, 0x64 = off. Bit 7 is the on/off flag.
}

function Write-Colors {
    param([byte[]]$Table)
    [void](Invoke-Secu -Command 0x20009 -CommandType 0x03 -Payload $Table -Method 'hpqBIOSInt4')
}

$workingTable = [byte[]]$originalTable.Clone()

function Restore-Previous {
    try { Write-Colors $originalTable } catch { }
    try { Set-BacklightByte $originalBacklight } catch { }
    if ($lightingDeviceKey -and $null -ne $originalDynamicLighting) {
        try {
            Set-ItemProperty -Path $lightingDeviceKey.PSPath -Name 'AmbientLightingEnabled' -Value $originalDynamicLighting
        } catch { }
    }
}

# --------------------------------------------------------------------------
#  Probe
# --------------------------------------------------------------------------
if ($Probe) {
    Write-Host ''
    Write-Host 'HP keyboard lighting probe' -ForegroundColor Cyan
    Write-Host ("  firmware instance : {0}" -f $binding.Instance)
    Write-Host ("  keyboard type     : {0} ({1})" -f $keyboardType, $zoneLabel)
    Write-Host ("  backlight byte    : 0x{0:X2} (bit7={1})" -f $originalBacklight, [int](($originalBacklight -band 0x80) -ne 0))
    $zones = (0..($zoneCount - 1) | ForEach-Object {
        '{0:X2}{1:X2}{2:X2}' -f $originalTable[25 + 3 * $_], $originalTable[26 + 3 * $_], $originalTable[27 + 3 * $_]
    }) -join ' '
    Write-Host ("  current colours   : {0}" -f $zones)
    Write-Host ("  dynamic lighting  : {0}" -f $(if ($null -ne $originalDynamicLighting) { $originalDynamicLighting } else { 'n/a' }))

    $sw = [Diagnostics.Stopwatch]::StartNew()
    $iterations = 60
    for ($n = 0; $n -lt $iterations; $n++) {
        [void](Invoke-Secu -Command 0x20009 -CommandType 0x03 -Payload $workingTable -Method 'hpqBIOSInt4')
    }
    $sw.Stop()
    $ms = $sw.Elapsed.TotalMilliseconds
    Write-Host ("  write speed       : {0:N1} ms/frame ({1:N0} fps max)" -f ($ms / $iterations), (1000.0 * $iterations / $ms)) -ForegroundColor Green
    Write-Host ''
    # A probe must not leave Dynamic Lighting suspended.
    if ($lightingDeviceKey -and $null -ne $originalDynamicLighting) {
        try {
            Set-ItemProperty -Path $lightingDeviceKey.PSPath -Name 'AmbientLightingEnabled' -Value $originalDynamicLighting
        } catch { }
    }
    exit 0
}

# --------------------------------------------------------------------------
#  Run
# --------------------------------------------------------------------------
Write-Host ''
Write-Host 'HP keyboard rainbow' -ForegroundColor Cyan
Write-Host ("  controller : {0}" -f $binding.Instance)
Write-Host ("  keyboard   : type {0}, {1}" -f $keyboardType, $zoneLabel)
Write-Host ("  mode       : {0}, speed {1}/s, brightness {2}%, {3} fps" -f $Mode, $Speed, $Brightness, $Fps)
if ($lightingDeviceKey) {
    Write-Host '  dynamic lighting : suspended for this keyboard while running'
}
Write-Host '  Press Ctrl+C to stop and restore the previous lighting.' -ForegroundColor DarkGray
Write-Host ''

$staticRgb = if ($Mode -eq 'static') { Convert-HexToRgb $Color } else { $null }
$brightnessScale = [Math]::Max(0.0, [Math]::Min(1.0, $Brightness / 100.0))
$frameMs = 1000.0 / $Fps

if ($Mode -eq 'off') {
    Set-BacklightByte 0x64          # off
} else {
    Set-BacklightByte 0xE4          # on, full level
}

$stopwatch = [Diagnostics.Stopwatch]::StartNew()
$nextFrame = $stopwatch.Elapsed.TotalMilliseconds
$completed = $false

try {
    while ($true) {
        if ($Duration -gt 0 -and $stopwatch.Elapsed.TotalSeconds -ge $Duration) {
            $completed = $true
            break
        }

        $t = $stopwatch.Elapsed.TotalSeconds

        if ($Mode -eq 'off') {
            for ($z = 0; $z -lt $zoneCount; $z++) {
                $workingTable[25 + 3 * $z] = 0
                $workingTable[26 + 3 * $z] = 0
                $workingTable[27 + 3 * $z] = 0
            }
        } else {
            for ($z = 0; $z -lt $zoneCount; $z++) {
                $offset = if ($zoneCount -gt 1) { $z / [double]$zoneCount } else { 0.0 }
                switch ($Mode) {
                    'rainbow' {
                        $hue = ($t * $Speed) + $offset
                        $rgb = Convert-HsvToRgb -Hue $hue
                    }
                    'breathe' {
                        $hue = ($Speed * 0.1) + $offset
                        $level = 0.25 + 0.75 * (0.5 + 0.5 * [Math]::Sin(2 * [Math]::PI * $Speed * $t))
                        $rgb = Convert-HsvToRgb -Hue $hue -Val $level
                    }
                    'static' {
                        $rgb = $staticRgb
                    }
                    'party' {
                        $rgb = Get-PaletteColor -Palette $script:Palettes['party'] -Phase (($t * $Speed * 2.0) + $offset)
                    }
                    'fire' {
                        $rgb = Get-PaletteColor -Palette $script:Palettes['fire'] -Phase (($t * $Speed * 0.6) + $offset)
                        $flicker = 0.82 + 0.14 * [Math]::Sin($t * 23.0) + 0.10 * [Math]::Sin($t * 47.0 + 1.7)
                        if ($flicker -lt 0.55) { $flicker = 0.55 }
                        if ($flicker -gt 1.15) { $flicker = 1.15 }
                        $rgb = @(
                            [int][Math]::Min(255, $rgb[0] * $flicker),
                            [int][Math]::Min(255, $rgb[1] * $flicker),
                            [int][Math]::Min(255, $rgb[2] * $flicker)
                        )
                    }
                    'ocean' {
                        $rgb = Get-PaletteColor -Palette $script:Palettes['ocean'] -Phase (($t * $Speed * 0.7) + $offset)
                    }
                    'sunset' {
                        $rgb = Get-PaletteColor -Palette $script:Palettes['sunset'] -Phase (($t * $Speed * 0.7) + $offset)
                    }
                    'pastel' {
                        $rgb = Get-PaletteColor -Palette $script:Palettes['pastel'] -Phase (($t * $Speed * 0.5) + $offset)
                    }
                    'aurora' {
                        $rgb = Get-PaletteColor -Palette $script:Palettes['aurora'] -Phase (($t * $Speed * 0.6) + $offset)
                    }
                }
                $workingTable[25 + 3 * $z] = [byte][Math]::Round($rgb[0] * $brightnessScale)
                $workingTable[26 + 3 * $z] = [byte][Math]::Round($rgb[1] * $brightnessScale)
                $workingTable[27 + 3 * $z] = [byte][Math]::Round($rgb[2] * $brightnessScale)
            }
        }

        Write-Colors $workingTable

        $nextFrame += $frameMs
        $remaining = $nextFrame - $stopwatch.Elapsed.TotalMilliseconds
        if ($remaining -gt 1) {
            Start-Sleep -Milliseconds ([int]$remaining)
        } else {
            $nextFrame = $stopwatch.Elapsed.TotalMilliseconds
        }
    }
} finally {
    if ($Keep) {
        Write-Host ''
        Write-Host 'Stopped. Last frame left on the keyboard (-Keep).' -ForegroundColor Yellow
    } else {
        Restore-Previous
        Write-Host ''
        Write-Host 'Stopped. Previous lighting restored.' -ForegroundColor Green
    }
}
