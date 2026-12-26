# Character Creation Wizard Spec

Lanternfall acolytes can be built through a dedicated wizard. Homeworlds,
backgrounds, careers, omen bands, and LCG constants live in
`data/chargen.json`. Python (`prototype/chargen.py`) is the reference.
C# (`src/Lanternfall.Core/CharGen.cs`) must match
`tests/chargen_parity_fixtures.json`.

The loader is self-contained. It does not go through `data_loader.py` or
`GameData.cs`. Skill, talent, and gear ids reuse the existing catalogues
in `data/skills.json`, `data/talents.json`, and `data/gear.json`. Output
`MemberSnapshot` records are compatible with `prototype/party.py` /
`Party.cs` and `prototype/save_load.py` / `SaveLoad.cs`.

## 1. Wizard order

1. Name
2. Homeworld
3. Background
4. Career / role
5. Characteristics (`rolled` or `point_buy`)
6. Talent choice and skill choice
7. Wounds roll (`1–5`), Lantern-Spark roll (`1–10`), omen roll (`1–100`). Each of those three rolls is taken once and then locks. A new character-creation session resets the lock. Characteristic rolls keep their existing repeat rule.
8. Starting Equipment (`starting_loadouts` in `data/chargen.json`)
9. Retinue. The screen says: "The Magister may assign other acolytes to your retinue as deemed necessary."

`build_character` validates every selection and returns
`{ member, summary }`.

## 2. Homeworlds

Six original homeworlds. Each grants exactly one `+5` and one `-5`
characteristic modifier, plus `wounds_base`, `sparks_base`, a
`sparks_threshold` on d10, starting skills, traits, and a description.

| Id | Name | Modifiers |
|---|---|---|
| `ash_hab_stacks` | Ash-Hab Stacks | PER +5, TGH −5 |
| `cinder_parish` | Cinder Parish | WP +5, AGIL −5 |
| `keel_hold` | Keel-Hold | AGIL +5, FEL −5 |
| `glass_waste` | Glass-Waste | TGH +5, INT −5 |
| `lantern_archive` | Lantern Archive | INT +5, STR −5 |
| `undercroft_warrens` | Undercroft Warrens | AGIL +5, WP −5 |

Starting wounds = `wounds_base + wounds_roll + omen wounds_delta`,
minimum 1.

Starting Lantern-Sparks = `sparks_base + 1` when
`sparks_roll >= sparks_threshold`, otherwise `sparks_base`. The same
value fills `fate_max` and `fate_current`.

## 3. Backgrounds

Six original backgrounds. Each grants starting skills, two skill
options, two talent options, starting gear ids, starting seals, and a
description.

| Id | Name | Seals |
|---|---|---|
| `dock_clerk` | Dock Clerk | 1 |
| `chapel_candle` | Chapel Candle-Bearer | 0 |
| `gutter_courier` | Gutter Courier | 0 |
| `parish_watch` | Parish Watch | 1 |
| `archive_copyist` | Archive Copyist | 0 |
| `caravan_outrider` | Caravan Outrider | 1 |

The player picks one `skill_choice` from `skill_options` (granted at
+10) and one `talent_choice` from `talent_options`. Starting talents
ignore later XP prerequisites. Seals are reported on `CharGenSummary`
so a retinue party can add them; they are not a `MemberSnapshot` field.

## 4. Careers / roles

Six original careers. Each lists three aptitudes, starting XP `400`,
starting skills, starting talents, a rank-1 title, optional gear, and a
description.

| Id | Name | Rank 1 |
|---|---|---|
| `lanternate_watcher` | Lanternate Watcher | Wick-Watcher |
| `wick_listener` | Wick-Listener | Bound Listener |
| `case_scribe` | Case-Scribe | Case-Scribe |
| `pyre_warden` | Pyre-Warden | Ash-Warden |
| `tunnel_scout` | Tunnel-Scout | Shaft-Runner |
| `seal_bearer` | Seal-Bearer | Lesser Seal |

`wick_listener` is psychic and starts with Channel Rating 1. Rank is 1.
`xp`, `xp_total`, and summary `starting_xp` are 400.

## 5. Rolled characteristics

`roll_characteristics` rolls each of the nine stats as `20 + 2d10`,
then applies homeworld modifiers. Faces may be caller-supplied or drawn
from the shared 32-bit LCG.

Optional `reroll_lowest=True` rerolls one `2d10` total: the lowest base
roll. Ties take the first characteristic in
`ws, bs, str, tgh, agil, int, per, wp, fel`.

The LCG is:

