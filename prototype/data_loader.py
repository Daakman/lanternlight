"""Load and validate data/*.json. Code must read stats from here, never hard-code them."""
import json
import pathlib
import re

_DAMAGE_RE = re.compile(r"^(\d+)d(\d+)([+-]\d+)?$")
_WEAPON_TYPES = {"melee", "ranged"}
_DAMAGE_TYPES = {"impact", "rending", "energy", "explosive"}
_HIT_LOCATIONS = {"head", "right_arm", "left_arm", "body", "right_leg", "left_leg"}
_TALENT_CATEGORIES = {"Combat", "Social", "Lore", "Stealth", "Resilience"}
_TALENT_REQUIRED = ("id", "name", "category", "tier", "xp_cost", "prerequisites", "repeatable", "effects", "description")
_ACTION_COSTS = {"half", "full", "reaction"}
_POWER_REQUIRED = (
    "id", "name", "discipline", "xp_cost", "min_channel_rating", "action_cost",
    "range_meters_per_pr", "focus_modifier", "sustained", "damage_scales_with_pr",
    "effects", "description",
)
_CASTING_MODES = {"fettered", "unfettered", "overdriven"}
_CLUE_CATEGORIES = {"physical", "testimony", "ledger", "hollow_trace"}
_LEAD_STATUSES = {"uninvestigated", "active", "resolved", "dead_end"}
_CRITICAL_SEVERITIES = range(1, 11)


def load_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def _is_int(value):
    return isinstance(value, int) and not isinstance(value, bool)


def _require_int(value, message):
    if not _is_int(value):
        raise ValueError(message)
    return value


def _entries(payload, key, filename):
    if not isinstance(payload, dict) or not isinstance(payload.get(key), list):
        raise ValueError(f"{filename}: expected a top-level list under key {key!r}")
    seen = set()
    for entry in payload[key]:
        if not isinstance(entry, dict) or "id" not in entry:
            raise ValueError(f"{filename}: entry under {key!r} has no 'id': {entry!r}")
        entry_id = entry["id"]
        if not isinstance(entry_id, str) or not entry_id:
            raise ValueError(f"{filename}: entry under {key!r} needs a non-empty string id")
        if entry_id in seen:
            raise ValueError(f"{filename}: duplicate id {entry_id!r} under {key!r}")
        seen.add(entry_id)
    return payload[key]


def validate_data(data, data_dir="data"):
    """Raise ValueError on the first structural problem found in loaded data.
    Shape, unique ids, domain values the engine requires, and cross-references.
    Balance defaults and catalog-size windows live in content-lint tests."""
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
        if w.get("type") not in _WEAPON_TYPES:
            raise ValueError(f"weapons.json: {w['id']!r} has unknown type {w.get('type')!r}")
        if not _DAMAGE_RE.match(str(w.get("damage", ""))):
            raise ValueError(f"weapons.json: {w['id']!r} has bad damage expression {w.get('damage')!r}")
        if not _is_int(w.get("penetration")):
            raise ValueError(f"weapons.json: {w['id']!r} needs an integer 'penetration'")
        if w.get("damage_type") not in _DAMAGE_TYPES:
            raise ValueError(f"weapons.json: {w['id']!r} has unknown damage_type {w.get('damage_type')!r}")
    _validate_criticals(data)
    combat = data["combat"]
    if not isinstance(combat.get("starting_wounds"), dict) or not isinstance(combat.get("critical_damage"), dict):
        raise ValueError("combat.json: needs 'starting_wounds' and 'critical_damage' objects")
    if not _is_int(combat["critical_damage"].get("max")):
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
    _validate_iso_rooms(data, data_dir)
    return data


