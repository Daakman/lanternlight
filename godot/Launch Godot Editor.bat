@echo off
REM Lanternfall launcher. Finds the .NET runtime under %USERPROFILE%\.dotnet
REM and the Godot Mono executable under %USERPROFILE%\Godot (or C:\Users).
REM Override either with the GODOT_EXE environment variable.
REM Runs Godot in the foreground via the console executable so errors stay
REM visible instead of the window flashing shut.
REM Some contexts (certain terminals, shortcuts) do not set USERPROFILE;
REM derive the profile folder from whoami instead. This must stay at top
REM level: a for /f command inside an if (...) block breaks cmd parsing.
for /f "tokens=2 delims=\" %%U in ('whoami') do if not defined USERPROFILE set "USERPROFILE=C:\Users\%%U"
set "DOTNET_ROOT=%USERPROFILE%\.dotnet"
if exist "%DOTNET_ROOT%\dotnet.exe" set "PATH=%DOTNET_ROOT%;%PATH%"
REM Prefer the console executable (errors print to this window); fall back
REM to the plain GUI executable. A quoted wildcard in a FOR loop never
REM expands, so use FOR /R with an unquoted file pattern instead.
if not defined GODOT_EXE (
    if exist "%USERPROFILE%\Godot" (
        for /r "%USERPROFILE%\Godot" %%F in (Godot*_mono_win64_console.exe) do if not defined GODOT_EXE set "GODOT_EXE=%%~fF"
    )
)
if not defined GODOT_EXE (
    if exist "C:\Users" (
        for /r "C:\Users" %%F in (Godot*_mono_win64_console.exe) do if not defined GODOT_EXE set "GODOT_EXE=%%~fF"
    )
)
if not defined GODOT_EXE (
    if exist "%USERPROFILE%\Godot" (
        for /r "%USERPROFILE%\Godot" %%F in (Godot*_mono_win64.exe) do if not defined GODOT_EXE set "GODOT_EXE=%%~fF"
    )
)
if not defined GODOT_EXE (
    if exist "%ProgramFiles%\Godot" (
        for /r "%ProgramFiles%\Godot" %%F in (Godot*_mono_win64_console.exe) do if not defined GODOT_EXE set "GODOT_EXE=%%~fF"
    )
)
if not defined GODOT_EXE where godot >nul 2>&1 && set "GODOT_EXE=godot"
if not defined GODOT_EXE (
    echo Could not find a Godot Mono executable.
    echo Install Godot 4.x Mono under %USERPROFILE%\Godot, or set GODOT_EXE.
    pause
    exit /b 1
)
REM %~dp0 ends in a backslash; strip it or it escapes the closing quote.
set "PROJECT_DIR=%~dp0"
set "PROJECT_DIR=%PROJECT_DIR:~0,-1%"
echo Launching: "%GODOT_EXE%" --path "%PROJECT_DIR%"
"%GODOT_EXE%" --editor --path "%PROJECT_DIR%"
echo.
echo Godot has exited. Press any key to close this window.
pause >nul
