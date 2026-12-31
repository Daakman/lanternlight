# Vesper Inquest

A PC, turn-based tactical RPG: a grimdark, investigation-driven game of
d100 roll-under tests, careers, and lethal tactical combat, with an entirely
original setting. All names, factions, and text are original — no
third-party IP is used (see `design/03-ip-and-naming.md`).

## Status

**Phases 0–3b complete.** The Emberreach campaign is playable in the
2D isometric rebuild (`godot/Game2D.tscn`), which is the default Godot
main scene. The text-shell (`godot/Shell.tscn`) remains as the secondary
Control UI over the same `GameShell` controller.
The v1 Silent Bell stack is retired from the C# builds.
See `design/04-roadmap.md` for what's next.

## Decisions locked

| Decision | Choice |
|---|---|
| Players | 1–4 (hot-seat party, solo first) |
| Combat | Turn-based tactical, tabletop-style |
| Mechanics | d100 roll-under, tabletop-inspired, original setting |
| Platform | PC only |
| Engine | Godot 4 (.NET) with a BCL-only C# core, the only rules engine |

## Layout

```
data/                 Game definitions (JSON) — the single source of truth
                      for the C# core; cases in data/cases/
src/VesperInquest.Core/ C# core (dice, chargen, party, cases, tactical loop, shell transitions), no Godot deps
src/VesperInquest.Playtester/ Headless blind-playtester CLI over GameShell
tests/                C# console test harness + shared parity fixtures
godot/                Godot 4.8 Mono project (`Game2D.tscn` default; `Shell.tscn` text-shell)
design/               Design docs, mechanics spec, IP/naming guide, roadmap
VesperInquest.sln       Solution for Core, Tests, and Playtester
```

## Running it

```
# Godot build — use the launchers in godot/ ("Launch Vesper Inquest.bat"
# runs the game, "Launch Godot Editor.bat" opens the editor)

# Blind playtester
dotnet run --project src/VesperInquest.Playtester -- --auto-transcript --seed 42
```

## Tests

```
# C# (requires .NET 10 SDK):
dotnet build VesperInquest.sln
dotnet run --project tests/VesperInquest.Tests
dotnet build godot/VesperInquest.csproj -warnaserror
dotnet run --project src/VesperInquest.Playtester -- --check-golden
# Real-input Game2D playtest (headless; add --visual for screenshots):
godot/run_real_input_playtest.sh
```
The C# suite (Ubuntu and Windows), the Godot C# build, and the Godot
real-input playtest run in CI on every push
(`.github/workflows/ci.yml`). Run the suites rather than relying on a
hardcoded count; the numbers change as tests are added.

Exported Godot builds need the repo `data/` folder next to the executable or
copied to `godot/data` (`res://data`).

## How to work in this project

1. Read `design/01-design-doc.md` and `design/02-mechanics-spec.md` first.
2. Change rules in `data/*.json` first; the C# core reads data, never hard-code stats.
3. Rules live in `data`; behaviour changes get a fixture or test in the C# suite.
4. Every mechanics change gets a line in `design/00-decisions.md`.

The retired Python prototype is preserved in git history at the tag
`python-prototype-final`.
