@echo off
setlocal
cd /d "%~dp0"
set "PATH=%USERPROFILE%\.local\bin;%USERPROFILE%\.dotnet;%PATH%"

echo [1/3] Running Python tests...
uv run --with pytest pytest prototype/tests -q
if errorlevel 1 exit /b 1

echo.
echo [2/3] Running C# tests...
dotnet run --project tests/Lanternfall.Tests
if errorlevel 1 exit /b 1

echo.
echo [3/3] Running Godot headless UI playthrough suite...
call "%~dp0godot\Run Playthrough Test.bat"
if errorlevel 1 exit /b 1

echo.
echo ALL CHECKS PASSED.
exit /b 0
