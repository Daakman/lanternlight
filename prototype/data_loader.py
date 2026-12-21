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


def validate_data(data):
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
    return data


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
    })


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
