# Fate, Conditions, Fatigue & Gear Spec

Lanternfall survival sits on three additive engines: **Lantern-Sparks**
(Fate), tactical **Conditions** and **Fatigue**, and **Equipment /
Armour Loadouts**. All numbers live in `data/fate.json`,
`data/conditions.json`, `data/armour.json`, and `data/gear.json`.
Engines never hard-code those values.

This spec sits beside the Phase 1 `fate_points` pool used by adventure
rerolls. That legacy field stays in place so existing CLI, GUI, and
tests keep working. New work should use `fate_max` / `fate_current`
and the APIs below. Hit-location combat can later read
`compute_location_armour` without this spec changing combat files.

## 1. Character fields

| Field | Meaning |
|---|---|
| `fate_max` | Permanent Lantern-Spark capacity. Default `2`. |
| `fate_current` | Sparks remaining this mission. Default `2`. |
| `fatigue` | Fatigue level, integer `>= 0`. Default `0`. |
| `conditions` | Map of active condition id → remaining rounds (`0` = until treated). |
| `inventory` | Carried item ids (armour or gear). |
| `equipped_armour` | Armour ids currently worn. |
| `equipped_gear` | Gear ids currently readied. |
| `crowns` | Coin on hand. Default `0`. |
| `consumable_uses` | Remaining uses keyed by consumable gear id. |

Saves write the new fields. Loading an older save that lacks them
hydrates the defaults above. Legacy `fate_points` is unchanged.

## 2. Lantern-Sparks (Fate)

Starting capacity is `starting_fate_max` in `data/fate.json` (2).

`spend_fate(rng, character, use_id, data)` requires `fate_current > 0`.
On success it deducts 1 and applies the use:

| Use | Immediate effect |
|---|---|
| `reroll_failed_test` | Returns a reroll token. The caller rerolls. |
| `add_bonus_dos` | Returns `bonus_dos` (`+1`) for the caller to apply. |
| `heal_d5_wounds` | Heals `d5` wounds, capped at `max_wounds`. |
| `shrug_stun_and_fatigue` | Clears Stun, sets Fatigue to 0, lifts Fatigue-unconsciousness. |
| `auto_win_initiative` | Returns an initiative token for the combat caller. |

If `fate_current` is 0, the spend is rejected and nothing changes.

`burn_fate_to_survive(character)` requires `fate_max > 0`. It permanently
decrements `fate_max` by 1, clamps `fate_current` to the new maximum,
sets wounds to 1, clears a full critical-damage pool so the character
is no longer dead, and removes Bleeding and Stunned.

`refresh_fate(character)` restores `fate_current = fate_max` between
missions.

## 3. Conditions

Standard conditions: `stunned`, `bleeding`, `blinded`, `prone`,
`deafened`, `burning`, `fatigued`, `unconscious`.

- `apply_condition` / `remove_condition` add or lift an entry.
- `tick_conditions` runs at end of turn:
  - **Bleeding** deals 1 wound unless treated.
  - **Burning** deals `1d10` energy damage unless extinguished.
  - **Stunned** decrements remaining rounds and expires at 0.
- `get_condition_test_modifier` sums active condition modifiers, then
  adds the Fatigue penalty when `fatigue > 0`.

## 4. Fatigue

`fatigue_threshold = max(toughness_bonus, 1)`.

- While `fatigue > 0`, all tests take the `-10` Fatigue penalty.
- When `fatigue > toughness_bonus` (using the threshold above), the
  character becomes `unconscious` until rested.
- `add_fatigue` raises the level and applies those states.
- `rest_fatigue` lowers Fatigue and lifts Fatigue-unconsciousness once
  the level is no longer above the threshold.

## 5. Armour and gear

Armour pieces cover one or more hit locations and list `ap`,
`weight_kg`, optional `max_agility`, `availability`, and `cost_crowns`.
Two pieces cannot occupy the same location unless both are
`stackable`. `compute_location_armour` returns
`{head, right_arm, left_arm, body, right_leg, left_leg}` AP totals.

Gear lists `weight_kg`, `slot`, `skill_bonuses`, optional `uses`, and
`cost_crowns`. `use_consumable_gear` spends one use: the Field
Apothecary Kit stops Bleeding and heals wounds; Vigil Draught clears
Fatigue.

`compute_encumbrance` sums carried and equipped weight against a carry
limit keyed by `STR bonus + TGH bonus`. Over the limit, the result
flags `overencumbered` and reports the Agility and movement penalties
from `data/gear.json`.

## 6. Parity

Python (`prototype/fate.py`, `conditions.py`, `equipment.py`) is the
reference. C# (`Fate.cs`, `Conditions.cs`, `Equipment.cs`) must match
`tests/fate_gear_parity_fixtures.json`.
