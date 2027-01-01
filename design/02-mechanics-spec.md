# Mechanics Spec — Vesper Inquest's Original Rules

This is Vesper Inquest's own rules spec, written for this game and
implemented from the data files in `data/`. Anything marked
**[HOUSE RULE]** is a Vesper Inquest simplification — tunable, and
flagged so playtesting can revisit it. All numbers live in `data/*.json`;
see §10.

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
| MEL | Melee | Melee attack accuracy |
| MRK | Marksmanship | Ranged attack accuracy |
| STR | Strength | Melee damage, force, Athletics |
| TGH | Toughness | Wounds, damage reduction, Resistance |
| AGIL | Agility | Dodge/evade, movement, Mobility |
| INT | Intelligence | Knowledge, Artifice, Lore |
| PER | Perception | Situational awareness and noticing detail |
| WP | Willpower | Psychic power, Mettle, Interrogation |
| PRS | Presence | Social skills, Diplomacy, Chirurgy |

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
  **six +5 bonuses**, max two (+10) per characteristic. The cap keeps
  every starting build within a narrow band while still letting a
  player lean into one or two strengths.

## 5. Health, damage, armour

- **Wounds** [Phase 1.1 wounds-buffer model]: `6 + Toughness bonus + d5 +
  homeworld wounds modifier` at creation (roughly 8–16). A d5-only pool
  (1–7 wounds) made single hits lethal in playtesting, so Vesper
  Inquest gives every character a base pool plus a Toughness-scaled
  buffer. Advancing Toughness later adds wounds per the career-path
  rules (Phase 1+). All numbers live in `data/combat.json`.
- **Critical damage** [Phase 1.1]: damage *beyond* remaining
  wounds spills into a separate pool capped at 10. Filling it = death.
  Phase 1.1 uses simple conditions only: `wounded` / `severely wounded`
  (crit >= 5) / `down` (0 wounds) / `dead` (crit = 10). The Wound
  Severity track in `data/criticals.json` (§10b) applies on each hit
  that adds critical damage. The top band, Slain (10+), kills the
  target immediately.
- **Damage resolution**: damage inflicted = weapon damage roll + attacker
  characteristic bonus (STR for melee, as applicable) **minus** defender's
  Toughness bonus. Then armour: if weapon penetration >= armour rating,
  armour provides no protection; otherwise subtract remaining armour.
  The armour rating used is per-location when the defender has one for
  the hit's location (see §10b), falling back to the scalar rating.
- At 0 wounds: character is **down** (incapacitated) but not necessarily
  dead — further damage fills the critical-damage pool (see above).
  Downed combatants skip turns. A later hit on a downed combatant adds
  its full post-soak damage to the critical pool.

## 6. Combat (summary — full rules in Phase 1)

- Round order by initiative: `AGIL bonus × 10 + d10` [HOUSE RULE].
- Each activation: move up to movement points, then one action
  (attack, brace, dodge, use item, channel a power). One limited bonus action.
- Hit test: MEL/MRK + situational modifiers (range band, cover, moving,
  target size) vs. difficulty Normal by default; target may dodge with
  an Agility test (Phase 1+).
- Weapons are defined in `data/weapons.json`: damage die, penetration,
  range band, traits (automatic, bayonet, etc.).

## 7. Corruption, Mental Fracture, and Lantern-Sparks

- **Hollow-Taint (Corruption)** and **Mental Fracture** are 0–100 meters.
  Gains come from witnessing horrors, channeling powers, and certain
  choices. Thresholds trigger Blights or mental disorders (tables in
  `data/corruption.json` and `data/fracture.json`). At 100 the character
  is beyond help (removed from the retinue) — the Magister's problem,
  not a reload prompt.
- **Lantern-Sparks**: generated characters start with `starting_sparks_max`
  from `data/sparks.json` (2). Spend `sparks_current` to reroll a failed test
  or apply another Lantern-Spark use. Regain between missions up to
  `sparks_max`. Losing all Sparks is a meaningful condition.

## 8. Channeling powers

