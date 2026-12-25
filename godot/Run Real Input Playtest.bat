@echo off
REM Real-input Game2D playtest. Defaults to fast headless mode.
REM Pass --visual to capture screenshots. Extra args are forwarded.
setlocal
cd /d %~dp0
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0run_real_input_playtest.ps1" %*
exit /b %errorlevel%