def _validate_criticals(data):
    criticals = data.get("criticals", {})
    if not isinstance(criticals, dict) or not isinstance(criticals.get("critical_injuries"), list):
        raise ValueError("criticals.json: expected a top-level list under key 'critical_injuries'")
    seen_criticals = set()
    for entry in criticals["critical_injuries"]:
        if not isinstance(entry, dict):
            raise ValueError(f"criticals.json: entry is not an object: {entry!r}")
        key = (entry.get("damage_type"), entry.get("location"), entry.get("severity"))
        if (entry.get("damage_type") not in _DAMAGE_TYPES
                or entry.get("location") not in _HIT_LOCATIONS
                or not _is_int(entry.get("severity")) or entry["severity"] not in _CRITICAL_SEVERITIES
                or not isinstance(entry.get("description"), str) or not entry["description"]
                or not isinstance(entry.get("effects"), dict)
                or not isinstance(entry.get("instant_death"), bool)):
            raise ValueError(f"criticals.json: malformed entry: {entry!r}")
        if key in seen_criticals:
            raise ValueError(f"criticals.json: duplicate entry {key!r}")
        seen_criticals.add(key)
    expected = {
        (damage_type, location, severity)
        for damage_type in _DAMAGE_TYPES
        for location in _HIT_LOCATIONS
        for severity in _CRITICAL_SEVERITIES
    }
    missing = expected - seen_criticals
    if missing:
        sample = next(iter(sorted(missing)))
        raise ValueError(f"criticals.json: missing injury table entry {sample!r}")


def _validate_talents(data, char_ids, skill_ids):
    talents = _entries(data["talents"], "talents", "talents.json")
    talent_ids = {t["id"] for t in talents}
    for talent in talents:
        for key in _TALENT_REQUIRED:
            if key not in talent:
                raise ValueError(f"talents.json: {talent['id']!r} missing {key!r}")
        if talent["category"] not in _TALENT_CATEGORIES:
            raise ValueError(f"talents.json: {talent['id']!r} has unknown category {talent['category']!r}")
        if talent["tier"] not in (1, 2, 3):
            raise ValueError(f"talents.json: {talent['id']!r} tier must be 1-3")
        if not _is_int(talent["xp_cost"]) or talent["xp_cost"] <= 0:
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
        if "min_rank" in prereq and (not _is_int(prereq["min_rank"]) or prereq["min_rank"] < 1):
            raise ValueError(f"talents.json: {talent['id']!r} min_rank must be a positive integer")


