# Lanternfall

A PC, turn-based tactical RPG: a grimdark, investigation-driven game of
d100 roll-under tests, careers, and lethal tactical combat, with an entirely
original setting. All names, factions, and text are original — no
third-party IP is used (see `design/03-ip-and-naming.md`).

## Status

**Phases 0–3b complete.** The Emberreach campaign is playable in the
Godot C# shell (`godot/Shell.tscn`). A fresh 2D isometric rebuild lives
at `godot/Game2D.tscn` and is driven by the same `GameShell` controller.
The old Silent Bell Godot demo (`Main.tscn` and its world/playthrough
suite) is retired. "The Silent Bell" remains available through the text
CLI and Tkinter GUI. See `design/04-roadmap.md` for what's next.

## Decisions locked

| Decision | Choice |
|---|---|
| Players | 1–4 (hot-seat party, solo first) |
| Combat | Turn-based tactical, tabletop-style |
| Mechanics | d100 roll-under, tabletop-inspired, original setting |
| Platform | PC only |
| Engine | Godot 4 (.NET) with a BCL-only C# core; Python prototype is the reference implementation |

## Layout

```
data/                 Game definitions (JSON) — the single source of truth
                      for both engines; adventures in data/adventures/
prototype/            Python reference implementation (rules engine, CLI)
gui/                  Tkinter front-end over the Python engine
src/Lanternfall.Core/ C# core (dice, characters, combat, adventure), no Godot deps
src/Lanternfall.Playtester/ Headless blind-playtester CLI over GameShell
tests/                C# console test harness + shared parity fixtures
playtest/             Balance harness (20-seed strategy runs)
godot/                Godot 4.8 Mono project (`Shell.tscn` + `Game2D.tscn`)
design/               Design docs, mechanics spec, IP/naming guide, roadmap
Lanternfall.sln       Solution for Core, Tests, and Playtester
```

## Running it

```
# Adventure CLI (interactive)
python -m prototype.adventure --seed 42

# Phase 1 combat demo (scripted)
python -m prototype.main --demo --seed 42

# Tkinter GUI
python -m gui.app

# Godot build — use the launchers in godot/ ("Launch Lanternfall Game.bat"
# runs the game, "Launch Godot Editor.bat" opens the editor)
```

## Tests

```
python -m pytest prototype/tests -q
# C# (requires .NET 10 SDK):
dotnet build Lanternfall.sln
dotnet run --project tests/Lanternfall.Tests
dotnet build godot/Lanternfall.csproj -warnaserror
```
The Python suite, C# suite (Ubuntu and Windows), Godot C# build, and
Python/C# differential parity run in CI on every push
(`.github/workflows/ci.yml`). Run the suites rather than relying on a
hardcoded count; the numbers change as tests are added.

Exported Godot builds need the repo `data/` folder next to the executable or
copied to `godot/data` (`res://data`).

## How to work in this project

1. Read `design/01-design-doc.md` and `design/02-mechanics-spec.md` first.
2. Change rules in `data/*.json` first; both engines read data, never hard-code stats.
3. Keep the Python and C# engines in lock-step: shared behaviour gets a
   parity fixture in `tests/parity_fixtures.json` or a mirrored test.
4. Every mechanics change gets a line in `design/00-decisions.md`.
