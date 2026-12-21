# Phase 1 — Rules Engine

Run the demo (reproducible with a seed):

    python -m prototype.main --demo --seed 42
    python -m prototype.adventure --new          # play "The Silent Bell" interactively
    python -m prototype.adventure --load savegame.json

Run the tests:

    python -m unittest discover -s prototype/tests -v

## Modules

| File | Responsibility |
|---|---|
| `dice.py` | d100, characteristic bonus, roll-under resolution, crits/dramatic results |
| `data_loader.py` | Loads/validates `data/*.json` (single source of truth) |
| `character.py` | Character generation (homeworld → career → allocation) and skill tests |
| `combat.py` | Initiative, hit tests, dodge, damage/armour, enemy templates |
| `../data/combat.json` | Phase 1.1 wound formula + critical-damage cap |
| `progression.py` | XP advances, fate points, corruption/insanity meters |
| `main.py` | Demo CLI: generate → skill tests → encounter → debrief |
| `adventure.py` | Phase 2: scene/clue engine, save/load, debrief (content in `../data/adventures/`) |

Rules are specified in `../design/02-mechanics-spec.md`. Phase 2 adds the
first adventure on top of this; Phase 3 ports these modules into Godot —
the data files do not change between phases.