def _validate_progression(data, char_ids, skill_ids):
    prog = data["progression"]
    ranks = prog.get("career_ranks")
    if not isinstance(ranks, list) or not ranks:
        raise ValueError("progression.json: career_ranks must be a non-empty list")
    previous_max = None
    for i, band in enumerate(ranks, start=1):
        if not isinstance(band, dict) or band.get("rank") != i or not _is_int(band.get("xp_min")):
            raise ValueError(f"progression.json: career_ranks[{i}] is malformed")
        if previous_max is not None and band["xp_min"] != previous_max + 1:
            raise ValueError(f"progression.json: rank {i} xp_min must follow the previous rank")
        if i < len(ranks):
            if not _is_int(band.get("xp_max")) or band["xp_max"] < band["xp_min"]:
                raise ValueError(f"progression.json: rank {i} needs integer xp_max >= xp_min")
            previous_max = band["xp_max"]
        elif band.get("xp_max") is not None:
            raise ValueError("progression.json: the last career rank must leave xp_max open")
    rank_count = len(ranks)
    char_adv = prog.get("characteristic_advance")
    if not isinstance(char_adv, dict):
        raise ValueError("progression.json: missing characteristic_advance")
    max_advances = _require_int(char_adv.get("max_advances"), "progression.json: max_advances must be an integer")
    if max_advances <= 0:
        raise ValueError("progression.json: max_advances must be positive")
    _require_int(char_adv.get("bonus_per_advance"), "progression.json: bonus_per_advance must be an integer")
    costs = char_adv.get("costs", {})
    if not isinstance(costs, dict):
        raise ValueError("progression.json: characteristic_advance.costs must be an object")
    for aptitude in ("primary", "secondary", "unaligned"):
        entries = costs.get(aptitude)
        if not isinstance(entries, list) or len(entries) != max_advances:
            raise ValueError(f"progression.json: characteristic costs for {aptitude} must have {max_advances} entries")
        for cost in entries:
            if not _is_int(cost) or cost <= 0:
                raise ValueError(f"progression.json: characteristic costs for {aptitude} must be positive integers")
    skill_train = prog.get("skill_training")
    if not isinstance(skill_train, dict):
        raise ValueError("progression.json: missing skill_training")
    max_tier = _require_int(skill_train.get("max_tier"), "progression.json: skill_training.max_tier must be an integer")
    if max_tier <= 0:
        raise ValueError("progression.json: skill_training.max_tier must be positive")
    skill_costs = skill_train.get("costs", {})
    if not isinstance(skill_costs, dict):
        raise ValueError("progression.json: skill_training.costs must be an object")
    for kind in ("career", "non_career"):
        entries = skill_costs.get(kind)
        if not isinstance(entries, list) or len(entries) != max_tier:
            raise ValueError(f"progression.json: skill costs for {kind} must have {max_tier} entries")
        for cost in entries:
            if not _is_int(cost) or cost <= 0:
                raise ValueError(f"progression.json: skill costs for {kind} must be positive integers")
    career_ids = {c["id"] for c in data["careers"]["careers"]}
    titles = prog.get("rank_titles")
    schemes = prog.get("career_schemes")
    if not isinstance(titles, dict) or not isinstance(schemes, dict):
        raise ValueError("progression.json: needs rank_titles and career_schemes objects")
    talent_ids = {t["id"] for t in data["talents"]["talents"]}
    for career_id in career_ids:
        title_list = titles.get(career_id)
        if not isinstance(title_list, list) or len(title_list) != rank_count:
            raise ValueError(f"progression.json: {career_id!r} needs {rank_count} rank titles")
        if any(not isinstance(title, str) or not title.strip() for title in title_list):
            raise ValueError(f"progression.json: {career_id!r} rank titles must be non-empty strings")
        scheme = schemes.get(career_id)
        if not isinstance(scheme, dict):
            raise ValueError(f"progression.json: missing career scheme for {career_id!r}")
        for cid in scheme.get("primary_characteristics", []) + scheme.get("secondary_characteristics", []):
            if cid not in char_ids:
                raise ValueError(f"progression.json: {career_id!r} lists unknown characteristic {cid!r}")
        ranks_map = scheme.get("ranks")
        if not isinstance(ranks_map, dict):
            raise ValueError(f"progression.json: {career_id!r} needs a ranks object")
        for rank in range(1, rank_count + 1):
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
    for talent in data["talents"]["talents"]:
        min_rank = talent.get("prerequisites", {}).get("min_rank")
        if min_rank is not None and min_rank not in range(1, rank_count + 1):
            raise ValueError(f"talents.json: {talent['id']!r} min_rank must be 1-{rank_count}")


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
        if not _is_int(lo) or not _is_int(hi) or lo < 1 or hi < lo or hi > ceiling:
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


def _validate_stages(payload, filename):
    stages = payload.get("stages")
    if not isinstance(stages, list) or not stages:
        raise ValueError(f"{filename}: stages must be a non-empty list")
    covered = set()
    seen = set()
    for stage in stages:
        if not isinstance(stage, dict):
            raise ValueError(f"{filename}: stage entries must be objects")
        stage_id = stage.get("id")
        if not isinstance(stage_id, str) or not stage_id:
            raise ValueError(f"{filename}: stage needs a non-empty id")
        if stage_id in seen:
            raise ValueError(f"{filename}: duplicate stage id {stage_id!r}")
        seen.add(stage_id)
        lo, hi = stage.get("min"), stage.get("max")
        if not _is_int(lo) or not _is_int(hi) or lo > hi:
            raise ValueError(f"{filename}: stage {stage_id!r} has a bad range")
        for n in range(lo, hi + 1):
            if n in covered:
                raise ValueError(f"{filename}: stage ranges overlap at {n}")
            covered.add(n)
        if not isinstance(stage.get("label"), str) or not stage["label"]:
            raise ValueError(f"{filename}: stage {stage_id!r} needs a label")
    meter_min = payload.get("min", 0)
    meter_max = payload.get("max", 100)
    if not _is_int(meter_min) or not _is_int(meter_max) or meter_min > meter_max:
        raise ValueError(f"{filename}: meter min/max must be integers with min <= max")
    if covered != set(range(meter_min, meter_max + 1)):
        raise ValueError(f"{filename}: stages must cover {meter_min}-{meter_max}")


