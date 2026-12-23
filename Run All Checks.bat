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
echo [3/4] Running Godot headless UI playthrough suites (Silent Bell + Emberreach Shell)...
call "%~dp0godot\Run Playthrough Test.bat"
if errorlevel 1 exit /b 1

echo.
echo [4/4] Running blind-playtester auto transcript...
dotnet run --project src\Lanternfall.Playtester -- --auto-transcript --seed 42 >nul
if errorlevel 1 exit /b 1

echo.
echo ALL CHECKS PASSED.
exit /b 0
