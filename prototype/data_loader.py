"""Load and validate data/*.json. Code must read stats from here, never hard-code them."""
import json
import pathlib
import re

_DAMAGE_RE = re.compile(r"^(\d+)d(\d+)([+-]\d+)?$")


def load_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def _entries(payload, key, filename):
    if not isinstance(payload, dict) or not isinstance(payload.get(key), list):
        raise ValueError(f"{filename}: expected a top-level list under key {key!r}")
    seen = set()
    for entry in payload[key]:
        if not isinstance(entry, dict) or "id" not in entry:
            raise ValueError(f"{filename}: entry under {key!r} has no 'id': {entry!r}")
        if entry["id"] in seen:
            raise ValueError(f"{filename}: duplicate id {entry['id']!r} under {key!r}")
        seen.add(entry["id"])
    return payload[key]


def validate_data(data, data_dir="data"):
    """Raise ValueError on the first structural problem found in loaded data.
    Cheap sanity checks only: shapes, unique ids, cross-references that code
    dereferences unconditionally."""
    chars = _entries(data["characteristics"], "characteristics", "characteristics.json")
    char_ids = {c["id"] for c in chars}
    if not isinstance(data["characteristics"].get("difficulty"), dict) or not data["characteristics"]["difficulty"]:
        raise ValueError("characteristics.json: missing or empty 'difficulty'")
    for c in chars:
        if not isinstance(c.get("abbr"), str) or not c["abbr"]:
            raise ValueError(f"characteristics.json: {c['id']!r} has no 'abbr'")
    for s in _entries(data["skills"], "skills", "skills.json"):
        if s.get("characteristic") not in char_ids:
            raise ValueError(f"skills.json: {s['id']!r} uses unknown characteristic {s.get('characteristic')!r}")
    for hw in _entries(data["homeworlds"], "homeworlds", "homeworlds.json"):
        for cid in hw.get("characteristic_modifiers", {}):
            if cid not in char_ids:
                raise ValueError(f"homeworlds.json: {hw['id']!r} modifies unknown characteristic {cid!r}")
    skill_ids = {s["id"] for s in data["skills"]["skills"]}
    for car in _entries(data["careers"], "careers", "careers.json"):
        for sk in car.get("starting_skills", {}):
            if sk not in skill_ids:
                raise ValueError(f"careers.json: {car['id']!r} grants unknown skill {sk!r}")
        for cid in car.get("characteristic_modifiers", {}):
            if cid not in char_ids:
                raise ValueError(f"careers.json: {car['id']!r} modifies unknown characteristic {cid!r}")
    for w in _entries(data["weapons"], "weapons", "weapons.json"):
        if w.get("type") not in ("melee", "ranged"):
            raise ValueError(f"weapons.json: {w['id']!r} has unknown type {w.get('type')!r}")
        if not _DAMAGE_RE.match(str(w.get("damage", ""))):
            raise ValueError(f"weapons.json: {w['id']!r} has bad damage expression {w.get('damage')!r}")
        if not isinstance(w.get("penetration"), int):
            raise ValueError(f"weapons.json: {w['id']!r} needs an integer 'penetration'")
        if w.get("damage_type") not in ("impact", "rending", "energy", "explosive"):
            raise ValueError(f"weapons.json: {w['id']!r} has unknown damage_type {w.get('damage_type')!r}")
    criticals = data.get("criticals", {})
    if not isinstance(criticals, dict) or not isinstance(criticals.get("critical_injuries"), list):
        raise ValueError("criticals.json: expected a top-level list under key 'critical_injuries'")
    seen_criticals = set()
    for entry in criticals["critical_injuries"]:
        if not isinstance(entry, dict):
            raise ValueError(f"criticals.json: entry is not an object: {entry!r}")
        key = (entry.get("damage_type"), entry.get("location"), entry.get("severity"))
        if (entry.get("damage_type") not in ("impact", "rending", "energy", "explosive")
                or entry.get("location") not in ("head", "right_arm", "left_arm", "body",
                                                 "right_leg", "left_leg")
                or not isinstance(entry.get("severity"), int) or not 1 <= entry["severity"] <= 10
                or not isinstance(entry.get("description"), str) or not entry["description"]
                or not isinstance(entry.get("effects"), dict)
                or not isinstance(entry.get("instant_death"), bool)):
            raise ValueError(f"criticals.json: malformed entry: {entry!r}")
        if key in seen_criticals:
            raise ValueError(f"criticals.json: duplicate entry {key!r}")
        seen_criticals.add(key)
    if len(seen_criticals) != 240:
        raise ValueError(f"criticals.json: expected 240 entries, found {len(seen_criticals)}")
    weapon_ids = {w["id"] for w in data["weapons"]["weapons"]}
    for e in _entries(data["enemies"], "enemies", "enemies.json"):
        for cid in e.get("characteristics", {}):
            if cid not in char_ids:
                raise ValueError(f"enemies.json: {e['id']!r} has unknown characteristic {cid!r}")
        if e.get("weapon") and e["weapon"] not in weapon_ids:
            raise ValueError(f"enemies.json: {e['id']!r} uses unknown weapon {e['weapon']!r}")
    combat = data["combat"]
    if not isinstance(combat.get("starting_wounds"), dict) or not isinstance(combat.get("critical_damage"), dict):
        raise ValueError("combat.json: needs 'starting_wounds' and 'critical_damage' objects")
    if not isinstance(combat["critical_damage"].get("max"), int):
        raise ValueError("combat.json: critical_damage.max must be an integer")
    _validate_talents(data, char_ids, skill_ids)
    _validate_progression(data, char_ids, skill_ids)
    _validate_corruption(data)
    _validate_insanity(data)
    _validate_powers(data, char_ids)
    _validate_perils(data)
    _validate_fate_gear(data)
    _validate_investigation(data)
    _validate_shell_content(data, data_dir)
    return data


