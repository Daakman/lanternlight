@echo off
setlocal
cd /d "%~dp0"
set "PATH=%USERPROFILE%\.unsloth\studio\bin;%USERPROFILE%\.local\bin;%USERPROFILE%\.dotnet;%PATH%"

echo Starting Claude Code in E:\Lanternlight with Unsloth Studio + Muse-Glimmer-1.5-30B-UD-Q4_K_XL...
echo (100%% local on Glamdring - $0 cloud usage)
echo.
unsloth start claude --model unsloth/Muse-Glimmer-1.5-30B-GGUF --gguf-variant UD-Q4_K_XL --tools auto %*
if errorlevel 1 (
    echo.
    echo Local coder exited with an error. Press any key to close.
    pause >nul
)
