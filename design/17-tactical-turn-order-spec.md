# Tactical Turn-Order & Encounter Loop Spec

Vesper Inquest confrontations run a data-driven initiative and action loop on
top of the tactical grid. All initiative numbers, action costs, reaction
rules, condition ticks, hazard ticks, and AI role maps live in
`data/turn_order.json`. C# (`src/VesperInquest.Core/TacticalLoop*.cs`) is
the only rules engine. It must match
`tests/tactical_loop_parity_fixtures.json`.

The loader is self-contained. It does not go through `data_loader.py` or
`GameData.cs`. Positioning questions go through `TacticalBoard`. Bestiary
intent uses `choose_tactical_intent` when a combatant names a template.
Hit-location bands are read from `data/combat.json`. The Wound
Severity track (bands, location-only effects, damage-type riders) is
read from `data/criticals.json`. Fatigue thresholds are read from
`data/conditions.json`.

## 1. Initiative

Each combatant rolls `1d10 + Agility Bonus`. Optional talent modifiers
(for example `wick_reflex` +3) and a surprise modifier (−10) come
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
| `standard_attack` | Half | Melee if adjacent, otherwise Single Shot if in weapon range |
| `semi_burst` | Half | Volley. Requires semi RoF > 0, a ranged target, and at least 1 round in the clip |
| `full_burst` | Full | Sweep. Requires full RoF > 0, a ranged target, and at least 1 round in the clip |
| `charge` | Full | Full move to a tile adjacent to the target, then a melee attack at +20 MEL |
| `defensive_stance` | Full | Incoming attacks suffer −20 until the unit's next turn |
| `reload` | Half or Full | Refills the weapon clip. Cost follows `reload_actions` on the weapon (1 = Half, otherwise Full). Empty clips cannot fire. Reload does not clear a jam. |
| `clear_jam` | Half | Clears a jammed ranged weapon so it can fire again |
| `use_power` | Half | Willpower test; success deals `1d10` |
| `disengage` | Half | Half move that does not trigger opportunity attacks |
| `delay` | Half | Ends the turn and acts after the remaining units this round |
| `end_turn` | Free | Discards leftover Half Actions |

Reactions: `dodge` (Agility −20), `parry` (Melee, melee only),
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
`weapon_damage_type`, `weapon_rof_single`, `weapon_rof_semi`,
`weapon_rof_full`, `weapon_traits`, `jammed`, `critical_damage`,
`max_critical_damage`, `fatigue`, `critical_injuries`, `disabled_limbs`,
`half_actions_left`, `reaction_available`, `aim_bonus`,
`defensive_stance`, `conditions`, `alive`, `dead`, and `ai_role`.
Position lives on the board unit with the same id.

`jammed` is a boolean, default `false`. A ranged combatant with no RoF
fields defaults to Single Shot only (`weapon_rof_single` 1, semi/full 0).
Melee RoF defaults to 0. `weapon_damage_type` defaults to `impact`.
`critical_damage` and `fatigue` default to 0. `max_critical_damage`
defaults to `data/combat.json` `critical_damage.max` (10).
`critical_injuries` and `disabled_limbs` default to empty lists.
`dead` is true when `critical_damage` is at least `max_critical_damage`.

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
- `execute_action` validates every precondition first, including destination, path, MP, target, jam, and engagement, then spends cost and resolves the named action. A rejected action changes nothing.
- `run_ai_turn` drives a non-player unit from `ai_role` and Bestiary
  intent, moving toward cover or targets on the board. A melee unit whose
  intent is hold-and-suppress closes on the nearest reachable foe and
  attacks when adjacent.
- `advance_turn` selects the next living combatant, wraps the round, and
  updates victory or defeat.

Attack resolution is self-contained. Ranged shots read
`evaluate_ranged_shot` for LoS, range-band MRK, and cover. Melee reads
`evaluate_melee_engagement` for adjacency and ganging-up.

On a hit that is not dodged or parried, roll a separate d10 location
die from the encounter RNG stream, immediately before hit-location
resolution and damage, and look the roll up in `data/combat.json`
`hit_locations`:

| d10 roll | Location |
|---|---|
| 1 | Head |
| 2 | Right Arm |
| 3 | Left Arm |
| 4–6 | Body |
| 7–8 | Right Leg |
| 9–10 | Left Leg |

Those bands are the original Vesper Inquest table in `data/combat.json`.
The location die is independent of the d100 attack roll. Aimed attacks
shift the rolled location one step along the ordered chart (head,
right arm, left arm, body, right leg, left leg) toward the chosen
location, defaulting to the head. Misses, dodges, and parries report no
location.

The struck location's AP is `location_ap`. Effective armour is
`max(0, location_ap + cover AP − weapon_pen)`. Damage is
`1dN + weapon_bonus − Toughness Bonus − effective armour`, floored at
the catalog `minimum_damage`. Cover AP applies to ranged hits only.
The attack result and combat log include `hit_location` and
`location_ap`. Player-facing lines name the location (`Head`, `Body`,
`Right Arm`).

