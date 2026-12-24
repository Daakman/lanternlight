# Tactical Turn-Order & Encounter Loop Spec

Lanternfall confrontations run a data-driven initiative and action loop on
top of the tactical grid. All initiative numbers, action costs, reaction
rules, condition ticks, hazard ticks, and AI role maps live in
`data/turn_order.json`. Python (`prototype/tactical_loop.py`) is the
reference. C# (`src/Lanternfall.Core/TacticalLoop.cs`) must match
`tests/tactical_loop_parity_fixtures.json`.

The loader is self-contained. It does not go through `data_loader.py` or
`GameData.cs`. Positioning questions go through `TacticalBoard`. Bestiary
intent uses `choose_tactical_intent` when a combatant names a template.
Hit-location bands are read from `data/combat.json`.

## 1. Initiative

Each combatant rolls `1d10 + Agility Bonus`. Optional talent modifiers
(for example `wick_reflex` +2) and a surprise modifier (−10) come
from the data file.

Dice use the shared 32-bit LCG:

```
state = (1664525 × state + 1013904223) mod 2^32
```

The encounter seed is mixed with an FNV-1a 32-bit hash of the map id.
Initiative is rolled in lexicographical `unit_id` order so the stream is
stable. After one LCG step, an inclusive draw uses the high bits:
`min + ((state * span) >> 32)` with `span = max - min + 1`. A d10 is
that mapping over `1–10`. A d100 uses two inclusive draws: tens `0–9`,
units `1–10`.

Turn order sorts by:

1. Highest Initiative
2. Highest Agility
3. Player faction first (`lanternate`)
4. Lexicographical `unit_id`

## 2. Action economy

Each turn grants **2 Half Actions** (or **1 Full Action**) and the unit's
**1 Reaction** refreshes at the start of that unit's turn.

| Action | Cost | Notes |
|---|---|---|
| `half_move` | Half | Move up to Agility Bonus MP; leaving melee can trigger opportunity attacks |
| `full_move` | Full | Move up to twice Agility Bonus MP |
| `aim_half` / `aim_full` | Half / Full | +10 / +20 on the next attack; consumed by that attack |
| `standard_attack` | Half | Melee if adjacent, otherwise ranged if in weapon range |
| `charge` | Full | Full move to a tile adjacent to the target, then a melee attack at +20 WS |
| `defensive_stance` | Full | Incoming attacks suffer −20 until the unit's next turn |
| `reload` | Half or Full | Refills the weapon clip. Cost follows `reload_actions` on the weapon (1 = Half, otherwise Full). Empty clips cannot fire. |
| `use_power` | Half | Willpower test; success deals `1d10` |
| `disengage` | Half | Half move that does not trigger opportunity attacks |
| `delay` | Half | Ends the turn and acts after the remaining units this round |
| `end_turn` | Free | Discards leftover Half Actions |

Reactions: `dodge` (Agility −20), `parry` (Weapon Skill, melee only),
`opportunity_attack` (melee strike that spends the reactor's Reaction).
When `interactive_player_reactions` is set, an enemy hit on a player
unit with a Reaction remaining pauses in `pending_reaction` until
`resolve_pending_reaction` chooses dodge, parry, or take_hit.

`half_move`, `full_move`, and `charge` ask
`TacticalBoard.disengage_triggers_opportunity_attack` before moving.
Threatening enemies resolve opportunity attacks in `unit_id` order.

## 3. Encounter state

`TacticalEncounterState` holds `round_number`, `turn_index`,
`initiative_order`, `board`, `combatants`, `combat_log`, `status`,
`rng_state`, and `turn_begun`.

Each combatant snapshot stores `id`, `faction`, `agility`, `ws`, `bs`,
`tgh`, `wounds`, `wounds_max`, `armour`, `armour_by_location`,
`weapon_damage_sides`, `weapon_bonus`, `weapon_pen`, `weapon_range`,
`half_actions_left`, `reaction_available`, `aim_bonus`,
`defensive_stance`, `conditions`, `alive`, and `ai_role`. Position lives
on the board unit with the same id.

`armour_by_location` holds AP for `head`, `right_arm`, `left_arm`,
`body`, `right_leg`, and `left_leg`. Acolyte combatants copy
`Equipment.ComputeLocationArmour`. Foes copy `armour_by_location` from
`data/bestiary.json`. If a payload only has the scalar `armour` integer,
every location uses that scalar.

Status is `active`, `victory`, `defeat`, or `retreated`. Victory is no
living opposition. Defeat is no living player-faction combatant.

## 4. Turn loop

- `start_tactical_encounter` builds the board, places combatants, rolls
  initiative, sorts the order, and begins the first turn.
- `begin_turn` refreshes Half Actions, Reaction, and movement points,
  then applies hazard and condition ticks. Stunned or downed units skip.
- `execute_action` validates cost and resolves the named action.
- `run_ai_turn` drives a non-player unit from `ai_role` and Bestiary
  intent, moving toward cover or targets on the board.
- `advance_turn` selects the next living combatant, wraps the round, and
  updates victory or defeat.

Attack resolution is self-contained. Ranged shots read
`evaluate_ranged_shot` for LoS, range-band BS, and cover. Melee reads
`evaluate_melee_engagement` for adjacency and ganging-up.

On a hit that is not dodged or parried, reverse the two digits of the
attack roll (01 → 10, 27 → 72, 100 counts as 00 → 100) and look the
reversed value up in `data/combat.json` `hit_locations`:

| Reversed roll | Location |
|---|---|
| 1–6 | Head |
| 7–18 | Right Arm |
| 19–30 | Left Arm |
| 31–64 | Body |
| 65–82 | Right Leg |
| 83–100 | Left Leg |

Those bands are the original Lanternfall table in `data/combat.json`.
Location lookup consumes no dice. Misses, dodges, and parries report no
location.

The struck location's AP is `location_ap`. Effective armour is
`max(0, location_ap + cover AP − weapon_pen)`. Damage is
`1dN + weapon_bonus − Toughness Bonus − effective armour`, floored at
the catalog `minimum_damage`. Cover AP applies to ranged hits only.
The attack result and combat log include `hit_location` and
`location_ap`. Player-facing lines name the location (`Head`, `Body`,
`Right Arm`).

## 5. Turn-start ticks

If the unit stands on a hazard tile, the map hazard profile applies:
roll the listed damage (no Toughness soak) and apply the listed
condition. Then each condition ticks:

- `burning`: `1d10` wounds
- `bleeding`: 1 wound
- `stunned`: decrement remaining rounds; skip the turn while it remains
- `pinned`: cannot move
- `downed` or 0 wounds: skip the turn

## 6. AI roles

Loop roles are `skirmisher`, `bruiser`, `marksman`, and `acolyte_caster`.
Bestiary roles map onto those ids (`sniper` → `marksman`, `channeler` →
`acolyte_caster`). When a `template_id` is present, the loop builds an
adversary instance and asks `choose_tactical_intent`. Otherwise it uses
the role table in `turn_order.json`.

Intents move deterministically: nearest living enemy by Chebyshev
distance then `unit_id`; destination tiles by lowest remaining distance,
then `(y, x)`. Cover seekers prefer reachable `low_cover` tiles.

## 7. Serialization

The encounter round-trips through JSON, including the board payload from
`TacticalBoard` and each combatant's `armour_by_location` when that map
is present. Load rebuilds occupancy and re-validates combatant ids
against board units. A combatant payload that only has scalar `armour`
still loads.

## 8. Out of scope

Burst fire, jams, critical injury tables, and the Godot initiative UI
stay outside this engine.
