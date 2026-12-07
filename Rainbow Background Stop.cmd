@echo off
rem Stop the background rainbow.exe (approve the UAC prompt) and hand the
rem keyboard back to Windows Dynamic Lighting.
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "Start-Process taskkill -Verb RunAs -Wait -ArgumentList '/IM rainbow.exe /F'"
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "Start-Process taskkill -Verb RunAs -Wait -ArgumentList '/IM RainbowHotkeys.exe /F'"
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "$d = Get-ChildItem 'HKCU:\Software\Microsoft\Lighting\Devices' | Where-Object { $_.PSChildName -like '*HID_DEVICE_SYSTEM_VHF*' } | Select-Object -First 1; if ($d) { Set-ItemProperty -Path $d.PSPath -Name 'AmbientLightingEnabled' -Value 1 }"