Damage up to remaining wounds reduces wounds. Excess spills into
`critical_damage`, capped at `data/combat.json` `critical_damage.max`.
A combatant at 0 wounds is downed and skips turns. A combatant whose
critical pool is full is dead. Downed combatants stay on the board so a
later hit can add critical damage. Victory and AI targeting still
require wounds above 0.

When a hit adds critical damage, resolve the Wound Severity track in
`data/criticals.json`: the defender's cumulative critical total,
clamped to 1..10, selects a band (1–3 Staggered, 4–6 Maimed, 7–9
Critical, 10+ Slain). The struck location alone selects the effect for
that band: head stuns with heavier fatigue at higher bands; arms
suffer fatigue, then a disabled limb; body bleeds with heavier
fatigue at higher bands; legs suffer fatigue, then prone, then a
disabled limb. The attacker's `weapon_damage_type` adds at most one
rider condition (`damage_type_riders`: energy → `burning`, rending →
`bleeding`, explosive → `concussed`, impact → none). Apply the
effects through the condition system: Stunned for `stunned_rounds`,
Blood Loss when `bleeding` is true, Fatigue from
`data/conditions.json`, Prone from the location effect, and the rider
condition. Record disabled limbs. The Slain band (`instant_death`)
sets wounds to 0 and fills the critical pool. The attack result, each
`hit_details` row, and the combat log include `critical_gained`,
`critical_damage`, and `critical_injuries` (with `band`, `band_label`,
and `rider`). Legacy `critical_injuries` entries without band/rider
fields are migrated onto the track when an encounter payload loads.

Ranged fire reads `data/combat.json` `firing_modes`. Single Shot adds
+0 MRK and spends 1 round. Volley (`semi_burst`) adds +5 MRK, spends
the semi RoF (or remaining rounds), and scores 1 hit plus 1 extra hit
per full 20 points of margin (target minus roll, on a hit). Sweep
(`full_burst`) adds +0 MRK, spends the full RoF (or remaining rounds),
and scores 1 hit plus 1 extra hit per full 15 points of margin. Hits
are capped at min(mode RoF, rounds spent). A mode with RoF 0 is
rejected. An empty clip is rejected and consumes no dice. Player-facing
labels are Volley and Sweep; the internal ids and `semi` / `full` RoF
keys are unchanged.

A natural attack roll at or above the mode jam threshold (single 96,
semi/full 94) jams the weapon: ammo is spent, no hits land, and later
ranged fire is blocked until `clear_jam`. `reliable` raises the
threshold to 100. `unreliable` lowers it by 5. Qualities and thresholds
live in `data/combat.json`. Jam is checked before hit/miss and before
dodge. Melee ignores jam.

On a Volley or Sweep that is not dodged, the first hit uses the d10
location die (shifted one step toward the aimed location when aiming)
and later hits on the primary target follow
`burst_location_progression`. Each hit rolls damage and soaks with
that location's AP. The defender reacts once against the whole burst.
Volley hits all strike the primary target and stop once a hit downs or
kills it. Sweep hit #1 strikes the primary target; each extra hit is
spent round-robin across living hostiles adjacent to the primary
target (Chebyshev distance 1 on the board, same faction, ordered by
unit id), then the primary target while it is still alive — with no
adjacent hostiles every extra hit lands on the primary target.
Secondary hits each roll their own d10 location and use the same
armour/damage/wounds/critical pipeline. Encounter status is refreshed
after the Sweep. The attack result lists `hits`, `hit_locations`,
`hit_target_ids`, `ammo_spent`, `fire_mode`, `jammed`, and per-hit
`hit_details` (`target_id`, `location`, `location_ap`, `damage_roll`,
`soak`, `damage_dealt`, `critical_gained`, `critical_damage`,
`critical_injury`).

## 5. Turn-start ticks

If the unit stands on a hazard tile, the map hazard profile applies:
roll the listed damage (no Toughness soak) and apply the listed
condition. Then each condition ticks:

- `burning`: `1d10` wounds
- `bleeding`: 1 wound
- `stunned`: decrement remaining rounds; skip the turn while it remains
- `concussed`: decrement remaining rounds; tests suffer the
  `attack_modifier` from `data/turn_order.json` while it remains
- `pinned`: cannot move
- `prone`: cannot move
- `fatigued`: attacks suffer the Fatigue test modifier from
  `data/conditions.json` while Fatigue is above 0
- `unconscious`: skip the turn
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
If the acting unit's ranged weapon is jammed, the AI spends `clear_jam`
before trying to fire again.

## 7. Serialization

The encounter round-trips through JSON, including the board payload from
`TacticalBoard` and each combatant's `armour_by_location` when that map
is present. `jammed`, RoF fields, `weapon_traits`,
`weapon_damage_type`, `critical_damage`, `max_critical_damage`,
`fatigue`, `critical_injuries`, and `disabled_limbs` round-trip as
well. Load rebuilds occupancy and re-validates combatant ids
against board units. A combatant payload that only has scalar `armour`
still loads. A payload that omits `jammed` loads as `false`. A payload
that omits the critical fields loads the defaults listed in §3.

## 8. Out of scope

The Godot initiative UI stays outside this engine.