def _validate_thresholds(payload, filename, terminal_key):
    thresholds = payload.get("thresholds")
    if not isinstance(thresholds, list) or not thresholds:
        raise ValueError(f"{filename}: thresholds must be a non-empty list")
    previous = None
    meter_min = payload.get("min", 0)
    meter_max = payload.get("max", 100)
    for value in thresholds:
        if not _is_int(value):
            raise ValueError(f"{filename}: thresholds must be integers")
        if previous is not None and value <= previous:
            raise ValueError(f"{filename}: thresholds must be strictly increasing")
        if value < meter_min or value > meter_max:
            raise ValueError(f"{filename}: threshold {value} is outside the meter range")
        previous = value
    terminal = payload.get(terminal_key)
    if not _is_int(terminal) or terminal < meter_min or terminal > meter_max:
        raise ValueError(f"{filename}: {terminal_key} must be an integer inside the meter range")


def _validate_corruption(data):
    payload = data["corruption"]
    if not isinstance(payload, dict):
        raise ValueError("corruption.json: root must be an object")
    _validate_thresholds(payload, "corruption.json", "lost_at")
    _validate_stages(payload, "corruption.json")
    blights = payload.get("blights")
    _validate_d100_table(blights, "corruption.json", "blights")
    if not isinstance(payload.get("purification"), dict):
        raise ValueError("corruption.json: missing purification rules")


def _validate_insanity(data):
    payload = data["insanity"]
    if not isinstance(payload, dict):
        raise ValueError("insanity.json: root must be an object")
    _validate_thresholds(payload, "insanity.json", "shattered_at")
    _validate_stages(payload, "insanity.json")
    disorders = payload.get("disorders")
    _validate_d100_table(disorders, "insanity.json", "disorders")
    _validate_d100_table(payload.get("trauma"), "insanity.json", "trauma")
    _validate_d100_table(payload.get("shock"), "insanity.json", "shock", allow_over_100=True)
    ratings = payload.get("fear_ratings")
    if not isinstance(ratings, list) or not ratings:
        raise ValueError("insanity.json: fear_ratings must be a non-empty list")
    seen_ratings = set()
    for rating in ratings:
        if not isinstance(rating, dict) or not _is_int(rating.get("rating")) or not _is_int(rating.get("modifier")):
            raise ValueError("insanity.json: fear_ratings entries need integer rating and modifier")
        if rating["rating"] in seen_ratings:
            raise ValueError(f"insanity.json: duplicate fear rating {rating['rating']}")
        seen_ratings.add(rating["rating"])
    for disorder in disorders:
        mods = disorder.get("modifiers")
        if not isinstance(mods, dict) or set(mods) != {"minor", "severe", "acute"}:
            raise ValueError(f"insanity.json: {disorder['id']!r} needs minor/severe/acute modifiers")


