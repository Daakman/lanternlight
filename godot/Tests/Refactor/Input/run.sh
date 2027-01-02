#!/usr/bin/env bash
# Headless Stage 4 Input suite. Deterministic; no manual play.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../../../.." && pwd)"
GODOT="${GODOT_EXE:-godot}"
dotnet build "$ROOT/godot/VesperInquest.csproj" -warnaserror -v minimal
"$GODOT" --headless --path "$ROOT/godot" res://Tests/Refactor/Input/InputRefactorSuite.tscn
