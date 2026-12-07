@echo off
rem Start rainbow.exe hidden in the background. Approve the UAC prompt.
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~dp0rainbow.exe' -WindowStyle Hidden -ArgumentList '-Mode','party','-Speed','0.8'"
