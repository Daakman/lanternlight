@echo off
REM Automated UI playthrough test: builds the project, then drives the
REM Emberreach Shell.tscn text-shell (EmberreachPlaythroughSuite.tscn) and
REM the default Game2D.tscn isometric campaign (Game2DPlaythroughSuite.tscn).
REM Exits 0 on pass, 1 on fail. No window opens.
REM Requires GODOT_EXE, or Godot under %USERPROFILE%\Godot / %ProgramFiles%\Godot.
setlocal
cd /d %~dp0
set "PROJ=%~dp0"
set "PROJ=%PROJ:~0,-1%"
if exist "%USERPROFILE%\.dotnet\dotnet.exe" set "PATH=%USERPROFILE%\.dotnet;%PATH%"
if not defined GODOT_EXE (
    if exist "%USERPROFILE%\Godot" (
        for /r "%USERPROFILE%\Godot" %%F in (Godot*_mono_win64_console.exe) do if not defined GODOT_EXE set "GODOT_EXE=%%~fF"
    )
)
if not defined GODOT_EXE (
    if exist "%ProgramFiles%\Godot" (
        for /r "%ProgramFiles%\Godot" %%F in (Godot*_mono_win64_console.exe) do if not defined GODOT_EXE set "GODOT_EXE=%%~fF"
    )
)
if not defined GODOT_EXE (
    echo Could not find a Godot Mono executable. Set GODOT_EXE.
    exit /b 1
)
dotnet build VesperInquest.csproj -v minimal
if errorlevel 1 exit /b 1
"%GODOT_EXE%" --headless --path "%PROJ%" res://EmberreachPlaythroughSuite.tscn
if errorlevel 1 exit /b 1
"%GODOT_EXE%" --headless --path "%PROJ%" res://Game2DPlaythroughSuite.tscn
exit /b %errorlevel%
