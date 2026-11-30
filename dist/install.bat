@echo off
rem A Highland Song Japanese translation mod (HighlandSong-JP) - install
setlocal
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\install.ps1" %*
set ERR=%ERRORLEVEL%
echo.
pause
exit /b %ERR%
