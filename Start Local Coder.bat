@echo off
setlocal
cd /d "%~dp0"
set "PATH=%USERPROFILE%\.unsloth\studio\bin;%USERPROFILE%\.local\bin;%USERPROFILE%\.dotnet;%PATH%"

echo Starting local Claude Code with Unsloth Studio + Muse-Glimmer-1.5-30B-UD-Q4_K_XL...
echo Local tools stay interactive; nothing is auto-approved.
echo.
set "CLAUDE_CODE_ATTRIBUTION_HEADER=0"
unsloth start claude --model unsloth/Muse-Glimmer-1.5-30B-GGUF --gguf-variant UD-Q4_K_XL --exclude-dynamic-system-prompt-sections %*
if errorlevel 1 (
    echo.
    echo Local coder exited with an error. Press any key to close.
    pause >nul
)