_TALENT_CATEGORIES = {"Combat", "Social", "Lore", "Stealth", "Resilience"}
_TALENT_REQUIRED = ("id", "name", "category", "tier", "xp_cost", "prerequisites", "repeatable", "effects", "description")


def _validate_talents(data, char_ids, skill_ids):
    talents = _entries(data["talents"], "talents", "talents.json")
    talent_ids = {t["id"] for t in talents}
    if not 18 <= len(talents) <= 24:
        raise ValueError(f"talents.json: expected 18-24 talents, found {len(talents)}")
    for talent in talents:
        for key in _TALENT_REQUIRED:
            if key not in talent:
                raise ValueError(f"talents.json: {talent['id']!r} missing {key!r}")
        if talent["category"] not in _TALENT_CATEGORIES:
            raise ValueError(f"talents.json: {talent['id']!r} has unknown category {talent['category']!r}")
        if talent["tier"] not in (1, 2, 3):
            raise ValueError(f"talents.json: {talent['id']!r} tier must be 1-3")
        if not isinstance(talent["xp_cost"], int) or talent["xp_cost"] <= 0:
            raise ValueError(f"talents.json: {talent['id']!r} needs a positive integer xp_cost")
        if not isinstance(talent["repeatable"], bool):
            raise ValueError(f"talents.json: {talent['id']!r} repeatable must be a bool")
        if not isinstance(talent["prerequisites"], dict):
            raise ValueError(f"talents.json: {talent['id']!r} prerequisites must be an object")
        if not isinstance(talent["effects"], dict):
            raise ValueError(f"talents.json: {talent['id']!r} effects must be an object")
        if not isinstance(talent["description"], str) or not talent["description"].strip():
            raise ValueError(f"talents.json: {talent['id']!r} needs a description")
        prereq = talent["prerequisites"]
        for cid in prereq.get("characteristics", {}):
            if cid not in char_ids:
                raise ValueError(f"talents.json: {talent['id']!r} requires unknown characteristic {cid!r}")
        for skill_id in prereq.get("skills", []):
            if skill_id not in skill_ids:
                raise ValueError(f"talents.json: {talent['id']!r} requires unknown skill {skill_id!r}")
        for req in prereq.get("talents", []):
            if req not in talent_ids:
                raise ValueError(f"talents.json: {talent['id']!r} requires unknown talent {req!r}")
        if "min_rank" in prereq and prereq["min_rank"] not in range(1, 9):
            raise ValueError(f"talents.json: {talent['id']!r} min_rank must be 1-8")


