# Narrative Case / Mission Engine Spec

Lanternfall investigations can run as a data-driven case graph. Scenes,
gating, skill checks, encounters, and debriefs live in
`data/cases/*.json`. Python (`prototype/case_engine.py`) is the
reference. C# (`src/Lanternfall.Core/CaseEngine.cs`) must match
`tests/case_engine_parity_fixtures.json`.

The loader is self-contained. It does not go through `data_loader.py` or
`GameData.cs`. Encounter payloads name adversary ids from
`data/bestiary.json`; combat itself stays in the existing encounter
engines.

The first complete case is **The Ash-Ledger of Pier Nine**.

## 1. Case schema

A case file is an object:

| Field | Meaning |
|---|---|
| `id` | Case id. |
| `title` | Display title. |
| `start_scene` | Id of the opening scene. Must exist. |
| `clues` | Catalogue of clue records (`name`, `category`, `description`). |
| `scenes` | Object keyed by scene id. |

Each scene has `id`, `title`, `text`, and `choices`. A terminal scene
sets `ending: true`, carries an empty `choices` list, and includes a
`debrief`:

| Debrief field | Meaning |
|---|---|
| `xp_reward` | Experience granted at close. |
| `influence_reward` | Influence granted at close. |
| `ending_tier` | `clean`, `compromised`, or `exposed`. |
| `summary` | Magister-facing close text. |

`load_case(path)` validates the schema and the graph:

- `start_scene` exists.
- Every choice `next_scene`, `on_success.next_scene`, and
  `on_failure.next_scene` names a real scene.
- At least one terminal ending exists.
- Scene ids and choice ids are unique.
- Ending scenes include a complete debrief.

`validate_case_against_bestiary(case_def, bestiary)` checks that every
encounter `adversary_ids` entry exists in the bestiary.

## 2. Choices and gating

A choice may be automatic or require a skill check. Automatic choices
carry `next_scene`, optional `effects`, and `outcome_text` for the
player-facing result. Skill-check choices carry `skill_check` plus
`on_success` and `on_failure` branches; each branch includes `text`,
the grimdark outcome prose for that result.

Scene `text` is 3–5 sentences and names every person, object, and lead
that the scene's choices refer to. Each choice carries a `description`
of what selecting it will do. Travel choices change scene.

`get_available_choices(case_def, state)` returns choices in the current
scene whose gates all pass:

| Gate | Rule |
|---|---|
| `requires_flags` | Every listed flag is present. |
| `forbids_flags` | None of the listed flags is present. |
| `requires_clues` | Every listed clue is present. |
| `min_subtlety` | Cell Subtlety is at least this value. |
| `min_seals` | Remaining Lanternate seals are at least this value. |

A completed case offers no choices.

Same-scene investigation choices are removed after they resolve: a
non-test pick, a successful skill test, or a failed skill test that
cannot be rerolled. Scene-transition choices stay available after use so
returning to a visited location never soft-locks the case. A failed
skill test with at least one Lantern-Spark remaining, and no prior
reroll of that choice, defers the failure branch and offers one
Lantern-Spark reroll. After the reroll is spent, or if no Spark remains,
the choice is consumed.

## 3. Run state

`CaseRunState` tracks:

| Field | Meaning |
|---|---|
| `case_id` | Loaded case. |
| `current_scene_id` | Scene now in play. |
| `visited_scenes` | Scene ids in first-visit order. |
| `flags` | Case flags, unique, insertion order. |
| `clues_found` | Discovered clue ids, unique, insertion order. |
| `subtlety` | Cell Subtlety, caller-supplied, default 50, clamped 0–100. |
| `seals` | Remaining seals, caller-supplied, clamped `>= 0`. |
| `influence_delta` | Accumulated Influence change. |
| `corruption_delta` | Accumulated Corruption change. |
| `insanity_delta` | Accumulated Insanity change. |
| `pending_encounter` | Optional `{encounter_id, adversary_ids, difficulty, conflict_id}`. |
| `resolved_encounters` | Encounter ids already won. |
| `resolved_conflicts` | Scene or finale conflict ids already cleared. Alternate choices cannot restart them. |
| `completed` | True after an ending scene is entered. |
| `ending_id` | Terminal scene id. |
| `debrief` | Copied ending debrief. |
| `step_log` | One record per applied choice. |
| `resolved_choices` | Per-scene ids of consumed investigation choices. |
| `pending_reroll` | Deferred failed test waiting on a Lantern-Spark reroll. |
| `rerolled_choices` | Choice ids that already spent a Lantern-Spark reroll. |

`start_case(case_def, subtlety=50, seals=0)` opens the start scene.

## 4. Applying a choice

`apply_choice(case_def, state, choice_id, roll=None, target=None, qualified_assistants=0)`:

1. Rejects a completed case (`case_completed`).
2. Rejects a choice that is not available (`choice_unavailable` or
   `unknown_choice`).
3. If the choice has a `skill_check`, requires `roll` and `target`.
4. Resolves the d100 test, applies the chosen branch, appends
   `step_log`, and enters `next_scene`.
5. Returns `narrative`: the branch `text` or the choice `outcome_text`.
6. If the new scene is an ending, sets `completed`, `ending_id`, and
   `debrief`.

Branch effects may add or remove flags, add clues, shift Subtlety
(clamped 0–100), shift seals (clamped `>= 0`), accumulate Influence /
Corruption / Insanity deltas, and set `pending_encounter`.

## 5. Skill checks

Case tests use d100 roll-under:

```
final_target = caller target
             + skill_check.modifier
             + assist bonus
```

Assist grants **+10 per qualified assistant**, capped at two assistants
/ **+20**. Roll **01** always succeeds. Roll **100** always fails.
Otherwise success is `roll <= final_target`.

The caller supplies the lead's unmodified target (characteristic + skill
bonus, plus any situational modifiers outside the case file). The case
engine adds only the choice modifier and assist.

## 6. Encounters, bestiary, and saves

An encounter payload is a hand-off, not a fight:

```
{ "encounter_id", "adversary_ids", "difficulty" }
```

`difficulty` is `routine`, `standard`, `perilous`, or `deadly`. The
bestiary engine can later evaluate or spawn that roster. The case
engine only records `pending_encounter`.

`export_case_progress(state)` writes a JSON-ready object.
`import_case_progress(data)` restores it. A round trip preserves flags,
clues, meters, pending encounter, ending, debrief, the step log,
resolved choices, any pending Lantern-Spark reroll, and spent reroll ids.

## 7. The Ash-Ledger of Pier Nine

Nine scenes: `magister_briefing`, `pier_nine`, `tally_office`,
`cinder_warehouse`, `unlight_shrine`, `confrontation`, and three
endings — `clean_purge`, `compromised_victory`, and `cell_exposed`.
The case opens in the Magister's Study. Optional briefing questions
sit in a Speak with Magister Ivelle dialogue submenu, then
`Depart for Pier Nine` sends the retinue to the harbour.
Quiet work, a flashed seal, and a Lawkeeper escort are pier choices.

The case exercises every gate, assisted and unassisted skill checks,
Subtlety / seals / Influence / Corruption / Insanity shifts, clue
discovery, and bestiary encounters (`gutter_knife_pack`,
`ash_broker_runner`, `unlight_initiate`, `ash_preacher`,
`hollow_channeler`, `candle_flayer`, `cinder_pit_boss`,
`ash_vat_hulk`, `chem_needle_adept`).

## 8. Parity

Both engines load `tests/case_engine_parity_fixtures.json` and must
agree on gating, assisted checks, all three endings, and progress
export / import.
