@echo off
REM Automated UI playthrough test: builds the project, then drives the
REM real Godot UI headlessly through "The Silent Bell" (PlaythroughSuite.tscn)
REM and the Emberreach Shell.tscn campaign (EmberreachPlaythroughSuite.tscn).
REM Exits 0 on pass, 1 on fail. No window opens.
set "USERPROFILE=C:\Users\Player"
set "APPDATA=C:\Users\Player\AppData\Roaming"
set "LOCALAPPDATA=C:\Users\Player\AppData\Local"
set "HOME=C:\Users\Player"
set "HOMEDRIVE=C:"
set "HOMEPATH=\Users\Daakman"
set "ProgramFiles=C:\Program Files"
set "ProgramFiles(x86)=C:\Program Files (x86)"
set "ProgramW6432=C:\Program Files"
set "PATH=C:\Users\Player\.dotnet;%PATH%"
set "DOTNET_ROOT=C:\Users\Player\.dotnet"
cd /d %~dp0
set "PROJ=%~dp0"
set "PROJ=%PROJ:~0,-1%"
C:\Users\Player\.dotnet\dotnet.exe build Lanternfall.csproj -v minimal
if errorlevel 1 exit /b 1
"C:\Users\Player\Godot\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe" --headless --path "%PROJ%" res://PlaythroughSuite.tscn
if errorlevel 1 exit /b 1
"C:\Users\Player\Godot\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe" --headless --path "%PROJ%" res://EmberreachPlaythroughSuite.tscn
exit /b %errorlevel%