def _validate_progression(data, char_ids, skill_ids):
    prog = data["progression"]
    ranks = prog.get("career_ranks")
    if not isinstance(ranks, list) or len(ranks) != 8:
        raise ValueError("progression.json: career_ranks must list ranks 1-8")
    for i, band in enumerate(ranks, start=1):
        if band.get("rank") != i or not isinstance(band.get("xp_min"), int):
            raise ValueError(f"progression.json: career_ranks[{i}] is malformed")
        if i < 8 and not isinstance(band.get("xp_max"), int):
            raise ValueError(f"progression.json: rank {i} needs integer xp_max")
    char_adv = prog.get("characteristic_advance")
    if not isinstance(char_adv, dict) or char_adv.get("max_advances") != 4 or char_adv.get("bonus_per_advance") != 5:
        raise ValueError("progression.json: characteristic_advance must allow 4 advances of +5")
    costs = char_adv.get("costs", {})
    for aptitude in ("primary", "secondary", "unaligned"):
        if not isinstance(costs.get(aptitude), list) or len(costs[aptitude]) != 4:
            raise ValueError(f"progression.json: characteristic costs for {aptitude} must have 4 entries")
    skill_train = prog.get("skill_training")
    if not isinstance(skill_train, dict) or skill_train.get("max_tier") != 3:
        raise ValueError("progression.json: skill_training.max_tier must be 3")
    for kind in ("career", "non_career"):
        if not isinstance(skill_train.get("costs", {}).get(kind), list) or len(skill_train["costs"][kind]) != 3:
            raise ValueError(f"progression.json: skill costs for {kind} must have 3 entries")
    career_ids = {c["id"] for c in data["careers"]["careers"]}
    titles = prog.get("rank_titles")
    schemes = prog.get("career_schemes")
    if not isinstance(titles, dict) or not isinstance(schemes, dict):
        raise ValueError("progression.json: needs rank_titles and career_schemes objects")
    talent_ids = {t["id"] for t in data["talents"]["talents"]}
    for career_id in career_ids:
        if career_id not in titles or len(titles[career_id]) != 8:
            raise ValueError(f"progression.json: {career_id!r} needs 8 rank titles")
        scheme = schemes.get(career_id)
        if not isinstance(scheme, dict):
            raise ValueError(f"progression.json: missing career scheme for {career_id!r}")
        for cid in scheme.get("primary_characteristics", []) + scheme.get("secondary_characteristics", []):
            if cid not in char_ids:
                raise ValueError(f"progression.json: {career_id!r} lists unknown characteristic {cid!r}")
        ranks_map = scheme.get("ranks")
        if not isinstance(ranks_map, dict):
            raise ValueError(f"progression.json: {career_id!r} needs a ranks object")
        for rank in range(1, 9):
            entry = ranks_map.get(str(rank))
            if not isinstance(entry, dict):
                raise ValueError(f"progression.json: {career_id!r} missing rank {rank} scheme")
            for cid in entry.get("characteristics", []):
                if cid not in char_ids:
                    raise ValueError(f"progression.json: {career_id!r} rank {rank} unknown characteristic {cid!r}")
            for skill_id in entry.get("skills", []):
                if skill_id not in skill_ids:
                    raise ValueError(f"progression.json: {career_id!r} rank {rank} unknown skill {skill_id!r}")
            for talent_id in entry.get("talents", []):
                if talent_id not in talent_ids:
                    raise ValueError(f"progression.json: {career_id!r} rank {rank} unknown talent {talent_id!r}")


def _validate_d100_table(entries, filename, key, allow_over_100=False):
    if not isinstance(entries, list) or not entries:
        raise ValueError(f"{filename}: {key!r} must be a non-empty list")
    covered = set()
    seen = set()
    ceiling = 999 if allow_over_100 else 100
    for entry in entries:
        if not isinstance(entry, dict) or "id" not in entry:
            raise ValueError(f"{filename}: {key!r} entry missing id")
        if entry["id"] in seen:
            raise ValueError(f"{filename}: duplicate {key} id {entry['id']!r}")
        seen.add(entry["id"])
        lo, hi = entry.get("min"), entry.get("max")
        if not isinstance(lo, int) or not isinstance(hi, int) or lo < 1 or hi < lo or hi > ceiling:
            raise ValueError(f"{filename}: {key} {entry['id']!r} has a bad min/max band")
        for n in range(lo, hi + 1):
            if n in covered and n <= 100:
                raise ValueError(f"{filename}: {key} bands overlap at {n}")
            covered.add(n)
    if not allow_over_100:
        missing = [n for n in range(1, 101) if n not in covered]
        if missing:
            raise ValueError(f"{filename}: {key} does not cover d100 roll {missing[0]}")
    elif 1 not in covered or 100 not in covered:
        raise ValueError(f"{filename}: {key} must cover 1-100 and may extend above 100")


def _validate_stages(payload, filename, expected_ids):
    stages = payload.get("stages")
    if not isinstance(stages, list) or [s.get("id") for s in stages] != list(expected_ids):
        raise ValueError(f"{filename}: stages must be {list(expected_ids)}")
    covered = set()
    for stage in stages:
        lo, hi = stage.get("min"), stage.get("max")
        if not isinstance(lo, int) or not isinstance(hi, int) or lo > hi:
            raise ValueError(f"{filename}: stage {stage.get('id')!r} has a bad range")
        for n in range(lo, hi + 1):
            if n in covered:
                raise ValueError(f"{filename}: stage ranges overlap at {n}")
            covered.add(n)
        if not isinstance(stage.get("label"), str) or not stage["label"]:
            raise ValueError(f"{filename}: stage {stage.get('id')!r} needs a label")
    if covered != set(range(0, 101)):
        raise ValueError(f"{filename}: stages must cover 0-100")


