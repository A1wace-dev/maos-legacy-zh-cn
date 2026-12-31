@echo off
setlocal
chcp 65001 >nul
set "PATCH_ROOT=%~dp0"
if "%PATCH_ROOT:~-1%"=="\" set "PATCH_ROOT=%PATCH_ROOT:~0,-1%"
set "PS_SCRIPT=%PATCH_ROOT%\_MaoLegacyZhPatch\install.ps1"
if not exist "%PS_SCRIPT%" (
  echo [错误] 未找到 _MaoLegacyZhPatch\install.ps1。
  echo 请确认你下载的是 Releases 中的正式补丁压缩包（MaoLegacyZH-*.zip），而非 GitHub 源码包，
  echo 并已保留完整文件夹结构解压到 China.exe 所在目录。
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
  echo [失败] 汉化安装未完成，退出码：%EXIT_CODE%
)
pause
exit /b %EXIT_CODE%
