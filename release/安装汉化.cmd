@echo off
chcp 65001 >nul
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0_MaoLegacyZhPatch\install.ps1" -GameRoot "%~dp0"
echo.
pause