def _validate_corruption(data):
    payload = data["corruption"]
    if payload.get("thresholds") != [30, 60, 90] or payload.get("lost_at") != 100:
        raise ValueError("corruption.json: thresholds must be [30, 60, 90] and lost_at 100")
    _validate_stages(payload, "corruption.json",
                     ("untouched", "tainted", "deeply_blighted", "hollow_touched", "lost_to_hollow"))
    blights = payload.get("blights")
    if not isinstance(blights, list) or not 10 <= len(blights) <= 12:
        raise ValueError("corruption.json: blights must list 10-12 entries")
    _validate_d100_table(blights, "corruption.json", "blights")
    if not isinstance(payload.get("purification"), dict):
        raise ValueError("corruption.json: missing purification rules")


def _validate_insanity(data):
    payload = data["insanity"]
    if payload.get("thresholds") != [10, 40, 60, 80] or payload.get("shattered_at") != 100:
        raise ValueError("insanity.json: thresholds must be [10, 40, 60, 80] and shattered_at 100")
    _validate_stages(payload, "insanity.json",
                     ("steady", "unsettled", "disturbed", "unhinged", "deranged", "shattered_mind"))
    disorders = payload.get("disorders")
    if not isinstance(disorders, list) or not 10 <= len(disorders) <= 12:
        raise ValueError("insanity.json: disorders must list 10-12 entries")
    _validate_d100_table(disorders, "insanity.json", "disorders")
    _validate_d100_table(payload.get("trauma"), "insanity.json", "trauma")
    _validate_d100_table(payload.get("shock"), "insanity.json", "shock", allow_over_100=True)
    ratings = payload.get("fear_ratings")
    if not isinstance(ratings, list) or [r.get("rating") for r in ratings] != [1, 2, 3, 4]:
        raise ValueError("insanity.json: fear_ratings must list ratings 1-4")
    if [r.get("modifier") for r in ratings] != [0, -10, -20, -30]:
        raise ValueError("insanity.json: fear rating modifiers must be 0, -10, -20, -30")
    for disorder in disorders:
        mods = disorder.get("modifiers")
        if not isinstance(mods, dict) or set(mods) != {"minor", "severe", "acute"}:
            raise ValueError(f"insanity.json: {disorder['id']!r} needs minor/severe/acute modifiers")


_DISCIPLINES = {"luminance", "resonance", "mending", "veilcraft", "read_the_room"}
_ACTION_COSTS = {"half", "full", "reaction"}
_POWER_REQUIRED = (
    "id", "name", "discipline", "xp_cost", "min_channel_rating", "action_cost",
    "range_meters_per_pr", "focus_modifier", "sustained", "damage_scales_with_pr",
    "effects", "description",
)


def _validate_powers(data, char_ids):
    payload = data["powers"]
    disciplines = _entries(payload, "disciplines", "powers.json")
    if {d["id"] for d in disciplines} != _DISCIPLINES:
        raise ValueError("powers.json: disciplines must be luminance, resonance, mending, veilcraft, read_the_room")
    powers = _entries(payload, "powers", "powers.json")
    if not 15 <= len(powers) <= 20:
        raise ValueError(f"powers.json: expected 15-20 powers, found {len(powers)}")
    for power in powers:
        for key in _POWER_REQUIRED:
            if key not in power:
                raise ValueError(f"powers.json: {power['id']!r} missing {key!r}")
        if power["discipline"] not in _DISCIPLINES:
            raise ValueError(f"powers.json: {power['id']!r} has unknown discipline {power['discipline']!r}")
        if power["action_cost"] not in _ACTION_COSTS:
            raise ValueError(f"powers.json: {power['id']!r} has unknown action_cost {power['action_cost']!r}")
        if power["min_channel_rating"] not in range(1, 7):
            raise ValueError(f"powers.json: {power['id']!r} min_channel_rating must be 1-6")
        if not isinstance(power["xp_cost"], int) or power["xp_cost"] <= 0:
            raise ValueError(f"powers.json: {power['id']!r} needs a positive integer xp_cost")
        if not isinstance(power["range_meters_per_pr"], int) or power["range_meters_per_pr"] < 0:
            raise ValueError(f"powers.json: {power['id']!r} range_meters_per_pr must be an integer >= 0")
        if not isinstance(power["focus_modifier"], int):
            raise ValueError(f"powers.json: {power['id']!r} focus_modifier must be an integer")
        if not isinstance(power["sustained"], bool) or not isinstance(power["damage_scales_with_pr"], bool):
            raise ValueError(f"powers.json: {power['id']!r} sustained and damage_scales_with_pr must be bools")
        if not isinstance(power["effects"], dict):
            raise ValueError(f"powers.json: {power['id']!r} effects must be an object")
        if not isinstance(power["description"], str) or not power["description"].strip():
            raise ValueError(f"powers.json: {power['id']!r} needs a description")
        opposed = power.get("opposed_characteristic")
        if opposed is not None and opposed not in char_ids:
            raise ValueError(f"powers.json: {power['id']!r} uses unknown opposed characteristic {opposed!r}")
        damage = power.get("damage_expr")
        if damage is not None and not _DAMAGE_RE.match(str(damage)):
            raise ValueError(f"powers.json: {power['id']!r} has bad damage expression {damage!r}")
        heal = (power.get("effects") or {}).get("heal_expr")
        if heal is not None and not _DAMAGE_RE.match(str(heal)):
            raise ValueError(f"powers.json: {power['id']!r} has bad heal expression {heal!r}")


