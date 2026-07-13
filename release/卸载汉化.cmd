@echo off
chcp 65001 >nul
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0_MaoLegacyZhPatch\uninstall.ps1" -GameRoot "%~dp0"
echo.
pause
