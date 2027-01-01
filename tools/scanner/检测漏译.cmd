@echo off
setlocal
chcp 65001 >nul
set "TOOL_ROOT=%~dp0"
if "%TOOL_ROOT:~-1%"=="\" set "TOOL_ROOT=%TOOL_ROOT:~0,-1%"
set "PS_SCRIPT=%TOOL_ROOT%\_MaoLegacyZhScanner\scan.ps1"
if not exist "%PS_SCRIPT%" (
  echo [错误] 未找到 _MaoLegacyZhScanner\scan.ps1。
  echo 请确认已完整解压 MaoLegacyZH-Scanner.zip，保留 _MaoLegacyZhScanner 子文件夹。
  echo.
  pause
  exit /b 1
)
set "PS_EXE=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%PS_EXE%" set "PS_EXE=powershell.exe"
"%PS_EXE%" -NoProfile -ExecutionPolicy Bypass -File "%PS_SCRIPT%"
set "EXIT_CODE=%ERRORLEVEL%"
echo.
if not "%EXIT_CODE%"=="0" (
  echo [失败] 漏译扫描未完成，退出码：%EXIT_CODE%
)
pause
exit /b %EXIT_CODE%