def _validate_perils(data):
    payload = data["perils"]
    modes = payload.get("casting_modes")
    if not isinstance(modes, dict) or set(modes) != {"fettered", "unfettered", "overdriven"}:
        raise ValueError("perils.json: casting_modes must define fettered, unfettered, and overdriven")
    if modes["fettered"].get("triggers_ripples_on_doubles") is not False:
        raise ValueError("perils.json: fettered must not trigger Hollow Ripples on doubles")
    if modes["unfettered"].get("triggers_ripples_on_doubles") is not True:
        raise ValueError("perils.json: unfettered must trigger Hollow Ripples on doubles")
    if modes["overdriven"].get("always_triggers_ripples") is not True:
        raise ValueError("perils.json: overdriven must always trigger Hollow Ripples")
    if modes["overdriven"].get("overdriven_perils_at") != 75:
        raise ValueError("perils.json: overdriven must escalate to Perils at 75")
    if payload.get("doubles") != [11, 22, 33, 44, 55, 66, 77, 88, 99, 100]:
        raise ValueError("perils.json: doubles must list 11, 22, ..., 99, 100")
    ripples = payload.get("hollow_ripples")
    if not isinstance(ripples, list) or not 10 <= len(ripples) <= 12:
        raise ValueError("perils.json: hollow_ripples must list 10-12 entries")
    _validate_d100_table(ripples, "perils.json", "hollow_ripples", allow_over_100=True)
    perils = payload.get("perils_of_the_fall")
    if not isinstance(perils, list) or not 10 <= len(perils) <= 12:
        raise ValueError("perils.json: perils_of_the_fall must list 10-12 entries")
    _validate_d100_table(perils, "perils.json", "perils_of_the_fall", allow_over_100=True)
    if not any(entry.get("escalate_to_perils") for entry in ripples):
        raise ValueError("perils.json: hollow_ripples needs at least one escalating band")


_FATE_USES = {
    "reroll_failed_test", "add_bonus_dos", "heal_d5_wounds",
    "shrug_stun_and_fatigue", "auto_win_initiative",
}
_CONDITION_IDS = {
    "stunned", "bleeding", "blinded", "prone", "deafened", "burning", "fatigued", "unconscious",
}
_HIT_LOCATIONS = {"head", "right_arm", "left_arm", "body", "right_leg", "left_leg"}


def _validate_fate_gear(data):
    fate = data["fate"]
    uses = _entries(fate, "uses", "fate.json")
    if {u["id"] for u in uses} != _FATE_USES:
        raise ValueError("fate.json: uses must list the five Lantern-Spark spend options")
    if not isinstance(fate.get("burn"), dict) or fate["burn"].get("id") != "burn_fate":
        raise ValueError("fate.json: burn.id must be burn_fate")
    if fate.get("starting_fate_max") != 2:
        raise ValueError("fate.json: starting_fate_max must be 2")
    conditions = _entries(data["conditions"], "conditions", "conditions.json")
    if {c["id"] for c in conditions} != _CONDITION_IDS:
        raise ValueError("conditions.json: must list the eight standard conditions")
    if not isinstance(data["conditions"].get("fatigue"), dict):
        raise ValueError("conditions.json: missing fatigue rules")
    armour = _entries(data["armour"], "armour", "armour.json")
    if not 10 <= len(armour) <= 12:
        raise ValueError(f"armour.json: expected 10-12 pieces, found {len(armour)}")
    locations = set(data["armour"].get("locations") or [])
    if locations != _HIT_LOCATIONS:
        raise ValueError("armour.json: locations must be the six hit locations")
    for piece in armour:
        for key in ("name", "tier", "locations", "ap", "weight_kg", "availability", "cost_crowns"):
            if key not in piece:
                raise ValueError(f"armour.json: {piece['id']!r} missing {key!r}")
        for location in piece["locations"]:
            if location not in _HIT_LOCATIONS:
                raise ValueError(f"armour.json: {piece['id']!r} has unknown location {location!r}")
    gear = _entries(data["gear"], "gear", "gear.json")
    if not 12 <= len(gear) <= 15:
        raise ValueError(f"gear.json: expected 12-15 items, found {len(gear)}")
    if not isinstance(data["gear"].get("encumbrance"), dict):
        raise ValueError("gear.json: missing encumbrance rules")
    for item in gear:
        for key in ("name", "weight_kg", "slot", "skill_bonuses", "cost_crowns"):
            if key not in item:
                raise ValueError(f"gear.json: {item['id']!r} missing {key!r}")


