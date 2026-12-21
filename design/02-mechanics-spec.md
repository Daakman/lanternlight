# Mechanics Spec — Phase 0 (faithful interpretation, house rules marked)

This is *our* spec, written from the published system design as understood
and re-expressed in original words. It is not a transcription of any
rulebook. Anything marked **[HOUSE RULE]** is our Phase 0 simplification —
tunable, and flagged so playtesting can revisit it.

## 1. Dice core

- All tests use a single **d100** (two ten-sided dice: tens + units).
- Roll **under** the target number. Roll of **01 = critical success**;
  roll of **00 (i.e. 100) = critical failure**, regardless of target.
- **Dramatic failure** [HOUSE RULE]: a failed roll by 10 or more.
  **Dramatic success** [HOUSE RULE]: a success by 10 or more.
- Tests can be **assisted** (a second character adds +10) [HOUSE RULE,
  capped at one assistant per test in v1].

## 2. Characteristics

Nine characteristics, values as percentages (typical starting range 25–60):

| Abbr | Name | Primary uses |
|---|---|---|
| WS | Weapon Skill | Melee attack accuracy |
| BS | Ballistic Skill | Ranged attack accuracy |
| STR | Strength | Melee damage, force, Athletics |
| TGH | Toughness | Wounds, damage reduction, Resistance |
| AGIL | Agility | Dodge/evade, movement, Mobility |
| INT | Intelligence | Knowledge, Tech-Use, Lore |
| PER | Perception | Situational awareness and noticing detail |
| WP | Willpower | Psychic power, Mettle, Interrogation |
| FEL | Fellowship | Social skills, Diplomacy, Medicae |

**Characteristic bonus** = floor((value − 1) / 10). E.g. 45 → bonus 4,
60 → bonus 5. Used for damage, wounds, movement, etc.

## 3. Skills

Each skill belongs to exactly one characteristic. A skill test:

```
target = characteristic + skill_bonus - difficulty_penalty + situational_modifiers
roll d100; success if roll <= target
```

Skill bonuses are multiples of 10 (10, 20, 30…). Starting skills come from
homeworld + career (see `data/skills.json`, `data/homeworlds.json`,
`data/careers.json`).

### Degrees of difficulty [HOUSE RULE — expressed as target penalties]

| Degree | Penalty | Typical use |
|---|---|---|
| Easy | −30 | Routine, well-prepared, or well-equipped |
| Normal | 0 | Standard test |
| Hard | −20 | Dangerous, unfamiliar, or under pressure |
| Extreme | −40 | Life-or-death, impossible odds |

## 4. Character creation

Order: **homeworld → career → characteristics → skills → talents/traits/flaws → gear.**

- Homeworld grants base characteristic adjustments, starting skills,
  traits, and a **wounds modifier** (see §5).
- Career grants a career-path (rank 1), starting skills, talents, gear.
- **Characteristics** [HOUSE RULE — simplified allocation]: start at a
  base of 30 in each; homeworld/career modifiers apply; player then adds
  **six +5 bonuses**, max two (+10) per characteristic. (This mirrors the
  source design's constrained allocation without copying its tables.)

## 5. Health, damage, armour

- **Wounds** [Phase 1.1 wounds-buffer model]: `6 + Toughness bonus + d5 +
  homeworld wounds modifier` at creation (roughly 8–16). The d5-only
  `d5 + modifier` model (1–7 wounds) made single hits lethal, which the
  2nd edition fixed by raising starting pools; we adopt that fix while
  keeping the rest faithful to the d100 system. Advancing Toughness later adds wounds
  per the career-path rules (Phase 1+). All numbers live in
  `data/combat.json`.
- **Critical damage** [Phase 1.1]: damage *beyond* remaining
  wounds spills into a separate pool capped at 10. Filling it = death.
  Phase 1.1 uses simple conditions only: `wounded` / `severely wounded`
  (crit >= 5) / `down` (0 wounds) / `dead` (crit = 10). Full crit tables
  are Phase 2+ work.
- **Damage resolution**: damage inflicted = weapon damage roll + attacker
  characteristic bonus (STR for melee, as applicable) **minus** defender's
  Toughness bonus. Then armour: if weapon penetration >= armour rating,
  armour provides no protection; otherwise subtract remaining armour.
  [HOUSE RULE: simplified from the source's per-location system; v1 has
  no hit locations.]
- At 0 wounds: character is **down** (incapacitated) but not necessarily
  dead — further damage fills the critical-damage pool (see above).

## 6. Combat (summary — full rules in Phase 1)

- Round order by initiative: `AGIL bonus × 10 + d10` [HOUSE RULE].
- Each activation: move up to movement points, then one action
  (attack, brace, dodge, use item, cast power). One limited bonus action.
- Hit test: WS/BS + situational modifiers (range band, cover, moving,
  target size) vs. difficulty Normal by default; target may dodge with
  an Agility test (Phase 1+).
- Weapons are defined in `data/weapons.json`: damage die, penetration,
  range band, traits (automatic, bayonet, etc.).

## 7. Corruption, insanity, fate

- **Corruption** and **Insanity** are 0–100 meters. Gains come from
  witnessing horrors, using psychic powers, and certain choices.
  Thresholds (10/20/30… as a starting point) trigger mutation or mental
  disorders [HOUSE RULE values]. At 100 the character is beyond help
  (removed from the retinue) — the Magister's problem, not a reload prompt.
- **Fate points**: start with 3. Spend to reroll a failed test, or to
  grant a narrative advantage. Regain rarely (major story beats only).
  Losing all fate points is a meaningful, permanent-ish condition.

## 8. Psychic powers

Deferred to Phase 4 in full. Phase 0 scope: the **Seer** career exists in
data with a flag `psychic: true`; powers, Hollow backlash, and Hollow effects arrive
after the non-Seer loop is proven. WP is the scaling characteristic.

## 9. Progression

- Experience from objectives and investigation, not raw kill count.
- Advances cost XP on increasing thresholds per characteristic/skill
  (Phase 0 placeholder chart in `data/careers.json`; refine in Phase 1).
- Career-path ranks gate new talents and special abilities.
- Talents: a catalogue in Phase 1 (e.g. "Awareness", "Cool under fire"),
  each with prerequisites — no copied text, original descriptions.

## 10. Data-first rule

Every number above lives in `data/*.json` when implemented. Code must not
hard-code characteristic names, difficulty penalties, or career stats.
Changing a JSON value must change the game; that is the test.
