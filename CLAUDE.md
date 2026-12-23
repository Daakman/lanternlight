# Lanternfall (E:\Lanternlight)

PC turn-based tactical RPG (d100 roll-under, original grimdark investigation setting).
All names, factions, and text must stay 100% original (see `design/03-ip-and-naming.md`).

## Architecture
- `data/*.json` — Single source of truth for both engines; adventures live in `data/adventures/`. Change rules/stats here first, never hard-code them.
- `prototype/` — Python reference rules engine + CLI.
- `gui/` — Tkinter front-end over the Python engine.
- `src/Lanternfall.Core/` — BCL-only C# core (no Godot deps). Keep in lock-step with `prototype/`.
- `tests/` — C# console test harness + `tests/parity_fixtures.json`.
- `godot/` — Godot 4.8 Mono project (top-down 2D isometric UI shell over `Lanternfall.Core`).
- `design/` — Design docs (`00-decisions.md`, `01-design-doc.md`, `02-mechanics-spec.md`, `03-ip-and-naming.md`, `04-roadmap.md`).

## Working Rules
1. Read `design/01-design-doc.md`, `design/02-mechanics-spec.md`, and `design/04-roadmap.md` before changing mechanics.
2. Put game data changes in `data/*.json` first.
3. Keep Python (`prototype/`) and C# (`src/Lanternfall.Core/`) in parity; add or update `tests/parity_fixtures.json` or mirrored tests for shared rules.
4. Record every mechanics decision in `design/00-decisions.md`.
5. Keep diffs small and focused; always run the test suite before finishing a change.

## Verification Commands
Run all checks at once:
- `.\Run All Checks.bat`

Or individually:
- Python tests: `uv run --with pytest pytest prototype/tests -q`
- Python lint: `uv run --with ruff ruff check prototype gui playtest`
- C# tests: `dotnet run --project tests/Lanternfall.Tests`
- Godot headless playthrough: `godot\"Run Playthrough Test.bat"`

## Current Milestone
Phases 0–3a are complete. Next on `design/04-roadmap.md`:
- **Phase 3b:** Tile-tactical combat on the isometric grid (grid, movement, range bands, cover, initiative UI, enemy AI) replacing the auto-fight.