_SUBTLETY_BANDS = ("compromised", "watched", "unnoticed", "ghost_cell", "invisible")
_AVAILABILITY_IDS = (
    "ubiquitous", "abundant", "plentiful", "common", "average",
    "scarce", "rare", "very_rare", "near_unique",
)
_CLUE_CATEGORIES = {"physical", "testimony", "ledger", "hollow_trace"}
_LEAD_STATUSES = {"uninvestigated", "active", "resolved", "dead_end"}


def _validate_investigation(data):
    payload = data["investigation"]
    subtlety = payload.get("subtlety")
    if not isinstance(subtlety, dict):
        raise ValueError("investigation.json: missing subtlety object")
    if subtlety.get("min") != 0 or subtlety.get("max") != 100 or subtlety.get("default") != 50:
        raise ValueError("investigation.json: subtlety must be 0-100 with default 50")
    bands = subtlety.get("bands")
    if not isinstance(bands, list) or [b.get("id") for b in bands] != list(_SUBTLETY_BANDS):
        raise ValueError("investigation.json: subtlety bands must be compromised through invisible")
    covered = set()
    expected_mods = {"compromised": -20, "watched": -10, "unnoticed": 0, "ghost_cell": 10, "invisible": 20}
    for band in bands:
        lo, hi = band.get("min"), band.get("max")
        if not isinstance(lo, int) or not isinstance(hi, int) or lo > hi:
            raise ValueError(f"investigation.json: band {band.get('id')!r} has a bad range")
        if band.get("covert_modifier") != expected_mods[band["id"]]:
            raise ValueError(f"investigation.json: band {band['id']!r} has the wrong covert modifier")
        for n in range(lo, hi + 1):
            if n in covered:
                raise ValueError(f"investigation.json: subtlety bands overlap at {n}")
            covered.add(n)
    if covered != set(range(0, 101)):
        raise ValueError("investigation.json: subtlety bands must cover 0-100")
    events = _entries(subtlety, "events", "investigation.json")
    event_ids = {e["id"] for e in events}
    for required in ("loud_firefight", "flash_lanternate_seal", "quiet_bribe",
                     "clean_extraction", "burn_cover", "false_identity_check_pass"):
        if required not in event_ids:
            raise ValueError(f"investigation.json: missing subtlety event {required!r}")
        event = next(e for e in events if e["id"] == required)
        if not isinstance(event.get("delta"), int):
            raise ValueError(f"investigation.json: event {required!r} needs an integer delta")
    mods = payload.get("availability_modifiers")
    if not isinstance(mods, dict) or set(mods) != set(_AVAILABILITY_IDS):
        raise ValueError("investigation.json: availability_modifiers must list every rarity tier")
    expected_avail = {
        "ubiquitous": 30, "abundant": 20, "plentiful": 10, "common": 0, "average": -10,
        "scarce": -20, "rare": -30, "very_rare": -40, "near_unique": -60,
    }
    if mods != expected_avail:
        raise ValueError("investigation.json: availability modifiers do not match the requisition table")
    req = payload.get("requisition")
    if not isinstance(req, dict) or not isinstance(req.get("seal_trade"), dict):
        raise ValueError("investigation.json: missing requisition.seal_trade")
    if req["seal_trade"].get("subtlety_delta") != -10 or req["seal_trade"].get("influence_bonus") != 10:
        raise ValueError("investigation.json: seal trade must be -10 Subtlety for +10 Influence")
    inv = payload.get("investigation")
    if not isinstance(inv, dict):
        raise ValueError("investigation.json: missing investigation object")
    if set(inv.get("clue_categories") or []) != _CLUE_CATEGORIES:
        raise ValueError("investigation.json: clue categories must be physical, testimony, ledger, hollow_trace")
    if set(inv.get("lead_statuses") or []) != _LEAD_STATUSES:
        raise ValueError("investigation.json: lead statuses are incomplete")
    sample = payload.get("sample_case")
    if not isinstance(sample, dict):
        raise ValueError("investigation.json: missing sample_case")
    for clue in _entries(sample, "clues", "investigation.json"):
        if clue.get("category") not in _CLUE_CATEGORIES:
            raise ValueError(f"investigation.json: clue {clue['id']!r} has unknown category")
    for lead in _entries(sample, "leads", "investigation.json"):
        if lead.get("status") not in _LEAD_STATUSES:
            raise ValueError(f"investigation.json: lead {lead['id']!r} has unknown status")
    influence = payload.get("influence")
    if not isinstance(influence, dict) or influence.get("default") != 25:
        raise ValueError("investigation.json: influence.default must be 25")