```
state = (1664525 × state + 1013904223) mod 2^32
d10 = 1 + ((state * 10) >> 32)
```

## 6. Point-buy characteristics

`allocate_point_buy` starts every characteristic at 25 and spends
exactly 60 free points, `0..15` per stat, before homeworld modifiers.
Invalid keys, negative points, more than 15 on one stat, or a total
other than 60 are rejected.

## 7. Omen / Divination

A 10-band d100 table covers `01–100` with no gaps or overlaps. Omens
apply small characteristic adjustments, `+1` wound, or a little
starting Corruption / Insanity paired with a bonus.

| Roll | Id | Effect |
|---|---|---|
| 01–10 | `lantern_holds` | WP +5 |
| 11–20 | `glass_nerve` | AGIL +5, STR −5 |
| 21–30 | `crowded_dreams` | PER +5, Insanity +2 |
| 31–40 | `ash_in_the_veins` | TGH +5, Corruption +2 |
| 41–50 | `steady_wick` | +1 wound |
| 51–60 | `uneasy_hands` | INT +5, AGIL −5 |
| 61–70 | `borrowed_courage` | WS +5, Insanity +1 |
| 71–80 | `quiet_favour` | FEL +5 |
| 81–90 | `hollow_echo` | WP +5, Insanity +3 |
| 91–100 | `magister_mark` | +1 wound, Corruption +2 |

Characteristics clamp to 1–100 after every modifier.

## 8. Skills, talents, traits, gear

Skill bonuses add across homeworld, background, career, and the chosen
skill. Talents are the career grants plus the chosen background talent.
Traits are homeworld traits, the background name, and any omen traits.
Gear is the union of homeworld, background, and career kits, copied
into `gear`, `inventory`, and `equipped_gear`. The chosen starting
loadout then adds its weapons, armour, and field gear, and sets
`equipped_weapon` / `equipped_armour`. If no loadout is supplied,
`field_issue` remains the default kit.

The five starting kits are balanced so none is strictly better:

| Kit | Identity | Tradeoff |
|---|---|---|
| Enforcer | Rifle 1d10+1 pen 1, clip 10, reload Half; combat stick; vest AP 2; Apothecary Kit | Modest magazine |
| Autorifle | Rifle 1d10 pen 0, clip 30, reload Full; combat stick; vest AP 2; Apothecary Kit; Field Dressing; Far-Glass | Weaker per-shot punch |
| Stormgun | Gun 1d10 pen 0, clip 30; serrated blade 1d10+4 pen 2; vest AP 2; Apothecary Kit | Softer gun than the Enforcer rifle |
| Sidearm | Pistol 1d10 short range, clip 6; serrated blade; wrap AP 1; Apothecary Kit; Field Dressing; Lock-pick Roll; Glow-Rod | Light armour and short reach |
| Warden | Enforcer rifle; greatcoat AP 3 on body and arms; Field Dressing | No melee backup and thinner medical stores |

## 9. MemberSnapshot output contract

`member` is a full `MemberSnapshot` dict:

- identity: `name`, `homeworld_id`, `career_id`
- `characteristics`, `skills`, `talents`, `traits`, `gear`
- `max_wounds` / `wounds`, `corruption`, `insanity`
- Lantern-Sparks on `fate_max` and `fate_current`
- `xp` / `xp_total` 400, `career_rank` 1, `career_rank_title`
- `psychic`, `channel_rating`, `influence` 25
- `inventory` and `equipped_gear` match `gear`

`summary` (`CharGenSummary`) records the wizard choices, omen, seals,
base rolls or point-buy allocations, and final characteristics.
Background id lives on the summary because `MemberSnapshot` has no
background field.

## 10. Quick-start generator

`generate_random_acolyte(data, name, seed)` builds a rolled acolyte
from one seed. Initial state is `(seed mod 2^32) XOR FNV-1a 32(name)`.
The LCG then picks homeworld, background, and career from id-sorted
lists, rolls 18 d10 faces, picks talent and skill options, then rolls
wounds, sparks, and omen. Python and C# produce the same acolyte for
any `(name, seed)`.

Every new acolyte also receives the `field_issue` kit from
`data/chargen.json`: Enforcer rifle equipped, combat stick carried,
padded hab-vest worn (body AP 2), and a Field Apothecary Kit.

## 11. Parity

Both engines load `tests/chargen_parity_fixtures.json` and must agree
on rolled stats, reroll-lowest, point-buy results and errors, omen
lookups, full `build_character` snapshots, and
`generate_random_acolyte`.
