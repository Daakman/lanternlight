@echo off
REM Lanternfall: open the project in the Godot editor (press F5 / Play to run).
REM Sets DOTNET_ROOT first so Godot Mono finds the .NET 10 runtime.
set "DOTNET_ROOT=C:\Users\Player\.dotnet"
set "PATH=C:\Users\Player\.dotnet;%PATH%"
start "" "C:\Users\Player\Godot\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64.exe" --path "%~dp0"
