@echo off
rem A Highland Song Japanese translation mod (HighlandSong-JP) - uninstall
setlocal
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\uninstall.ps1" %*
set ERR=%ERRORLEVEL%
echo.
pause
exit /b %ERR%