Seers channel the Lanternlight with Willpower tests scaled by their
Channel Rating. Channeling happens in three modes — **Restrained**
(halved effective rating, never triggers Hollow Ripples on doubles),
**Steady** (full rating, doubles trigger Hollow Ripples), and
**Overdriven** (rating plus an overdrive bonus, Ripples always trigger;
a Ripple total of 75+ escalates to Hollow Backlash). Hollow Ripples and
Hollow Backlash are d100 tables in `data/perils.json`; full rules are in
`design/07-powers-and-perils-spec.md`.

## 9. Progression

- Experience from objectives and investigation, not raw kill count.
- Advances cost XP on increasing thresholds per characteristic/skill
  (Phase 0 placeholder chart in `data/careers.json`; refine in Phase 1).
- Career-path ranks gate new talents and special abilities.
- Talents: a catalogue in `data/talents.json`, each with prerequisites
  and original descriptions.

## 10a. Degrees, firing modes, tactical actions and Lantern's Wrath

- **Degrees of success / failure**: on a success,
  `degrees_of_success = floor((target - roll) / 10)`; on a failure it is 0.
  On a failure, `degrees_of_failure = floor((roll - target) / 10)`; on a
  success it is 0. A critical failure (roll 100) always counts as a
  failure.
- **Firing modes** (all values in `data/combat.json` under
  `firing_modes`; weapon RoF/clip/reload in `data/weapons.json`):
  *Single Shot* — +0, 1 hit, 1 round. *Volley* (internal id
  `semi_burst`) — +5 MRK, 1 hit plus 1 extra hit per full 20 points of
  margin (target minus roll, on a hit), capped at min(semi RoF, rounds
  actually fired), costing the semi RoF in rounds (or whatever remains).
  Every Volley hit strikes the primary target. *Sweep* (internal id
  `full_burst`) — +0 MRK, 1 hit plus 1 extra hit per full 15 points of
  margin, capped at min(full RoF, rounds actually fired), costing the
  full RoF in rounds. Hit #1 strikes the primary target; each extra hit
  is spent round-robin across living hostiles adjacent to the primary
  target (ordered by unit id), then the primary target while it is
  still alive, so a Sweep spreads across adjacent foes when present
  and lands all extra hits on the primary target when none are
  adjacent. A mode whose RoF is 0 is unavailable.
  Clip 0 means unlimited ammunition: the weapon never runs dry. A
  natural attack roll at or above the mode's jam threshold jams the
  weapon: no hits, ammo is still spent, and the weapon cannot fire
  until a Clear Jam action. A jammed weapon never keeps firing. Firing
  with an empty clip does nothing and consumes no dice. Reload
  refills the clip at the weapon's `reload_actions` cost. Burst dodge:
  the defender dodges once against the whole burst using the same 01/100
  crit rules as every other test; if the dodge succeeds no hit lands,
  otherwise every hit lands (extra hits are not individually dodged).
  On the tactical loop, Single Shot and Volley cost 1 Half Action,
  Sweep costs 1 Full Action, and Clear Jam costs 1 Half Action. Weapon qualities `reliable` and `unreliable` in
  `data/combat.json` `weapon_qualities` adjust the jam threshold:
  Reliable raises it to 100; Unreliable lowers the mode threshold by 5.
- **Tactical actions** (bonuses in `data/combat.json` under
  `tactical_actions`): *Half Aim* +10 and *Full Aim* +20 to the next
  attack, consumed by that attack. *All-Out Attack* (melee only) +20 MEL;
  the attacker cannot dodge or parry until their next turn.
  *Defensive Stance* −20 to incoming attacks until the combatant's next
  turn. *Suppressive Fire* with a full-auto-capable weapon consumes the
  full-auto RoF (or the remaining clip), makes a MRK test at −20, and
  each target makes a Willpower test at −20 or becomes *Pinned* until a
  successful Willpower *Rally* test. Jams apply to suppressive fire.
  Turn-start clears the "until next turn" flags; pinned and jammed
  state persist until rally / clear jam.
