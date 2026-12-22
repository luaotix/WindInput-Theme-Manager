@echo off
powershell.exe -NoProfile -File "%~dp0export-gallery.ps1" -Open %*
if errorlevel 1 pause
