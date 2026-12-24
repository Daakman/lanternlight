# Python reference rules engine

The `prototype/` package is the Python reference implementation of
Lanternfall's remaining v2 Emberreach rules. The C# core in
`src/Lanternfall.Core/` stays in lock-step with it. Game stats live in
`../data/*.json`.

The playable Emberreach campaign is the default Godot 2D isometric rebuild
(`godot/Game2D.tscn`). The text-shell (`godot/Shell.tscn`) remains as the
secondary Control UI. The v1 Silent Bell stack, including its text CLI
and Tkinter GUI, is retired.

Run the tests:

    uv run --with pytest pytest prototype/tests -q

## Modules

| File | Responsibility |
|---|---|
| `dice.py` | d100, characteristic bonus, roll-under resolution, crits/dramatic results, damage expressions |
| `rng.py` | Shared 32-bit LCG, FNV-1a, and inclusive range mapping |
| `data_loader.py` | Loads/validates `data/*.json` (single source of truth) |
| `chargen.py` | Character creation wizard |
| `progression.py` | XP advances, fate points, corruption/insanity meters |
| `corruption.py` / `insanity.py` / `powers.py` | Hollow-Taint, Mental Fracture, Seer powers |
| `fate.py` / `conditions.py` / `equipment.py` | Fate, conditions, armour, and gear |
| `investigation.py` | Investigation, Subtlety, and requisition |
| `party.py` / `save_load.py` | Party roster, `MemberSnapshot`, and save/load |
| `bestiary.py` | Bestiary, encounter budgets, and tactical AI intent |
| `case_engine.py` / `campaign.py` | Narrative cases and the Emberreach arc |
| `downtime.py` | Between-case Safe House hub |
| `tactical_grid.py` / `tactical_loop.py` | Tactical grid, LoS, cover, and turn order |
| `differential.py` | Cross-engine differential dump (Python is the reference) |

Rules are specified in `../design/02-mechanics-spec.md`. Later systems
are specified in `../design/05-progression-spec.md` through
`../design/18-godot-ui-shell-spec.md`. The data files stay the single
source of truth for both engines.