def _validate_powers(data, char_ids):
    payload = data["powers"]
    disciplines = _entries(payload, "disciplines", "powers.json")
    discipline_ids = {d["id"] for d in disciplines}
    if not discipline_ids:
        raise ValueError("powers.json: disciplines must be a non-empty list")
    powers = _entries(payload, "powers", "powers.json")
    for power in powers:
        for key in _POWER_REQUIRED:
            if key not in power:
                raise ValueError(f"powers.json: {power['id']!r} missing {key!r}")
        if power["discipline"] not in discipline_ids:
            raise ValueError(f"powers.json: {power['id']!r} has unknown discipline {power['discipline']!r}")
        if power["action_cost"] not in _ACTION_COSTS:
            raise ValueError(f"powers.json: {power['id']!r} has unknown action_cost {power['action_cost']!r}")
        if power["min_channel_rating"] not in range(1, 7):
            raise ValueError(f"powers.json: {power['id']!r} min_channel_rating must be 1-6")
        if not _is_int(power["xp_cost"]) or power["xp_cost"] <= 0:
            raise ValueError(f"powers.json: {power['id']!r} needs a positive integer xp_cost")
        if not _is_int(power["range_meters_per_pr"]) or power["range_meters_per_pr"] < 0:
            raise ValueError(f"powers.json: {power['id']!r} range_meters_per_pr must be an integer >= 0")
        if not _is_int(power["focus_modifier"]):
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
    if not isinstance(modes, dict) or set(modes) != _CASTING_MODES:
        raise ValueError("perils.json: casting_modes must define fettered, unfettered, and overdriven")
    for mode_id, mode in modes.items():
        if not isinstance(mode, dict):
            raise ValueError(f"perils.json: casting mode {mode_id!r} must be an object")
        for flag in ("triggers_ripples_on_doubles", "always_triggers_ripples"):
            if flag in mode and not isinstance(mode[flag], bool):
                raise ValueError(f"perils.json: {mode_id}.{flag} must be a bool")
        escalate = mode.get("overdriven_perils_at")
        if escalate is not None and not _is_int(escalate):
            raise ValueError(f"perils.json: {mode_id}.overdriven_perils_at must be an integer or null")
    doubles = payload.get("doubles")
    if not isinstance(doubles, list) or not doubles or any(not _is_int(value) for value in doubles):
        raise ValueError("perils.json: doubles must be a non-empty list of integers")
    ripples = payload.get("hollow_ripples")
    _validate_d100_table(ripples, "perils.json", "hollow_ripples", allow_over_100=True)
    perils = payload.get("perils_of_the_fall")
    _validate_d100_table(perils, "perils.json", "perils_of_the_fall", allow_over_100=True)
    if not any(entry.get("escalate_to_perils") for entry in ripples):
        raise ValueError("perils.json: hollow_ripples needs at least one escalating band")


def _validate_fate_gear(data):
    fate = data["fate"]
    uses = _entries(fate, "uses", "fate.json")
    if not uses:
        raise ValueError("fate.json: uses must be a non-empty list")
    if not isinstance(fate.get("burn"), dict) or not isinstance(fate["burn"].get("id"), str) or not fate["burn"]["id"]:
        raise ValueError("fate.json: burn needs a non-empty id")
    if not _is_int(fate.get("starting_fate_max")) or fate["starting_fate_max"] < 0:
        raise ValueError("fate.json: starting_fate_max must be an integer >= 0")
    conditions = _entries(data["conditions"], "conditions", "conditions.json")
    if not conditions:
        raise ValueError("conditions.json: conditions must be a non-empty list")
    if not isinstance(data["conditions"].get("fatigue"), dict):
        raise ValueError("conditions.json: missing fatigue rules")
    armour = _entries(data["armour"], "armour", "armour.json")
    locations = set(data["armour"].get("locations") or [])
    if locations != _HIT_LOCATIONS:
        raise ValueError("armour.json: locations must be the six hit locations")
    for piece in armour:
        for key in ("name", "tier", "locations", "ap", "weight_kg", "availability", "cost_crowns"):
            if key not in piece:
                raise ValueError(f"armour.json: {piece['id']!r} missing {key!r}")
        if not isinstance(piece["locations"], list) or not piece["locations"]:
            raise ValueError(f"armour.json: {piece['id']!r} needs a non-empty locations list")
        for location in piece["locations"]:
            if location not in _HIT_LOCATIONS:
                raise ValueError(f"armour.json: {piece['id']!r} has unknown location {location!r}")
        if not _is_int(piece["ap"]):
            raise ValueError(f"armour.json: {piece['id']!r} needs an integer ap")
        if not isinstance(piece["cost_crowns"], (int, float)) or isinstance(piece["cost_crowns"], bool) or piece["cost_crowns"] < 0:
            raise ValueError(f"armour.json: {piece['id']!r} needs a non-negative cost_crowns")
    gear = _entries(data["gear"], "gear", "gear.json")
    if not isinstance(data["gear"].get("encumbrance"), dict):
        raise ValueError("gear.json: missing encumbrance rules")
    for item in gear:
        for key in ("name", "weight_kg", "slot", "skill_bonuses", "cost_crowns"):
            if key not in item:
                raise ValueError(f"gear.json: {item['id']!r} missing {key!r}")
        if not isinstance(item["skill_bonuses"], dict):
            raise ValueError(f"gear.json: {item['id']!r} skill_bonuses must be an object")