def _catalog_ids(path, key, filename):
    payload = load_json(path)
    if not isinstance(payload, dict) or not isinstance(payload.get(key), list):
        raise ValueError(f"{filename}: expected a top-level list under key {key!r}")
    ids = set()
    for entry in payload[key]:
        if not isinstance(entry, dict) or not isinstance(entry.get("id"), str) or not entry["id"]:
            raise ValueError(f"{filename}: entry under {key!r} has no 'id'")
        ids.add(entry["id"])
    return ids


def _require_shell_string(obj, key, where):
    value = obj.get(key) if isinstance(obj, dict) else None
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f"{where}: missing {key!r}")
    return value


def _require_known_id(known, entry_id, where):
    if entry_id not in known:
        raise ValueError(f"{where} references unknown id {entry_id!r}")


def _validate_item_ids(obj, item_ids, where):
    if not isinstance(obj, dict):
        return
    for key in ("item_ids", "weapon_ids", "armour_ids", "gear_ids"):
        if key not in obj:
            continue
        values = obj[key]
        if not isinstance(values, list):
            raise ValueError(f"{where}: {key} must be a list")
        for item_id in values:
            if not isinstance(item_id, str) or not item_id:
                raise ValueError(f"{where}: {key} entries must be strings")
            _require_known_id(item_ids, item_id, f"{where} {key}")


def _validate_skirmish(skirmish_id, skirmish, map_ids, enemy_ids, item_ids):
    where = f"shell_content.json skirmish {skirmish_id!r}"
    if not isinstance(skirmish, dict):
        raise ValueError(f"{where} must be an object")
    declared = _require_shell_string(skirmish, "id", where)
    if declared != skirmish_id:
        raise ValueError(f"shell_content.json: skirmish key {skirmish_id!r} must match id {declared!r}")
    _require_shell_string(skirmish, "title", where)
    map_id = _require_shell_string(skirmish, "map_id", where)
    _require_known_id(map_ids, map_id, f"{where} map_id")
    _require_shell_string(skirmish, "briefing", where)
    enemies = skirmish.get("enemy_ids")
    if not isinstance(enemies, list) or not enemies:
        raise ValueError(f"{where} needs a non-empty enemy_ids list")
    for enemy_id in enemies:
        if not isinstance(enemy_id, str) or not enemy_id:
            raise ValueError(f"{where} enemy_ids must be strings")
        _require_known_id(enemy_ids, enemy_id, f"{where} enemy_ids")
    _validate_item_ids(skirmish, item_ids, where)
    defaults = skirmish.get("defaults")
    if defaults is None:
        return
    if not isinstance(defaults, dict):
        raise ValueError(f"{where} defaults must be an object")
    _validate_item_ids(defaults, item_ids, f"{where} defaults")
    recruits = defaults.get("recruits")
    if recruits is None:
        return
    if not isinstance(recruits, list):
        raise ValueError(f"{where} defaults.recruits must be a list")
    for recruit in recruits:
        if not isinstance(recruit, dict):
            raise ValueError(f"{where} recruit must be an object")
        _require_shell_string(recruit, "name", f"{where} recruit")
        if not isinstance(recruit.get("seed_offset"), int):
            raise ValueError(f"{where} recruit needs an integer seed_offset")


