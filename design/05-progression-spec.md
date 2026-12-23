# Progression Spec — Talents, XP & Career Ranks

Lanternfall advancement is a d100 career-path spend: earn lifetime XP,
rise through eight ranks, then spend unspent XP on characteristic
advances, skill training, and talents unlocked by the current career
scheme. All numbers live in `data/progression.json` and
`data/talents.json`. Engines never hard-code costs, titles, or talent
effects.

This spec sits beside the Phase 1 placeholder chart in
`data/careers.json` (`advance_thresholds_xp`). The older
`advance_characteristic` / `advance_skill` helpers still spend the
legacy `xp` pool with +10 steps so existing tests and saves keep
working. New work should use the rank-and-scheme APIs below.

## 1. Experience

| Field | Meaning |
|---|---|
| `xp_total` | Lifetime XP awarded. Never decreases. Career rank is derived from this value. |
| `xp_spent` | XP already spent on scheme advances, skill training, and talents. |
| `xp_available` | Derived: `xp_total - xp_spent`. |
| `xp` | Legacy spendable pool. Kept in lock-step with `xp_available` after every award or purchase so older adventure code still reads `character.xp`. |

`award_xp(character, amount)` rejects negative amounts, adds to both
`xp` and `xp_total`, then recalculates `career_rank` and the
career-specific rank title.

Starting characters begin at Rank 1 with 0 XP unless a fixture or save
says otherwise. Adventure debrief still awards XP through `award_xp`.

## 2. Career ranks

Eight ranks. Thresholds are inclusive:

| Rank | Lifetime XP |
|---|---|
| 1 | 0–499 |
| 2 | 500–999 |
| 3 | 1000–1999 |
| 4 | 2000–2999 |
| 5 | 3000–5999 |
| 6 | 6000–7999 |
| 7 | 8000–9999 |
| 8 | 10000+ |

Each of the ten careers in `data/careers.json` has eight original rank
titles in `progression.json` → `rank_titles`. Example: a Lawkeeper at
500 XP is Rank 2, **Watch Sergeant**.

`get_career_rank(xp_total, career_id=None, data=None)` returns the rank
number and title. Rank never drops when XP is spent.

## 3. Characteristic advances

Each characteristic may be advanced at most **four** times. Each
purchase adds **+5**. The four steps are named Simple, Intermediate,
Trained, and Expert.

Cost depends on the career aptitude of that characteristic:

| Aptitude | Simple | Intermediate | Trained | Expert |
|---|---|---|---|---|
| Primary | 100 | 250 | 500 | 750 |
| Secondary | 250 | 500 | 750 | 1000 |
| Unaligned | 500 | 750 | 1000 | 1500 |

Primary characteristics are the career's three signature stats.
Secondary characteristics are the next three listed on the scheme.
Every other characteristic is unaligned.

A characteristic may be purchased only if it appears on the career
scheme at the character's current rank **or any earlier rank**. Later
ranks keep earlier unlocks.

`characteristic_advances[char_id]` stores the 0–4 purchase count.

## 4. Skill training

Skill tiers are a chain. You cannot skip a step.

| Tier | Name | Test bonus | Prerequisite |
|---|---|---|---|
| 0 | Untrained | skill not owned | — |
| 1 | Trained | +0 | — |
| 2 | +10 | +10 | Trained |
| 3 | +20 | +20 | +10 |

Career skills (any skill listed on the scheme at the current or an
earlier rank) cost 100 / 200 / 300. Skills that are not on the scheme
cannot be trained through the career path.

A starting skill bonus of 10 is treated as already at the +10 tier, so
the next purchase is +20. The bonus is written into `character.skills`,
which skill tests already add to the characteristic. `skill_tiers`
stores the 0–3 chain.

## 5. Talents

`data/talents.json` is the catalog. Each talent has:

- `id`, `name`, `category` (`Combat`, `Social`, `Lore`, `Stealth`, `Resilience`)
- `tier` 1–3 and `xp_cost`
- optional `prerequisites`: `min_rank`, `characteristics` (minimum
  values), `skills` (must be trained), `talents` (must already own)
- `repeatable` and optional `max_ranks`
- structured `effects` plus a short original `description`

A talent may be bought only if it is unlocked by the career scheme at
the current or an earlier rank. Non-repeatable talents reject a second
purchase. Repeatable talents such as **Sound Constitution** increment a
count and apply immediate effects again (Sound Constitution: +1 maximum
wound and +1 current wound).

Starting career talents remain on `character.talents` as names. The
purchase APIs match either catalog ids or those names, so a Line
Trooper who already has Rapid Reload cannot buy it again.

## 6. Career advance schemes

`career_schemes[career_id]` lists:

- `primary_characteristics` / `secondary_characteristics`
- per rank: newly unlocked `characteristics`, `skills`, and `talents`

Unlocks accumulate. Rank 3 still has every Rank 1 and Rank 2 option.

`list_available_advances(character, data)` returns structured
characteristic, skill, and talent rows with cost, eligibility, and a
block reason. That payload is the contract for a future character-sheet
/ level-up UI.

## 7. Purchase APIs

Both engines expose the same deterministic operations:

- `can_buy_characteristic_advance` / `buy_characteristic_advance`
- `can_buy_skill_advance` / `buy_skill_advance`
- `can_buy_talent` / `buy_talent`
- `list_available_advances`

A failed `can_buy_*` check reports the first block: unknown id, not on
scheme, rank too low, missing characteristic/skill/talent prerequisite,
tier skip, maxed advances, already owned, or insufficient XP.

## 8. Save / load

Saves write the new fields beside the legacy ones. Loading an older
save that only has `xp` hydrates `xp_total` from `xp + xp_spent` and
recomputes rank. Missing `skill_tiers` are inferred from current skill
bonuses. Missing talent counts treat each listed talent as rank 1.

## 9. Parity

Python (`prototype/progression.py`) is the reference. C#
(`src/Lanternfall.Core/Progression.cs`) must match it on every case in
`tests/progression_parity_fixtures.json`. Combat fixtures stay in
`tests/parity_fixtures.json`.
