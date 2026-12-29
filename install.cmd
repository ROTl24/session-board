@echo off
if not exist "%~dp0tools\install.ps1" goto zip
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\install.ps1"
if not errorlevel 1 exit /b 0
pause
exit /b 1
:zip
chcp 65001 >nul
echo 先把下载的 ZIP 整个解压出来，再双击里面的 install.cmd
pause
exit /b 1