- **Lantern's Wrath** [HOUSE RULE]: when a damage die rolls its maximum,
  roll a d100 confirmation against the attack target. On success, roll
  one extra damage die of the same size (added before Toughness and
  armour, like the base roll); chain while extra dice keep coming up
  maximum, capped at the `lanterns_wrath.max_extra_dice` value in
  `data/combat.json` (5). If the rule is disabled or its data section is
  missing, damage rolls behave exactly as before.

## 10b. Hit locations and Wound Severity

- **Hit location** [HOUSE RULE]: on a successful attack that is not
  evaded by a reaction, roll a separate d10 location die from the
  encounter RNG stream and look it up in the `hit_locations` chart in
  `data/combat.json`: 1 head, 2 right arm, 3 left arm, 4–6 body,
  7–8 right leg, 9–10 left leg. Aimed attacks shift the rolled location
  one step along the ordered chart (head, right arm, left arm, body,
  right leg, left leg) toward the chosen location, defaulting to the
  head. Misses, jams and dodges report no location.
- **Per-location armour**: each hit uses the defender's armour rating for
  that location when one is set (`armour_by_location`), otherwise the
  defender's scalar armour rating. Penetration and Toughness work as in
  §5, per hit.
- **Volley and Sweep hit locations**: the first hit takes the location
  from the d10 location die; later hits on the primary target follow the
  `burst_location_progression` list for the starting location in
  `data/combat.json`. Tokens `arm` and `leg` resolve to the starting
  side (right side when the burst does not start on that limb). Past
  the end of the list the burst stays on the last listed location. An
  empty progression list is treated as missing data and falls back to
  the default progression for that starting location. Extra Sweep hits
  on an adjacent (secondary) target each roll their own d10 location.
  A Volley stops once a hit downs or kills the primary target; a Sweep
  continues onto adjacent hostiles while any candidate remains.
- **Wound Severity**: when a hit adds critical damage, the engines
  resolve the Wound Severity track in `data/criticals.json`. The
  defender's cumulative critical total (clamped to 1–10) selects a
  band: 1–3 Staggered, 4–6 Maimed, 7–9 Critical, 10+ Slain. The
  struck location alone selects the effect for that band: head stuns
  (heavier stun and fatigue at higher bands); arms suffer fatigue, then
  a disabled limb; body bleeds (heavier fatigue at higher bands);
  legs suffer fatigue, then prone, then a disabled limb. The weapon's
  damage type (`impact`, `rending`, `energy` or `explosive` — set per
  weapon in `data/weapons.json` and `data/bestiary.json`; missing
  values default to `impact`) adds at most one rider condition from
  `damage_type_riders`: energy → `burning`, rending → `bleeding`,
  explosive → `concussed`, impact → none. The result is reported on
  the attack result (`critical_injuries`) with its severity, band,
  band label, location, damage type, rider, description and effect
  flags (`stunned_rounds`, `bleeding`, `limb_disabled`, `fatigue`,
  `prone`). The tactical loop applies those flags through the
  condition system (`data/conditions.json` / `data/turn_order.json`),
  recording disabled limbs. The Slain band is reported as `fatal` and
  kills the target immediately: wounds drop to 0 and the
  critical-damage pool is filled. Death also occurs when the
  critical-damage pool fills (§5). The `critical_survive` talent can
  still save a combatant at the cap. A Volley stops resolving further
  hits once a hit downs or kills the primary target; a Sweep instead
  spends remaining extra hits on adjacent hostiles while any
  candidate remains. Wipe recovery: a retinue member
  downed in a wipe gets back up at 1 wound, capped at
  `max_critical_damage − 1`; anyone Dead, whether they died in the
  wipe battle or in an earlier battle, stays Dead. Recovery never
  burns a Lantern-Spark; an un-offered death still gets its explicit
  Lantern-Spark choice.

## 10. Data-first rule

Every number above lives in `data/*.json`. Code must not hard-code
characteristic names, difficulty penalties, or career stats.
Changing a JSON value must change the game; that is the test.
