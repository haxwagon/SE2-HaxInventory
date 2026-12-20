@echo off
pwsh -NoProfile -ExecutionPolicy Bypass -File "%~dp0Start-Mod.ps1" -WithPlugin
if errorlevel 1 pause