def _validate_investigation(data):
    payload = data["investigation"]
    subtlety = payload.get("subtlety")
    if not isinstance(subtlety, dict):
        raise ValueError("investigation.json: missing subtlety object")
    lo = _require_int(subtlety.get("min"), "investigation.json: subtlety.min must be an integer")
    hi = _require_int(subtlety.get("max"), "investigation.json: subtlety.max must be an integer")
    default = _require_int(subtlety.get("default"), "investigation.json: subtlety.default must be an integer")
    if lo > hi:
        raise ValueError("investigation.json: subtlety.min must be <= subtlety.max")
    if default < lo or default > hi:
        raise ValueError("investigation.json: subtlety.default must sit inside min-max")
    bands = subtlety.get("bands")
    if not isinstance(bands, list) or not bands:
        raise ValueError("investigation.json: subtlety.bands must be a non-empty list")
    covered = set()
    seen_bands = set()
    for band in bands:
        if not isinstance(band, dict):
            raise ValueError("investigation.json: subtlety bands must be objects")
        band_id = band.get("id")
        if not isinstance(band_id, str) or not band_id:
            raise ValueError("investigation.json: subtlety band needs a non-empty id")
        if band_id in seen_bands:
            raise ValueError(f"investigation.json: duplicate subtlety band {band_id!r}")
        seen_bands.add(band_id)
        band_lo, band_hi = band.get("min"), band.get("max")
        if not _is_int(band_lo) or not _is_int(band_hi) or band_lo > band_hi:
            raise ValueError(f"investigation.json: band {band_id!r} has a bad range")
        if not _is_int(band.get("covert_modifier")):
            raise ValueError(f"investigation.json: band {band_id!r} needs an integer covert_modifier")
        for n in range(band_lo, band_hi + 1):
            if n in covered:
                raise ValueError(f"investigation.json: subtlety bands overlap at {n}")
            covered.add(n)
    if covered != set(range(lo, hi + 1)):
        raise ValueError("investigation.json: subtlety bands must cover min-max")
    events = _entries(subtlety, "events", "investigation.json")
    for event in events:
        if not _is_int(event.get("delta")):
            raise ValueError(f"investigation.json: event {event['id']!r} needs an integer delta")
    mods = payload.get("availability_modifiers")
    if not isinstance(mods, dict) or not mods:
        raise ValueError("investigation.json: availability_modifiers must be a non-empty object")
    for rarity, modifier in mods.items():
        if not isinstance(rarity, str) or not rarity or not _is_int(modifier):
            raise ValueError("investigation.json: availability_modifiers must map rarity ids to integers")
    req = payload.get("requisition")
    if not isinstance(req, dict) or not isinstance(req.get("seal_trade"), dict):
        raise ValueError("investigation.json: missing requisition.seal_trade")
    trade = req["seal_trade"]
    if not _is_int(trade.get("subtlety_delta")) or not _is_int(trade.get("influence_bonus")):
        raise ValueError("investigation.json: seal_trade needs integer subtlety_delta and influence_bonus")
    default_availability = req.get("default_availability")
    if default_availability is not None and default_availability not in mods:
        raise ValueError(f"investigation.json: default_availability {default_availability!r} is unknown")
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
    if not isinstance(influence, dict):
        raise ValueError("investigation.json: missing influence object")
    inf_default = _require_int(influence.get("default"), "investigation.json: influence.default must be an integer")
    inf_min = influence.get("min", 0)
    inf_max = influence.get("max", 100)
    if not _is_int(inf_min) or not _is_int(inf_max) or inf_min > inf_max:
        raise ValueError("investigation.json: influence min/max must be integers with min <= max")
    if inf_default < inf_min or inf_default > inf_max:
        raise ValueError("investigation.json: influence.default must sit inside min-max")
    for catalog_name, key in (("armour", "armour"), ("gear", "gear")):
        for entry in data[catalog_name][key]:
            rarity = entry.get("availability")
            if rarity is not None and rarity not in mods:
                raise ValueError(f"{catalog_name}.json: {entry['id']!r} uses unknown availability {rarity!r}")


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


