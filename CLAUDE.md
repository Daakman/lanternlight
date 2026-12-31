# Vesper Inquest

PC turn-based tactical RPG (d100 roll-under, original grimdark investigation setting).
All names, factions, and text must stay 100% original (see `design/03-ip-and-naming.md`).

## Architecture
- `data/*.json` — Single source of truth for the C# core. Cases live in `data/cases/`; the Emberreach arc in `data/campaigns/`; GameShell maps, dialogue, skirmishes, and companions live in `data/shell_content.json`. Change rules/stats here first, never hard-code them.
- `src/VesperInquest.Core/` — BCL-only C# core (no Godot deps), the only rules engine. Includes `Shell/GameShell.cs`, the headless campaign controller, `Shell/BattleController.cs`, the tactical battle subsystem it owns, `Shell/CharGenController.cs`, the character-creation subsystem it owns, `Shell/SaveLoadController.cs`, the save/load subsystem it owns, `Shell/LoadoutController.cs`, the loadout subsystem it owns, `Shell/ShellTransitions.cs`, the only gate for screen and campaign-phase changes, `Shell/ShellRuleException.cs` for expected shell guard-clause rejections, and the partial `TacticalLoop` files (`TacticalLoop.cs`, `TacticalLoopTypes.cs`, `TacticalLoopCombat.cs`, `TacticalLoopTurns.cs`, `TacticalLoopAttack.cs`, `TacticalLoopReactions.cs`, `TacticalLoopActions.cs`, `TacticalLoopAi.cs`). The retired Python prototype is preserved in git history at the tag `python-prototype-final`.
- `src/VesperInquest.Playtester/` — Headless blind-playtester CLI over `GameShell` for `@QA Bot` UX/prose audits.
- `tests/` — C# console test harness + shared parity fixtures, including the Emberreach playthrough suite. `tests/golden/` holds the committed GameShell auto-transcript used to pin shell behaviour.
- `godot/` — Godot 4.8 Mono project. `Game2D.tscn` is the default main scene: the 2D isometric rebuild over `GameShell`. `Game2D` is split across `Scripts/Game2D/Game2D.cs` (lifecycle and render), `Game2DCombat.cs`, `Game2DExploration.cs`, `Game2DScreens.cs`, and `Game2DWidgets.cs`. `Shell.tscn` / `Scripts/Shell.cs` remain the secondary text-shell. `EmberreachPlaythroughSuite.tscn` drives the Shell UI headlessly; `Game2DPlaythroughSuite.tscn` drives the isometric board.
- `design/` — Design docs (`00-decisions.md` through `18-godot-ui-shell-spec.md`).

## Systems
Dice and member state; chargen; progression and talents; corruption, fracture, powers, Lantern-Sparks, conditions, and gear; investigation and requisition; party roster and save/load; bestiary and encounters; case engine; downtime Safe House; Emberreach campaign arc; hit locations and per-location armour; tactical grid (LoS, cover, movement); tactical turn-order loop and AI; Godot C# UI shell. The v1 Silent Bell stack is retired. Burst fire, weapon jams, and critical injuries are ported into `TacticalLoop`.

## Working Rules
1. Read `design/01-design-doc.md`, `design/02-mechanics-spec.md`, and `design/04-roadmap.md` before changing mechanics.
2. Put game data changes in `data/*.json` first.
3. Rules live in `data`; behaviour changes get a fixture or test in the C# suite. The `tests/*parity_fixtures.json` files stay as expected values for the C# tests.
4. Record every mechanics decision in `design/00-decisions.md`.
5. Keep diffs small and focused; always run the test suite before finishing a change.

## Verification Commands
Run all checks at once:
- `.\Run All Checks.bat`

Or individually:
- C# tests: `dotnet run --project tests/VesperInquest.Tests`
- C# test names: `dotnet run --project tests/VesperInquest.Tests -- --list` (prints every test name, one per line, and exits 0 without running tests)
- C# filtered tests: `dotnet run --project tests/VesperInquest.Tests -- --filter "d100"` (case-insensitive substring match on test names; `--filter=d100` is also accepted). Prints matched/passed/failed counts. Exits non-zero if any matched test fails, if `--filter` is given with no value, or if zero tests match.
- Godot headless playthrough: `godot\"Run Playthrough Test.bat"` (Emberreach `Shell.tscn` text-shell + default `Game2D.tscn`)
- Godot real-input playtest: `godot/run_real_input_playtest.sh` (Linux) or `godot\"Run Real Input Playtest.bat"` (Windows). Add `--visual` / `-Visual` to capture screenshots. Details: `design/19-game2d-real-input-playtest.md`.
- Blind playtester (interactive): `dotnet run --project src/VesperInquest.Playtester`
- Blind playtester (auto transcript): `dotnet run --project src/VesperInquest.Playtester -- --auto-transcript --seed 42`
- Blind playtester (three cases): `dotnet run --project src/VesperInquest.Playtester -- --auto-transcript --seed 42 --cases 3`
- Golden transcript check: `dotnet run --project src/VesperInquest.Playtester -- --check-golden`

`@QA Bot` runs the blind-playtester CLI on any PR to audit player-facing prose, HUD, choices, Safe House, Loadout, and the tactical grid without opening Godot. Interactive mode prints only what a first-time player sees and accepts a numbered choice. `--auto-transcript --seed <N>` writes a Markdown transcript of an Emberreach walk. `--cases <N>` chooses how many cases to walk (1–3; default 1).

### Golden GameShell transcript
`tests/golden/emberreach_seed42_cases3.txt` pins `GameShell` player-facing behaviour. CI runs the Playtester with `--auto-transcript --seed 42 --cases 3` on Ubuntu and Windows and fails if stdout differs from that file. The Playtester also has a `--check-golden` mode that compares the same transcript in memory, byte for byte. The transcript is UTF-8 without BOM and LF-only; `.gitattributes` keeps `tests/golden/*.txt` on LF so a Windows checkout does not rewrite line endings. The Playtester writes the transcript as raw UTF-8 bytes so redirected stdout stays comparable across platforms.

Regenerate the golden file only when gameplay, prose, or other player-facing behaviour changes on purpose:

```
dotnet run --project src/VesperInquest.Playtester -- --write-golden
```

Do not refresh the golden transcript during a refactor. A refactor that splits or rewrites `GameShell` must keep this file byte-identical.

Run the suites rather than relying on a hardcoded count; the numbers change as tests are added.

## Current Milestone
Phases 0–3b are complete, including the tactical grid, turn-order loop, Emberreach campaign arc, and the Godot C# UI shell (`design/18-godot-ui-shell-spec.md`). The v1 Silent Bell stack is retired from the C# builds. Later depth work is listed under Phase 4 on `design/04-roadmap.md`.