def _validate_shell_content(data, data_dir="data"):
    payload = data.get("shell_content")
    if not isinstance(payload, dict):
        raise ValueError("shell_content.json: root must be an object")
    _require_shell_string(payload, "default_lead_name", "shell_content.json")
    maps = payload.get("maps")
    dialogue = payload.get("dialogue")
    skirmishes = payload.get("skirmishes")
    companions = payload.get("companions")
    if not isinstance(maps, dict):
        raise ValueError("shell_content.json: missing maps")
    if not isinstance(dialogue, dict):
        raise ValueError("shell_content.json: missing dialogue")
    if not isinstance(skirmishes, dict):
        raise ValueError("shell_content.json: missing skirmishes")
    if not isinstance(companions, dict):
        raise ValueError("shell_content.json: missing companions")

    root = pathlib.Path(data_dir)
    map_ids = _catalog_ids(root / "tactical_maps.json", "maps", "tactical_maps.json")
    enemy_ids = _catalog_ids(root / "bestiary.json", "adversaries", "bestiary.json")
    item_ids = (
        {entry["id"] for entry in data["weapons"]["weapons"]}
        | {entry["id"] for entry in data["gear"]["gear"]}
        | {entry["id"] for entry in data["armour"]["armour"]}
    )

    default_map = _require_shell_string(maps, "default_case_map", "shell_content.json maps")
    _require_known_id(map_ids, default_map, "shell_content.json maps.default_case_map")
    for key in ("case_maps", "conflict_maps"):
        table = maps.get(key)
        if not isinstance(table, dict):
            raise ValueError(f"shell_content.json maps.{key} must be an object")
        for case_or_conflict, map_id in table.items():
            if not isinstance(map_id, str) or not map_id:
                raise ValueError(f"shell_content.json maps.{key} {case_or_conflict!r} must be a map id")
            _require_known_id(map_ids, map_id, f"shell_content.json maps.{key} {case_or_conflict!r}")

    default_greeting = _require_shell_string(dialogue, "default_greeting", "shell_content.json dialogue")
    if "{npc}" not in default_greeting:
        raise ValueError("shell_content.json dialogue.default_greeting must include {npc}")
    greetings = dialogue.get("greetings")
    if not isinstance(greetings, dict):
        raise ValueError("shell_content.json: dialogue.greetings must be an object")
    for npc, greeting in greetings.items():
        if not isinstance(greeting, str) or not greeting.strip():
            raise ValueError(f"shell_content.json: greeting for {npc!r} must be a non-empty string")

    for required in ("title", "hub"):
        if required not in skirmishes:
            raise ValueError(f"shell_content.json: missing skirmish {required!r}")
        _validate_skirmish(required, skirmishes[required], map_ids, enemy_ids, item_ids)
    for extra_id, extra in skirmishes.items():
        if extra_id in ("title", "hub"):
            continue
        _validate_skirmish(extra_id, extra, map_ids, enemy_ids, item_ids)

    assigned_id = _require_shell_string(companions, "assigned_id", "shell_content.json companions")
    roster = companions.get("roster")
    if not isinstance(roster, list) or not roster:
        raise ValueError("shell_content.json: companions.roster must be a non-empty list")
    seen = set()
    for companion in roster:
        if not isinstance(companion, dict):
            raise ValueError("shell_content.json: companion roster entries must be objects")
        companion_id = _require_shell_string(companion, "id", "shell_content.json companion")
        _require_shell_string(companion, "name", f"shell_content.json companion {companion_id!r}")
        if not isinstance(companion.get("seed_offset"), int):
            raise ValueError(f"shell_content.json: companion {companion_id!r} needs an integer seed_offset")
        if companion_id in seen:
            raise ValueError(f"shell_content.json: duplicate companion id {companion_id!r}")
        seen.add(companion_id)
        _validate_item_ids(companion, item_ids, f"shell_content.json companion {companion_id!r}")
    if assigned_id not in seen:
        raise ValueError(f"shell_content.json: assigned_id {assigned_id!r} is not on the companion roster")


def load_all(data_dir="data"):
    d = pathlib.Path(data_dir)
    return validate_data({
        "characteristics": load_json(d / "characteristics.json"),
        "skills": load_json(d / "skills.json"),
        "homeworlds": load_json(d / "homeworlds.json"),
        "careers": load_json(d / "careers.json"),
        "weapons": load_json(d / "weapons.json"),
        "enemies": load_json(d / "enemies.json"),
        "combat": load_json(d / "combat.json"),
        "talents": load_json(d / "talents.json"),
        "progression": load_json(d / "progression.json"),
        "corruption": load_json(d / "corruption.json"),
        "insanity": load_json(d / "insanity.json"),
        "powers": load_json(d / "powers.json"),
        "perils": load_json(d / "perils.json"),
        "fate": load_json(d / "fate.json"),
        "conditions": load_json(d / "conditions.json"),
        "armour": load_json(d / "armour.json"),
        "gear": load_json(d / "gear.json"),
        "investigation": load_json(d / "investigation.json"),
        "criticals": load_json(d / "criticals.json"),
        "shell_content": load_json(d / "shell_content.json"),
    }, data_dir)


def by_id(collection, entry_id, kind="entry"):
    for item in collection:
        if item["id"] == entry_id:
            return item
    raise KeyError(f"unknown {kind}: {entry_id!r}")


def difficulty_penalty(data, difficulty: str) -> int:
    try:
        return data["characteristics"]["difficulty"][difficulty.lower()]["penalty"]
    except KeyError:
        raise ValueError(f"unknown difficulty: {difficulty!r}") from None