_ISO_FLOORS = {"stone", "timber", "dock", "ash", "chapel", "vault", "earth"}
_ISO_PROP_KINDS = {"lantern", "crate", "desk", "cot", "pew", "pillar", "barrel", "altar", "shelf", "grate", "door"}
_ISO_HOTSPOT_KINDS = {"hotspot", "exit", "npc", "service"}


def _iso_require_str(entry, key, where):
    value = entry.get(key) if isinstance(entry, dict) else None
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f"{where}: missing {key!r}")
    return value


def _iso_require_int(entry, key, where):
    value = entry.get(key) if isinstance(entry, dict) else None
    if not _is_int(value):
        raise ValueError(f"{where}: missing integer {key!r}")
    return value


def _iso_points(room, key, room_id, width, height):
    entries = room.get(key) or []
    if not isinstance(entries, list):
        raise ValueError(f"iso_rooms.json: room {room_id!r} {key} must be a list")
    for entry in entries:
        if not isinstance(entry, dict):
            raise ValueError(f"iso_rooms.json: room {room_id!r} {key} entry must be an object")
        x = _iso_require_int(entry, "x", f"iso_rooms.json room {room_id!r} {key}")
        y = _iso_require_int(entry, "y", f"iso_rooms.json room {room_id!r} {key}")
        if x < 0 or y < 0 or x >= width or y >= height:
            raise ValueError(f"iso_rooms.json: room {room_id!r} {key} ({x},{y}) is out of bounds")
        yield entry


def _case_scenes(data_dir):
    root = pathlib.Path(data_dir) / "cases"
    scenes = {}
    if not root.is_dir():
        return scenes
    for path in root.glob("*.json"):
        payload = load_json(path)
        scenes[payload["id"]] = set((payload.get("scenes") or {}).keys())
    return scenes


