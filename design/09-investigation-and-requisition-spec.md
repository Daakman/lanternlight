# Investigation, Sway & Requisition Spec

Vesper Inquest investigations sit on three additive engines: retinue
**Discretion**, **Sway** requisition, and the Magister's **case
board**. All numbers live in `data/investigation.json`. Item rarity is
read from `availability` on `data/armour.json` and `data/gear.json`.
Engines never hard-code those values.

This spec sits beside the Phase 2 adventure clue flags. Those flags
still drive "The Silent Bell". New work should use the APIs below.

## 1. Character fields

| Field | Meaning |
|---|---|
| `sway` | Personal Sway, integer 0–100. Default `25`. |

Saves write `sway`. Loading an older save that lacks it hydrates
the default. Requisitioned items are appended to `inventory`.

## 2. Discretion

A retinue starts at Discretion `50`, clamped to `0–100`.

| Score | Band | Covert / ambush | Requisition |
|---|---|---|---|
| 0–19 | Compromised | −20 | −10 scrutiny |
| 20–39 | Watched | −10 | 0 |
| 40–69 | Unnoticed | 0 | 0 |
| 70–89 | Ghost Retinue | +10 | 0 |
| 90–100 | Invisible | +20 | 0 |

`get_discretion_band(discretion, data)` returns the band id, label, and
modifiers.

`adjust_discretion(retinue, delta, reason)` clamps and returns the new
score, band, and covert modifier.

Standard events (`apply_discretion_event`):

| Event | Discretion |
|---|---|
| `loud_firefight` | −10 |
| `flash_lanternate_seal` | −15 |
| `quiet_bribe` | +5 |
| `clean_extraction` | +10 |
| `burn_cover` | −25 |
| `false_identity_check_pass` | +5 |

Heat and the case clock tick when an event lists a heat value.

## 3. Sway requisition

`requisition_item(rng, character, item_id, data, retinue=None, flash_seal=False, modifier=0)`
looks up the item in armour or gear, then rolls a d100 Sway test:

```
target = Sway
       + availability modifier
       + Lanternate Standing bonus
       + Dock Sense bonus
       + seal bonus (if flashing the Lanternate seal)
       + Discretion scrutiny
       + craftsmanship / quantity
       + caller modifier
```

Availability modifiers (the `availability_modifiers` scale in
`data/investigation.json`): everyday +30, common +20, stocked +10,
standard 0, uncommon −10, scarce −20, rare −30, hoarded −40,
fabled −60.

Craftsmanship: poor −10, common 0, good +10, best +20.
Quantity: single 0, lot −10, bulk −20.

**Lanternate Standing** adds +10 on official stores. **Dock Sense** adds
+10 when the character owns that talent.

Flashing the Lanternate seal is a Discretion-for-Sway trade:
**−10 Discretion** for **+10** on the test, applied when a retinue is
provided. Success appends the item id to `character.inventory`.

The result records `success`, `roll`, `target`, `dos` / `dof`,
`item_id`, `discretion_delta`, and `peer_bonus`.

## 4. Case board

A `CellState` / `CaseBoard` tracks Discretion, discovered clues, leads,
heat, the investigation clock, and a heat-event log.

Clue categories: `physical`, `testimony`, `ledger`, `hollow_trace`.
Lead statuses: `uninvestigated`, `active`, `resolved`, `dead_end`.

`investigate_lead` runs a skill test:

```
target = characteristic + skill bonus − difficulty
       + condition / Fatigue modifiers
       + Discretion covert modifier (when the lead is covert)
       + caller modifier
```

On success the engine records the lead's clue. **2+ Degrees of
Success** also records the insight clue when the lead lists one. A
lead resolves when its prerequisite clues are present and either the
required linked-clue count is met or its success clue is found and
only one clue is required. A failed covert test adds 1 heat. Three or
more Degrees of Failure marks the lead a dead end.

`add_clue` is idempotent. `check_case_progress` returns discovered
clue count, resolved vs active leads, whether the conclusion lead is
unlocked, and whether the case is complete.

The sample board in `data/investigation.json` is **The Unrung Watch**.

## 5. Parity

C# (`Investigation.cs`) is the only rules engine. It must match
`tests/investigation_parity_fixtures.json`.
