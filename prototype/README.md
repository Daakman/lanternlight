# Python reference rules engine

The `prototype/` package is the Python reference implementation of
Lanternfall's rules. The C# core in `src/Lanternfall.Core/` stays in
lock-step with it. Game stats live in `../data/*.json`.

The playable Emberreach campaign is the Godot C# shell (`godot/Shell.tscn`)
and the fresh 2D isometric rebuild (`godot/Game2D.tscn`). The old Silent
Bell Godot demo (`Main.tscn`) is retired. "The Silent Bell" remains
available through this text CLI and the Tkinter GUI.

Run the demo (reproducible with a seed):

    python -m prototype.main --demo --seed 42
    python -m prototype.adventure --new          # play "The Silent Bell" interactively
    python -m prototype.adventure --load savegame.json
    python -m gui.app                            # Tkinter front-end

Run the tests:

    uv run --with pytest pytest prototype/tests -q

## Modules

| File | Responsibility |
|---|---|
| `dice.py` | d100, characteristic bonus, roll-under resolution, crits/dramatic results |
| `rng.py` | Shared 32-bit LCG, FNV-1a, and inclusive range mapping |
| `data_loader.py` | Loads/validates `data/*.json` (single source of truth) |
| `character.py` | Character generation and skill tests |
| `chargen.py` | Character creation wizard |
| `combat.py` | Initiative, hit tests, dodge, damage/armour, hit locations |
| `progression.py` | XP advances, Lantern-Spark spends, corruption/insanity meters |
| `corruption.py` / `insanity.py` / `powers.py` | Hollow-Taint, Mental Fracture, Seer powers |
| `fate.py` / `conditions.py` / `equipment.py` | Fate, conditions, armour, and gear |
| `investigation.py` | Investigation, Subtlety, and requisition |
| `party.py` / `save_load.py` | Party roster and save/load |
| `bestiary.py` | Bestiary, encounter budgets, and tactical AI intent |
| `case_engine.py` / `campaign.py` | Narrative cases and the Emberreach arc |
| `downtime.py` | Between-case Safe House hub |
| `tactical_grid.py` / `tactical_loop.py` | Tactical grid, LoS, cover, and turn order |
| `adventure.py` | "The Silent Bell" scene/clue engine, save/load, debrief |
| `main.py` | Demo CLI: generate → skill tests → encounter → debrief |
| `differential.py` | Cross-engine differential dump (Python is the reference) |

Rules are specified in `../design/02-mechanics-spec.md`. Later systems
are specified in `../design/05-progression-spec.md` through
`../design/18-godot-ui-shell-spec.md`. The data files stay the single
source of truth for both engines.
