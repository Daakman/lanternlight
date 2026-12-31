# Powers & Hollow Backlash Spec — Lanternlight Channeling

Vesper Inquest Seers **channel the Lanternlight**, and every working
risks the Hollow looking back. All disciplines, powers, casting modes,
Hollow Ripples, and Hollow Backlash live in `data/powers.json` and
`data/perils.json`. Engines never hard-code those numbers.

This spec sits beside the Corruption and Mental Fracture engines.
Backlash that stains the soul or cracks the mind is applied through
`Corruption.GainCorruption` and `Fracture.GainFracture`.

## 1. Character fields

| Field | Meaning |
|---|---|
| `channel_rating` | How hard the character can safely open the wick. Default `0` (not a channeler). |
| `known_powers` | Power ids the character has learned. |
| `sustained_powers` | Power ids currently held open. Each one applies a −1 penalty to available Channel Rating. |

Saves write the new fields. Loading an older save that lacks them
hydrates `0` / empty lists. Existing constructors and tests stay valid.

## 2. Disciplines and powers

Five original disciplines:

| Id | Name | Theme |
|---|---|---|
| `luminance` | Luminance | Lantern-fire, glare, warding light |
| `resonance` | Resonance | Sound, pressure, silence |
| `mending` | Mending | Closing flesh, quieting fever |
| `veilcraft` | Veilcraft | Concealment, decoys, borrowed faces |
| `read_the_room` | Read the Room | The next breath of a fight or a lie |

Each power lists `id`, `name`, `discipline`, `xp_cost`,
`min_channel_rating` (1–6), `action_cost` (`half` / `full` /
`reaction`), `range_meters_per_pr`, `focus_modifier`, optional
`opposed_characteristic`, `sustained`, optional `damage_expr`,
`damage_scales_with_pr`, structured `effects`, and a short original
`description`.

`can_learn_power` / `learn_power` require Channel Rating at least the
power’s minimum, enough unspent XP, and that the power is not already
known. A successful purchase deducts `xp_spent` and appends the id.

## 3. Casting modes

Available Channel Rating is `max(0, channel_rating − sustained_count)`.

| Mode | Effective rating | Hollow Ripples |
|---|---|---|
| **Restrained** (id `restrained`) | `ceil(available / 2)`, minimum 1 while the character can channel | Never on doubles, including a roll of 100 |
| **Steady** (id `unrestrained`) | available rating | Any doubles: 11, 22, 33, 44, 55, 66, 77, 88, 99, 100 |
| **Overdriven** (id `overdriven`) | available rating + `overdrive_bonus` (+1 to +3) | Always. Ripple roll gains `+10 × overdrive_bonus`. A Ripple total of 75+ escalates straight to Hollow Backlash |

A character with `channel_rating` 0 cannot learn or Focus a power.
The display names above are Restrained / Steady / Overdriven; the
internal mode ids in `data/perils.json` are `restrained`,
`unrestrained`, and `overdriven`.

## 4. Focus Power

`FocusPower(rng, character, power_id, data, mode="unrestrained", overdrive_bonus=0, modifier=0, target=None)`

1. Reject non-channelers, unknown powers, and powers the character does not know.
2. Compute effective rating for the chosen mode.
3. Roll a Willpower test against
   `WP + 5 × effective_rating + power.focus_modifier + modifier`.
4. On success, roll damage (plus effective rating when the power scales),
   healing, and an opposed characteristic test when a target is supplied.
   Sustained powers are added to `sustained_powers`.
5. Resolve Hollow Ripples according to the mode. High Ripple bands, and
   Overdriven totals of 75+, escalate to Hollow Backlash.
6. Apply Hollow Backlash: wounds, stun, fatigue, Hollow-Taint, Mental
   Fracture, and Fear.

The result is a structured `FocusPowerResult`: test, effective rating,
success / Degrees of Success, damage, Ripple entry, Hollow Backlash
entry, and Corruption / Fracture gained.

## 5. Hollow Ripples

Twelve original anomalies occupy the d100 table, from Lantern Gutter
through The Fall Answers. Bands 73+ set `escalate_to_perils`. Overdriven
adds its overdrive bonus before the band is looked up, so a raw 60 with
`overdrive_bonus` 2 becomes 80 and escalates.

`RollHollowRipples(rng, data, bonus=0)` returns the raw roll, bonus,
total, and band.

## 6. Hollow Backlash

Twelve severe consequences occupy the second d100 table: Feedback Burn,
Nerve Lock, Hollow Fatigue, Taint Kiss, Fracture Whisper, Fear Pulse,
Blood from the Eyes, Soul Scorch, Mind Shear, Catastrophic Backlash,
Hollow Breach, and The Fall Takes Notice.

`RollHollowBacklash(rng, data, bonus=0)` returns the matching band.
Focus applies the band immediately:

- `damage_expr` wounds ignore the usual attack path
- `corruption` calls the Hollow-Taint engine
- `fracture` calls the Mental Fracture engine
- `fear_rating` calls `ResolveFearTest`

## 7. RNG order

Every d100 uses the shared tens/units pair (`randint(0, 9)` then
`randint(1, 10)`). Dice expressions use `randint(1, sides)`.

Focus order:

1. Focus Willpower d100
2. On success: damage dice, then heal dice, then opposed target d100
3. Hollow Ripples d100 when the mode requires it
4. Hollow Backlash d100 on escalation
5. Hollow Backlash damage dice, then Corruption / Fracture / Fear resolution

## 8. Parity

C# (`src/VesperInquest.Core/Powers.cs`) is the only rules engine. It must
match every case in `tests/powers_parity_fixtures.json`. Combat fixtures stay in
`tests/parity_fixtures.json`.
