#!/usr/bin/env bash
# Real-input Game2D playtest runner for Linux.
# Fast headless mode is the default. Pass --visual to capture PNG screenshots
# through xvfb-run and a software OpenGL driver.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PROJ="$ROOT/godot"
MODE="all"
VISUAL=0
DEEP=0
BOTH=0
SEED=42
WIDTH="${LANTERNFALL_PLAYTEST_WIDTH:-1280}"
HEIGHT="${LANTERNFALL_PLAYTEST_HEIGHT:-720}"
FUZZ_SEEDS="${LANTERNFALL_FUZZ_SEEDS:-2}"
FUZZ_STEPS="${LANTERNFALL_FUZZ_STEPS:-36}"
ARTIFACT_DIR="${LANTERNFALL_ARTIFACT_DIR:-$ROOT/playtest-artifacts}"
SCREENSHOT_DIR="${LANTERNFALL_SCREENSHOT_DIR:-}"
REPORT="${LANTERNFALL_REPORT:-}"
SCREENSHOT_EXPLICIT=0
REPORT_EXPLICIT=0
ARTIFACT_EXPLICIT=0
if [[ -n "${LANTERNFALL_SCREENSHOT_DIR:-}" ]]; then SCREENSHOT_EXPLICIT=1; fi
if [[ -n "${LANTERNFALL_REPORT:-}" ]]; then REPORT_EXPLICIT=1; fi

usage() {
  cat <<'EOF'
Usage: godot/run_real_input_playtest.sh [options]

  --visual              Capture PNG screenshots with xvfb-run + OpenGL
  --headless            Force headless mode (default)
  --mode=walk|fuzz|all  Scenario selection (default all)
  --seed=N              Walkthrough seed (default 42)
  --width=N --height=N  Viewport size (defaults 1280x720)
  --resolution=WxH      Viewport size shorthand
  --both-resolutions    Also walk 1280x720 and 1920x1080
  --fuzz-seeds=N        Number of fuzz seeds
  --fuzz-steps=N        Max steps per fuzz seed
  --deep                Deeper local fuzz (8 seeds, 160 steps)
  --screenshot-dir=DIR  PNG output directory
  --report=PATH         JSON report path
  --artifact-dir=DIR    Default artifact directory
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --visual) VISUAL=1; shift ;;
    --headless) VISUAL=0; shift ;;
    --mode=*) MODE="${1#*=}"; shift ;;
    --mode) MODE="${2:-}"; shift 2 ;;
    --seed=*) SEED="${1#*=}"; shift ;;
    --seed) SEED="${2:-}"; shift 2 ;;
    --width=*) WIDTH="${1#*=}"; shift ;;
    --width) WIDTH="${2:-}"; shift 2 ;;
    --height=*) HEIGHT="${1#*=}"; shift ;;
    --height) HEIGHT="${2:-}"; shift 2 ;;
    --resolution=*)
      IFS='xX' read -r WIDTH HEIGHT <<<"${1#*=}"
      shift
      ;;
    --resolution)
      IFS='xX' read -r WIDTH HEIGHT <<<"${2:-}"
      shift 2
      ;;
    --both-resolutions) BOTH=1; shift ;;
    --fuzz-seeds=*) FUZZ_SEEDS="${1#*=}"; shift ;;
    --fuzz-seeds) FUZZ_SEEDS="${2:-}"; shift 2 ;;
    --fuzz-steps=*) FUZZ_STEPS="${1#*=}"; shift ;;
    --fuzz-steps) FUZZ_STEPS="${2:-}"; shift 2 ;;
    --deep) DEEP=1; shift ;;
    --screenshot-dir=*) SCREENSHOT_DIR="${1#*=}"; SCREENSHOT_EXPLICIT=1; shift ;;
    --screenshot-dir) SCREENSHOT_DIR="${2:-}"; SCREENSHOT_EXPLICIT=1; shift 2 ;;
    --report=*) REPORT="${1#*=}"; REPORT_EXPLICIT=1; shift ;;
    --report) REPORT="${2:-}"; REPORT_EXPLICIT=1; shift 2 ;;
    --artifact-dir=*) ARTIFACT_DIR="${1#*=}"; ARTIFACT_EXPLICIT=1; shift ;;
    --artifact-dir) ARTIFACT_DIR="${2:-}"; ARTIFACT_EXPLICIT=1; shift 2 ;;
    -h|--help) usage; exit 0 ;;
    *) echo "Unknown argument: $1" >&2; usage; exit 2 ;;
  esac
done

