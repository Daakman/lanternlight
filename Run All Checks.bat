@echo off
setlocal
cd /d "%~dp0"
set "PATH=%USERPROFILE%\.local\bin;%USERPROFILE%\.dotnet;%PATH%"

echo [1/4] Running Python tests...
uv run --with pytest pytest prototype/tests -q
if errorlevel 1 exit /b 1

echo.
echo [2/4] Running C# tests...
dotnet run --project tests/Lanternfall.Tests
if errorlevel 1 exit /b 1

echo.
echo [3/4] Running Godot headless UI playthrough suites (Emberreach Shell + Game2D)...
call "%~dp0godot\Run Playthrough Test.bat"
if errorlevel 1 exit /b 1
call "%~dp0godot\Run Real Input Playtest.bat"
if errorlevel 1 exit /b 1

echo.
echo [4/4] Running blind-playtester golden transcript check...
python tests\check_golden_transcript.py
if errorlevel 1 exit /b 1

echo.
echo ALL CHECKS PASSED.
exit /b 0
