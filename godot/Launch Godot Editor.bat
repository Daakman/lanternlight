@echo off
REM Lanternfall launcher. Finds the .NET runtime under %USERPROFILE%\.dotnet
REM and the Godot Mono executable under %USERPROFILE%\Godot or %ProgramFiles%\Godot.
REM Override either with the GODOT_EXE environment variable.
set "DOTNET_ROOT=%USERPROFILE%\.dotnet"
if exist "%DOTNET_ROOT%\dotnet.exe" set "PATH=%DOTNET_ROOT%;%PATH%"
REM Search recursively: a quoted wildcard in a FOR loop never expands,
REM so use FOR /R with an unquoted file pattern instead.
if not defined GODOT_EXE (
    if exist "%USERPROFILE%\Godot" (
        for /r "%USERPROFILE%\Godot" %%F in (Godot*_mono_win64.exe) do if not defined GODOT_EXE set "GODOT_EXE=%%~fF"
    )
)
if not defined GODOT_EXE (
    if exist "%ProgramFiles%\Godot" (
        for /r "%ProgramFiles%\Godot" %%F in (Godot*_mono_win64.exe) do if not defined GODOT_EXE set "GODOT_EXE=%%~fF"
    )
)
if not defined GODOT_EXE where godot >nul 2>&1 && set "GODOT_EXE=godot"
if not defined GODOT_EXE (
    echo Could not find a Godot Mono executable.
    echo Install Godot 4.x Mono under %%USERPROFILE%%\Godot, or set GODOT_EXE.
    pause
    exit /b 1
)
start "" "%GODOT_EXE%" --editor --path "%~dp0"
