@echo off
rem Double-click to run the keyboard rainbow. It will ask for administrator rights.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0rainbow.ps1" %*