def _validate_iso_rooms(data, data_dir="data"):
    payload = data.get("iso_rooms")
    if not isinstance(payload, dict):
        raise ValueError("iso_rooms.json: root must be an object")
    rooms = payload.get("rooms")
    if not isinstance(rooms, list) or not rooms:
        raise ValueError("iso_rooms.json: expected a non-empty 'rooms' list")
    safehouse_id = _iso_require_str(payload, "safehouse_id", "iso_rooms.json")
    room_ids = set()
    for room in rooms:
        if not isinstance(room, dict):
            raise ValueError("iso_rooms.json: room entry must be an object")
        room_id = _iso_require_str(room, "id", "iso_rooms.json room")
        if room_id in room_ids:
            raise ValueError(f"iso_rooms.json: duplicate room id {room_id!r}")
        room_ids.add(room_id)
        _iso_require_str(room, "name", f"iso_rooms.json room {room_id!r}")
        width = _iso_require_int(room, "width", f"iso_rooms.json room {room_id!r}")
        height = _iso_require_int(room, "height", f"iso_rooms.json room {room_id!r}")
        if width < 6 or width > 24 or height < 6 or height > 24:
            raise ValueError(f"iso_rooms.json: room {room_id!r} width/height must be 6-24")
        floor = room.get("floor", "stone")
        if floor not in _ISO_FLOORS:
            raise ValueError(f"iso_rooms.json: room {room_id!r} has unknown floor {floor!r}")
        for prop in _iso_points(room, "props", room_id, width, height):
            kind = prop.get("kind", "crate")
            if kind not in _ISO_PROP_KINDS:
                raise ValueError(f"iso_rooms.json: room {room_id!r} prop has unknown kind {kind!r}")
        for npc in _iso_points(room, "npcs", room_id, width, height):
            _iso_require_str(npc, "name", f"iso_rooms.json room {room_id!r} npc")
        for hotspot in _iso_points(room, "hotspots", room_id, width, height):
            kind = hotspot.get("kind", "hotspot")
            if kind not in _ISO_HOTSPOT_KINDS:
                raise ValueError(f"iso_rooms.json: room {room_id!r} hotspot has unknown kind {kind!r}")
        list(_iso_points(room, "retinue_slots", room_id, width, height))
        tiles = room.get("tiles") or []
        if tiles and not isinstance(tiles, list):
            raise ValueError(f"iso_rooms.json: room {room_id!r} tiles must be a list")
        for tile in tiles:
            x = _iso_require_int(tile, "x", f"iso_rooms.json room {room_id!r} tile")
            y = _iso_require_int(tile, "y", f"iso_rooms.json room {room_id!r} tile")
            if x < 0 or y < 0 or x >= width or y >= height:
                raise ValueError(f"iso_rooms.json: room {room_id!r} tile ({x},{y}) is out of bounds")
    if safehouse_id not in room_ids:
        raise ValueError(f"iso_rooms.json: safehouse_id {safehouse_id!r} is not a room")
    bindings = payload.get("bindings")
    if not isinstance(bindings, list):
        raise ValueError("iso_rooms.json: expected a 'bindings' list")
    seen = set()
    case_scenes = _case_scenes(data_dir)
    for binding in bindings:
        if not isinstance(binding, dict):
            raise ValueError("iso_rooms.json: binding must be an object")
        case_id = _iso_require_str(binding, "case_id", "iso_rooms.json binding")
        scene_id = _iso_require_str(binding, "scene_id", "iso_rooms.json binding")
        room_id = _iso_require_str(binding, "room_id", "iso_rooms.json binding")
        key = f"{case_id}:{scene_id}"
        if key in seen:
            raise ValueError(f"iso_rooms.json: duplicate binding {key!r}")
        seen.add(key)
        if room_id not in room_ids:
            raise ValueError(f"iso_rooms.json: binding {key!r} uses unknown room {room_id!r}")
        if case_scenes:
            if case_id not in case_scenes:
                raise ValueError(f"iso_rooms.json: binding {key!r} uses unknown case {case_id!r}")
            if scene_id not in case_scenes[case_id]:
                raise ValueError(f"iso_rooms.json: binding {key!r} uses unknown scene {scene_id!r}")


def load_all(data_dir="data"):
    d = pathlib.Path(data_dir)
    return validate_data({
        "characteristics": load_json(d / "characteristics.json"),
        "skills": load_json(d / "skills.json"),
        "homeworlds": load_json(d / "homeworlds.json"),
        "careers": load_json(d / "careers.json"),
        "weapons": load_json(d / "weapons.json"),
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
        "iso_rooms": load_json(d / "iso_rooms.json"),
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