find_godot() {
  if [[ -n "${GODOT_EXE:-}" && -x "${GODOT_EXE}" ]]; then
    echo "$GODOT_EXE"
    return
  fi
  local candidate
  for candidate in \
    "$(command -v godot 2>/dev/null || true)" \
    "$(command -v godot4 2>/dev/null || true)" \
    "$HOME/Godot/Godot_v4.8-stable_mono_linux.x86_64" \
    "$HOME/Godot/Godot_v4.8-stable_mono_linux_x86_64/Godot_v4.8-stable_mono_linux.x86_64"
  do
    if [[ -n "$candidate" && -x "$candidate" ]]; then
      echo "$candidate"
      return
    fi
  done
  local found
  found="$(find "$HOME/Godot" /opt /usr/local -type f \( -name 'Godot*_mono*' -o -name 'godot*' \) -perm -111 2>/dev/null | head -n 1 || true)"
  if [[ -n "$found" ]]; then
    echo "$found"
    return
  fi
  echo "Could not find a Godot Mono executable. Set GODOT_EXE." >&2
  exit 1
}

case "$MODE" in
  walk|fuzz|all) ;;
  *) echo "Invalid --mode '$MODE'; expected walk, fuzz, or all." >&2; exit 2 ;;
esac
if [[ "$MODE" == "fuzz" && "$FUZZ_SEEDS" -le 0 ]]; then
  echo "--fuzz-seeds must be at least 1 in fuzz mode." >&2
  exit 2
fi

if [[ "$SCREENSHOT_EXPLICIT" -eq 0 ]]; then SCREENSHOT_DIR="$ARTIFACT_DIR/screenshots"; fi
if [[ "$REPORT_EXPLICIT" -eq 0 ]]; then REPORT="$ARTIFACT_DIR/report.json"; fi

GODOT="$(find_godot)"
mkdir -p "$ARTIFACT_DIR" "$SCREENSHOT_DIR" "$(dirname "$REPORT")"
rm -f "$REPORT"
if [[ -d "$SCREENSHOT_DIR" ]]; then
  find "$SCREENSHOT_DIR" -type f -name '*.png' -delete
fi

dotnet build "$PROJ/Lanternfall.csproj" -warnaserror -v minimal

ARGS=(
  --path "$PROJ"
  res://Game2DRealInputSuite.tscn
  --
  "--mode=$MODE"
  "--seed=$SEED"
  "--width=$WIDTH"
  "--height=$HEIGHT"
  "--fuzz-seeds=$FUZZ_SEEDS"
  "--fuzz-steps=$FUZZ_STEPS"
  "--screenshot-dir=$SCREENSHOT_DIR"
  "--report=$REPORT"
  "--artifact-dir=$ARTIFACT_DIR"
)
if [[ "$BOTH" -eq 1 ]]; then ARGS+=(--both-resolutions); fi
if [[ "$DEEP" -eq 1 ]]; then ARGS+=(--deep); fi

LOG="$ARTIFACT_DIR/godot-real-input.log"
run_godot() {
  if [[ "$VISUAL" -eq 1 ]]; then
    local screen_w="$WIDTH"
    local screen_h="$HEIGHT"
    if [[ "$BOTH" -eq 1 ]]; then
      if [[ "$screen_w" -lt 1920 ]]; then screen_w=1920; fi
      if [[ "$screen_h" -lt 1080 ]]; then screen_h=1080; fi
    fi
    if command -v xvfb-run >/dev/null 2>&1; then
      xvfb-run -a -s "-screen 0 ${screen_w}x${screen_h}x24" \
        "$GODOT" --audio-driver Dummy --rendering-driver opengl3 --display-driver x11 "${ARGS[@]}"
    else
      "$GODOT" --audio-driver Dummy --rendering-driver opengl3 "${ARGS[@]}"
    fi
  else
    "$GODOT" --headless "${ARGS[@]}"
  fi
}

set +e
run_godot 2>&1 | tee "$LOG"
STATUS=${PIPESTATUS[0]}
set -e

GODOT_ERRORS="$(grep -E 'ERROR:|SCRIPT ERROR|Unhandled exception|Failed to load script|ERR_CANT_OPEN' "$LOG" || true)"
ERROR_COUNT=0
if [[ -n "$GODOT_ERRORS" ]]; then
  ERROR_COUNT="$(printf '%s\n' "$GODOT_ERRORS" | grep -c . || true)"
fi

python3 - "$REPORT" "$ERROR_COUNT" "$STATUS" <<'PY'
import json, sys
path, error_count, status = sys.argv[1], int(sys.argv[2]), int(sys.argv[3])
try:
    with open(path, encoding="utf-8") as handle:
        report = json.load(handle)
except FileNotFoundError:
    report = {"status": "fail", "errors": {"messages": ["report.json missing"]}}
errors = report.setdefault("errors", {})
errors["godot"] = error_count
if error_count:
    report["status"] = "fail"
    errors.setdefault("messages", []).append(f"{error_count} Godot error line(s) in the runner log")
if status != 0:
    report["status"] = "fail"
with open(path, "w", encoding="utf-8") as handle:
    json.dump(report, handle, indent=2)
    handle.write("\n")
print(f"Updated {path} (godot errors: {error_count}, exit: {status})")
if report.get("status") != "pass" or status != 0 or error_count:
    sys.exit(1)
PY
