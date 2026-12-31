@echo off
REM Vesper Inquest launcher. Requires GODOT_EXE, or a Godot Mono install under
REM %USERPROFILE%\Godot or %ProgramFiles%\Godot. Does not search other users'
REM profiles and does not fall back to a bare `godot` on PATH.
if not defined GODOT_EXE (
    if exist "%USERPROFILE%\Godot" (
        for /r "%USERPROFILE%\Godot" %%F in (Godot*_mono_win64_console.exe) do if not defined GODOT_EXE set "GODOT_EXE=%%~fF"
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
if not defined GODOT_EXE (
    echo Could not find a Godot Mono executable.
    echo Set GODOT_EXE to the Godot 4.x Mono console executable, or install it under %USERPROFILE%\Godot.
    pause
    exit /b 1
)
set "DOTNET_ROOT=%USERPROFILE%\.dotnet"
if exist "%DOTNET_ROOT%\dotnet.exe" set "PATH=%DOTNET_ROOT%;%PATH%"
set "PROJECT_DIR=%~dp0"
set "PROJECT_DIR=%PROJECT_DIR:~0,-1%"
echo Launching: "%GODOT_EXE%" --path "%PROJECT_DIR%"
"%GODOT_EXE%" --editor --path "%PROJECT_DIR%"
echo.
echo Godot has exited. Press any key to close this window.
pause >nul
