# Cases 2–3 and the Emberreach Campaign Arc Spec

Lanternfall campaigns can chain complete case graphs with between-case
downtime. Case files stay in `data/cases/*.json`. The arc lives in
`data/campaigns/emberreach_arc.json`. Python (`prototype/campaign.py`) is
the reference. C# (`src/Lanternfall.Core/Campaign.cs`) must match
`tests/campaign_parity_fixtures.json`.

The loader is self-contained. It does not go through `data_loader.py` or
`GameData.cs`. Case play uses the existing CaseEngine public APIs.
Downtime uses the existing CampaignHubState public APIs. Combat,
character, and data-loader files stay unchanged.

## 1. Case 2 — The Cinder Choir of St. Vael

`data/cases/cinder_choir.json` is a quarantined Cinder Parish
investigation. Ash-choir hymns spread Hollow-Taint and Mental Fracture.

Twelve scenes: `magister_briefing`, `cordon_gate`, `ash_chapel`, `hymn_loft`,
`quarantine_ward`, `parish_scriptorium`, `cinder_ossuary`,
`choir_master`, `confrontation`, and three endings — `clean_silence`,
`fractured_silence`, and `parish_consumed`.

The case uses every CaseEngine gate, assisted and unassisted skill
checks, Subtlety pressure, clue discovery, and bestiary encounters
(`unlight_initiate`, `ash_preacher`, `gutter_knife_pack`,
`hollow_husk`, `wisp_stalker`, `candle_flayer`, `ash_broker_runner`,
`chem_needle_adept`, `choir_of_cinders`, `hollow_channeler`,
`bone_lantern_fiend`).

Each case opens on `magister_briefing`. A campaign start may inject the
bonus clue `pier_nine_mark` from a clean Pier Nine close. That clue
unlocks `use_pier_nine_mark` on the Case 2 briefing.

## 2. Case 3 — The Sealed Lantern Vault

`data/cases/lantern_vault.json` is the climactic finale. The cell
uncovers the Curia / Ash-Broker conspiracy behind Pier Nine and the
Cinder Choir.

Twelve scenes: `magister_briefing`, `curia_annex`, `broker_exchange`,
`parish_refuge`, `vault_approach`, `vault_stacks`,
`conspiracy_chamber`, `hollow_well`, `confrontation`, and three
endings — `vault_sealed`, `fractured_pact`, and `lantern_unmade`.

Faction loyalty branches open from campaign flags:

| Flag | Branch |
|---|---|
| `ash_ledger_clean` | Curia escort and `curia_quiet_seal` |
| `ash_ledger_compromised` | Ash-Broker pact for the second book |
| `choir_clean` | Parish guide from St. Vael |
| `choir_compromised` | Parish loyalty pledge |

Lanternlight and Hollow-Taint peril checks use Lore: The Hollow,
Mettle, and Resistance, and they write Corruption / Insanity deltas.

A campaign start may inject the bonus clue `choir_cipher_copy` from a
clean St. Vael close. That clue unlocks `use_choir_cipher_lead`.

## 3. Campaign schema

A campaign file is an object:

| Field | Meaning |
|---|---|
| `id` | Campaign id. |
| `title` | Display title. |
| `chapters` | Ordered chapter list. |
| `ending_outcomes` | Per-case, per-ending carry-over. |
| `epilogue_tiers` | Deterministic close outcomes. |

Chapters must run in this order:

1. case `ash_ledger`
2. downtime
3. case `cinder_choir`
4. downtime
5. case `lantern_vault`
6. epilogue

`load_campaign` validates the schema, loads every referenced case
through CaseEngine, checks bestiary ids, and requires at least nine
scenes and three endings per case.

## 4. Run state

`CampaignRunState` tracks:

| Field | Meaning |
|---|---|
| `campaign_id` | Loaded campaign. |
| `chapter_index` | Current chapter. |
| `phase` | `case`, `downtime`, `epilogue`, or `complete`. |
| `current_case_id` | Active case, if any. |
| `case_state` | Active CaseRunState. |
| `completed_endings` | One record per closed case. |
| `campaign_flags` | Persistent flags unlocked by endings. |
| `faction_standing_deltas` | Cumulative standing change. |
| `hub` | CampaignHubState carry-over. |
| `corruption_total` / `insanity_total` | Sum of case meter deltas. |
| `seals` | Remaining Lanternate seals. |
| `epilogue` | Chosen close, once evaluated. |
| `completed` | True after the epilogue. |
| `step_log` | Campaign events. |

`start_campaign` opens Case 1 with the hub Subtlety and caller seals.

## 5. Case close and carry-over

When a case reaches an ending, the runner:

1. Records the ending, debrief, clues, and flags.
2. Unlocks the ending's campaign flags.
3. Writes case Subtlety back to the hub.
4. Adds debrief Influence and case Influence delta to the hub.
5. Applies the ending heat delta and faction standing deltas.
6. Applies case Corruption / Insanity deltas to hub member snapshots
   through `Campaign.ApplyCaseMeters` / `apply_case_meters`.
7. Carries remaining seals into the next case.
8. Advances to downtime, or to the epilogue after Case 3.

`ApplyCaseMeters` / `apply_case_meters` walks the hub roster in order.
A positive Hollow-Taint delta calls `Corruption.GainCorruption` /
`gain_corruption`. A negative delta calls `ReduceCorruption` /
`reduce_corruption`. A positive Mental Fracture delta calls
`Insanity.GainInsanity` / `gain_insanity`. A negative delta calls
`ReduceInsanity` / `reduce_insanity`. Threshold crossings therefore
resolve Willpower tests, Blights, Trauma, and Disorders. The settle
record and campaign step log include `meter_events` for each retinue
member: old and new meters, thresholds crossed, Blights gained, and
Disorders assigned or escalated. Player-facing summaries use
**retinue**.

Case XP awards go through `Progression.AwardXp` / `award_xp` so
lifetime XP, available XP, career rank, and rank title stay aligned
before the Safe House XP screen opens.

## 6. Entry modifiers

The previous ending may grant the next case:

| Modifier | Effect |
|---|---|
| `bonus_clues` | Clues added at case start. |
| `subtlety_shift` | Added to hub Subtlety before the case opens. |
| `influence_stipend` | Influence added to the hub. |
| `add_flags` | Case flags added at start. |

Campaign flags are also copied onto the new case so loyalty branches
can gate on earlier endings.

## 7. Downtime chapters

A downtime chapter uses the hub as it stands after the previous case.
Every living active member needs an assignment. `resolve_campaign_downtime`
runs one downtime cycle, then opens the next case with entry modifiers.

## 8. Epilogue

After Case 3 the runner evaluates epilogue tiers by descending
priority. The first matching tier wins. Exactly one fallback exists.

| Id | Close |
|---|---|
| `hollow_collapse` / `hollow_collapse_fracture` | Cell Hollow-Taint or Mental Fracture 50+, or a member lost / shattered. |
| `cell_burned` / `cell_burned_vault` | Subtlety 24 or lower, or Case 3 exposed. |
| `quiet_lantern` | All three cases clean, Subtlety 50+, low meters, Curia standing 20+. |
| `curia_reckoning` | Vault sealed, Subtlety 35+, Curia standing 20+. |
| `parish_watch` | Choir silenced cleanly, vault not exposed, parish standing 10+. |
| `ash_bargain` | Vault closed on a fractured pact, broker standing −20+. |
| `compromised_watch` | Fallback. |

Cell meters are the higher of campaign totals and hub member snapshots.

## 9. Serialization

`export_campaign_progress` writes a JSON-ready object, including the
serialized hub and any active case progress. `import_campaign_progress`
restores it. A round trip preserves chapter, flags, endings, hub,
meters, seals, epilogue, and the step log.

## 10. Parity

Both engines load `tests/campaign_parity_fixtures.json` and must agree
on case validation, Case 2 / Case 3 playthroughs, campaign start,
entry modifiers, downtime carry-over, meter threshold events, six
campaign closes, and progress export / import.
