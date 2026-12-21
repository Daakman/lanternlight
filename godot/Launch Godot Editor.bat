@echo off
REM Lanternfall: launch the Godot editor with the .NET 10 runtime on the path.
REM The SDK lives in %USERPROFILE%\.dotnet (not the system install), so set
REM DOTNET_ROOT first or Godot Mono cannot find a compatible runtime.
set "DOTNET_ROOT=C:\Users\Player\.dotnet"
set "PATH=C:\Users\Player\.dotnet;%PATH%"
start "" "C:\Users\Player\Godot\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64.exe" --path "%~dp0"
