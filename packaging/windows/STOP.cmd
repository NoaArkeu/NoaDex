@echo off
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0NoaDex.ps1" -Action Stop
if errorlevel 1 pause
