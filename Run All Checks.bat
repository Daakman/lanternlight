@echo off
setlocal
cd /d "%~dp0"
set "PATH=%USERPROFILE%\.local\bin;%USERPROFILE%\.dotnet;%PATH%"

echo [1/3] Running C# tests...
dotnet run --project tests/VesperInquest.Tests
if errorlevel 1 exit /b 1

echo.
echo [2/3] Running Godot headless UI playthrough suites (Emberreach Shell + Game2D)...
call "%~dp0godot\Run Playthrough Test.bat"
if errorlevel 1 exit /b 1
call "%~dp0godot\Run Real Input Playtest.bat"
if errorlevel 1 exit /b 1

echo.
echo [3/3] Running blind-playtester golden transcript check...
dotnet run --project src/VesperInquest.Playtester -- --check-golden
if errorlevel 1 exit /b 1

echo.
echo ALL CHECKS PASSED.
exit /b 0
