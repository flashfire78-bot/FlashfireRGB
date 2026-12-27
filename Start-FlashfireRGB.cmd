@echo off
setlocal
if exist "%~dp0standalone\FlashfireRGB.exe" (
  start "" "%~dp0standalone\FlashfireRGB.exe" %*
  exit /b 0
)
if exist "C:\dev\dotnet-sdk\dotnet.exe" set "DOTNET_ROOT=C:\dev\dotnet-sdk"
if exist "%~dp0app\FlashfireRGB.exe" (
  start "" "%~dp0app\FlashfireRGB.exe" %*
  exit /b 0
)
echo FlashfireRGB executable missing. See README.md.
pause
