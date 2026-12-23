# Corruption & Insanity Spec — Hollow-Taint and Mental Fracture

Lanternfall tracks two 0–100 deterioration meters. **Corruption** is
Hollow-Taint: the soul taking on the colour of the Hollow. **Insanity**
is Mental Fracture: the mind cracking under what the Reach asks an
acolyte to witness. All thresholds, tables, Fear ratings, and
purification costs live in `data/corruption.json` and
`data/insanity.json`. Engines never hard-code those numbers.

This spec sits beside the Phase 1 meter helpers in
`prototype/progression.py`. Those helpers still add points and report
the old 10-point threshold ticks so adventure effects and existing
tests keep working. New work should use the APIs below, which resolve
Willpower tests, Blights, Trauma, Disorders, Fear, and Shock.

## 1. Character fields

| Field | Meaning |
|---|---|
| `corruption` | Hollow-Taint, clamped to 0–100. |
| `insanity` | Mental Fracture, clamped to 0–100. |
| `blights` | List of Blight ids. They persist when Corruption is reduced. |
| `disorders` | List of `{id, severity}` with severity `minor`, `severe`, or `acute`. |
| `lost_to_hollow` | True at Corruption 100. The character is removed from play. |
| `mind_shattered` | True at Insanity 100. The character is permanently incapacitated. |

Saves write the new fields. Loading an older save that lacks them
hydrates empty lists and false flags.

## 2. Hollow-Taint stages

| Score | Stage | Crossing |
|---|---|---|
| 0–29 | Untouched / Faint Stain | — |
| 30–59 | Tainted | At 30: Willpower test or gain a Minor Blight |
| 60–89 | Deeply Blighted | At 60: Willpower test or gain a Major Blight |
| 90–99 | Hollow-Touched | At 90: Willpower test or gain a Severe Blight |
| 100 | Lost to the Hollow | Character removed from play |

`get_corruption_stage(corruption, data)` returns the stage id, label,
and threshold info.

`gain_corruption(rng, character, points, data, test_modifier=0)` clamps
the meter, then for every newly crossed threshold in `{30, 60, 90}`:

1. Roll a Willpower test against `WP + test_modifier`, plus **Unshakeable
   Faith** (`corruption_resist_bonus`) when the character owns that talent.
2. On failure, roll the Blight table. A duplicate is re-rolled; if every
   re-roll is owned, the first unowned Blight is taken.
3. At 100, set `lost_to_hollow`.

A single gain can cross more than one threshold. Each crossing is
resolved in order.

## 3. Blights

Twelve original Blights occupy the d100 table: Hollow Chill, Ashen
Veins, Whispering Static, Lantern-Shy, Pale Hunger, Brittle Marrow,
Glass Nerves, Ink-Black Tears, Echoing Pulse, Hollow Scent, Unquiet
Shadow, and Lantern-Burn Scars. Each entry carries mechanical
penalties. Severity (minor / major / severe) comes from the threshold
that caused the roll, not from the table band.

## 4. Purification and penance

Reducing Corruption never silently lifts a Blight.

- **Lanternate rite.** Willpower test. Success removes 5 Corruption.
- **Penance.** Spend 50 XP per point, at most 3 points per rite.
- **Cleanse Blight.** Spend 200 XP and pass a Willpower test to lift one
  named Blight. Failure still spends the XP.
- A character Lost to the Hollow cannot be restored.

## 5. Mental Fracture stages

| Score | Stage | Crossing |
|---|---|---|
| 0–9 | Steady | — |
| 10–39 | Unsettled | At 10: Trauma, then Willpower test or a Minor Disorder |
| 40–59 | Disturbed | At 40: Trauma, then Disorder escalation |
| 60–79 | Unhinged | At 60: Trauma, then a Severe Disorder |
| 80–99 | Deranged | At 80: Trauma, then an Acute Disorder |
| 100 | Shattered Mind | Character permanently incapacitated |

`get_insanity_stage(insanity, data)` returns the stage id, label, and
threshold info.

`gain_insanity(rng, character, points, data, test_modifier=0)` clamps
the meter, then for every newly crossed threshold in `{10, 40, 60, 80}`:

1. Roll the Trauma table. Some Trauma entries then ask for a Willpower
   test that can mitigate the immediate effect.
2. Roll a Willpower test. On failure, roll the Disorder table.
3. If the rolled Disorder is already owned, escalate its severity.
   At the Disturbed threshold, a failed test escalates an existing
   Disorder even when the roll names a different one.
4. Trauma may award extra Insanity. Those points are applied afterwards
   and can cross further thresholds.
5. At 100, set `mind_shattered`.

## 6. Trauma, Disorders, Fear, and Shock

The Trauma table covers immediate shock: Flinch through Hollow Echo.
Twelve Disorders include Hollow-Dread, Compulsive Vigil, Paranoia of
the Reach, Lantern-Fixation, and Night Terrors. Each Disorder lists
modifiers for minor, severe, and acute.

Fear ratings:

| Rating | Label | Willpower modifier |
|---|---|---|
| 1 | Unsettling | 0 |
| 2 | Frightening | −10 |
| 3 | Horrifying | −20 |
| 4 | Mind-Rending | −30 |

`resolve_fear_test(rng, character, fear_rating, data, modifier=0)` rolls
Willpower against `WP + rating modifier + modifier`, plus **Resistance
(Fear)** and **Lantern Oath** when those talents are present. On
failure, Shock is `d100 + 10 × Degrees of Failure`. Severe Shock awards
Insanity; **Case-Hardened** reduces that award by 1, to a minimum of 0. Awarded
Insanity is applied through `gain_insanity`.

## 7. RNG order

Every d100 uses the shared tens/units pair (`randint(0, 9)` then
`randint(1, 10)`).

- Corruption threshold: Willpower d100, then Blight d100 on failure
  (repeat while the Blight is already owned).
- Insanity threshold: Trauma d100, optional Trauma Willpower d100,
  Disorder Willpower d100, Disorder d100 on failure.
- Fear: Willpower d100; on failure, Shock d100; then any Insanity
  resolution those points trigger.

## 8. Parity

Python (`prototype/corruption.py`, `prototype/insanity.py`) is the
reference. C# (`src/Lanternfall.Core/Corruption.cs`,
`src/Lanternfall.Core/Insanity.cs`) must match it on every case in
`tests/corruption_insanity_parity_fixtures.json`. Combat fixtures stay
in `tests/parity_fixtures.json`.
