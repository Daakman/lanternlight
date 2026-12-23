# Bestiary & Encounter Threat Spec

Lanternfall confrontations draw from an original grimdark bestiary in
`data/bestiary.json`. Python (`prototype/bestiary.py`) is the reference.
C# (`src/Lanternfall.Core/Bestiary.cs`) must match
`tests/bestiary_parity_fixtures.json`.

The loader is self-contained. It does not go through `data_loader.py` or
`GameData.cs`. Hit-location combat can later read `armour_by_location`
without this spec changing combat files.

## 1. Factions and roster

Twenty adversaries, five per faction:

| Faction | Theme |
|---|---|
| `spire_underworld` | Gutter gangs, ash-brokers, chem-assassins, syndicate bosses |
| `hollow_cult` | Unlight initiates, ash-preachers, candle-flayers, channelers |
| `unlight_horrors` | Wisp-stalkers, bone-lantern fiends, husks, umbral shapes |
| `rogue_mechanisms` | Feral lumen-drones, wire-hounds, kiln-automata, archivist engines |

Threat tiers: `minion`, `troop`, `elite`, `master`, `abomination`.
Each entry carries a numeric `threat_rating`, the nine d100
characteristics, wounds, six-location armour, inline weapon profiles,
Fear 0–4, optional swarm magnitude, trait tags, an `ai_role`, loot tags,
and a short original description.

`load_bestiary` validates unique ids, known factions/tiers/roles, all
nine characteristics, all six armour locations, and positive wounds and
threat ratings.

Query helpers: `get_adversary(id)`, `filter_adversaries(faction, tier,
ai_role, max_threat)`.

## 2. Encounter threat budget

```
base = party_size × (20 + 10 × average_rank)
budget = floor(base × multiplier / 100)
```

| Difficulty | Multiplier |
|---|---|
| `routine` | 75 |
| `standard` | 100 |
| `perilous` | 150 |
| `deadly` | 200 |

Party size is 1–6. Average rank is 1–8. All arithmetic is integer.

`evaluate_encounter` sums roster threat, then:

```
standard_budget = calculate_encounter_budget(..., "standard")
budget_ratio_milli = floor(total_threat × 1000 / standard_budget)
budget_ratio = budget_ratio_milli / 1000
```

| Ratio (milli) | Band |
|---|---|
| 0–750 | `routine` |
| 751–1150 | `standard` |
| 1151–1600 | `perilous` |
| 1601+ | `deadly` |

The result also reports `max_fear_rating`, `role_counts`, and
`has_swarm`.

## 3. Deterministic LCG encounter builder

`build_encounter(bestiary, faction, budget, seed)` fills a roster
without exceeding `budget`. Eligible templates are those of the named
faction whose `threat_rating` still fits. The pool is sorted by id.

The shared 32-bit LCG is:

```
state = (1664525 × state + 1013904223) mod 2^32
```

Initial state mixes the seed, an FNV-1a 32-bit hash of the faction id,
and `budget × 2246822519` (mod 2^32). Each pick advances the LCG and
selects `eligible[(state * len(eligible)) >> 32]`. Python and C# therefore
produce the same roster for any `(faction, budget, seed)`.

## 4. Instantiation and swarm magnitude

`spawn_adversary(template, instance_id)` copies the template into an
`AdversaryInstance` with full wounds, starting magnitude (or none),
Fatigue 0, and `broken = false`.

Swarm damage (`apply_swarm_damage`):

- Magnitude loss equals `raw_damage`.
- Blast or flame adds `floor(raw_damage / 2)`, or `+1` when that half
  is 0 and `raw_damage > 0`.
- Size tier and bonus damage come from remaining magnitude percent:

| Remaining | Tier | Bonus damage |
|---|---|---|
| 75–100% | `vast` | +3 |
| 50–74% | `packed` | +2 |
| 25–49% | `thinned` | +1 |
| 1–24% | `remnants` | +0 |
| 0% | `dispersed` | +0 |

- `broken` becomes true when magnitude is at or below 25% of starting
  magnitude. Magnitude 0 disperses the swarm and sets wounds to 0.

## 5. Deterministic AI tactical intent

`choose_tactical_intent(instance, distance_band, allies_alive)` uses
distance `engaged` / `short` / `medium` / `long`.

If the instance is down, dispersed, already broken, or at or below 25%
health (wounds, or magnitude for swarms), the intent is
`fallback_and_regroup`.

Otherwise the role table applies:

| Role | engaged | short | medium | long |
|---|---|---|---|---|
| `skirmisher` | `flank_or_skirmish` | `flank_or_skirmish` | `advance_and_strike` | `advance_and_strike` |
| `bruiser` | `advance_and_strike` | `advance_and_strike` | `advance_and_strike` | `advance_and_strike` |
| `sniper` | `flank_or_skirmish` | `hold_and_suppress` | `hold_and_suppress` | `hold_and_suppress` |
| `channeler` | `channel_unlight` | `channel_unlight` | `channel_unlight` | `advance_and_strike` |
| `controller` | `rally_or_command` | `rally_or_command` | `rally_or_command` | `rally_or_command` |
| `boss` | `advance_and_strike` | `advance_and_strike` | `hold_and_suppress` | `hold_and_suppress` |

A `controller` with `allies_alive == 0` uses `hold_and_suppress`.

## 6. Parity

Both engines load `tests/bestiary_parity_fixtures.json` and must agree
on budgets, evaluations, LCG rosters, swarm results, and intents.
