@echo off
setlocal
set "FLASHFIRERGB_EXE=%~dp0standalone\FlashfireRGB.exe"
if not exist "%FLASHFIRERGB_EXE%" set "FLASHFIRERGB_EXE=%~dp0app\FlashfireRGB.exe"
if not exist "%FLASHFIRERGB_EXE%" (
 echo FlashfireRGB executable missing.
 exit /b 1
)
if exist "C:\dev\dotnet-sdk\dotnet.exe" set "DOTNET_ROOT=C:\dev\dotnet-sdk"
powershell.exe -NoProfile -Command "Start-Process -FilePath $env:FLASHFIRERGB_EXE -Verb RunAs"
