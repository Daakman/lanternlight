"""Hollow-Taint (corruption) stages, Blights, and purification.

Python is the reference implementation. C# Corruption.cs must match these
APIs and the fixtures in tests/corruption_insanity_parity_fixtures.json.
"""
from .dice import roll_d100, roll_test


SEVERITY_BY_THRESHOLD = {30: "minor", 60: "major", 90: "severe"}


def _norm(value: str) -> str:
    return "".join(ch for ch in str(value).lower() if ch.isalnum())


def _corruption_data(data):
    if data and "corruption" in data:
        return data["corruption"]
    from .data_loader import load_all
    return load_all()["corruption"]


def ensure_affliction_state(character):
    """Fill additive Hollow-Taint / Fracture fields on new or legacy characters."""
    if not hasattr(character, "blights") or character.blights is None:
        character.blights = []
    if not hasattr(character, "disorders") or character.disorders is None:
        character.disorders = []
    if not hasattr(character, "lost_to_hollow"):
        character.lost_to_hollow = False
    if not hasattr(character, "mind_shattered"):
        character.mind_shattered = False
    character.corruption = max(0, min(100, int(getattr(character, "corruption", 0) or 0)))
    character.insanity = max(0, min(100, int(getattr(character, "insanity", 0) or 0)))
    character.lost_to_hollow = bool(character.lost_to_hollow) or character.corruption >= 100
    character.mind_shattered = bool(character.mind_shattered) or character.insanity >= 100
    normalised = []
    for entry in character.disorders:
        if isinstance(entry, dict) and entry.get("id"):
            normalised.append({"id": entry["id"], "severity": entry.get("severity", "minor")})
        elif isinstance(entry, str):
            normalised.append({"id": entry, "severity": "minor"})
    character.disorders = normalised
    character.blights = [str(bid) for bid in character.blights]
    return character


def lookup_band(entries, roll: int):
    for entry in entries:
        if entry["min"] <= roll <= entry["max"]:
            return entry
    return entries[-1]


def _owned_talent(character, talent_id, talent_name):
    names = {_norm(t) for t in getattr(character, "talents", [])}
    counts = getattr(character, "talent_counts", {}) or {}
    if counts.get(talent_id, 0) > 0:
        return True
    return _norm(talent_id) in names or _norm(talent_name) in names


def talent_effect_bonus(character, data, effect_key: str) -> int:
    """Sum a numeric talent effect if the character owns the talent."""
    catalog = []
    if data and "talents" in data:
        catalog = data["talents"]["talents"]
    total = 0
    for talent in catalog:
        if _owned_talent(character, talent["id"], talent["name"]):
            value = (talent.get("effects") or {}).get(effect_key, 0)
            if isinstance(value, int):
                total += value
    return total


def get_corruption_stage(corruption: int, data) -> dict:
    """Return stage id, label, and threshold info for a Hollow-Taint score."""
    if not 0 <= corruption <= 100:
        raise ValueError("corruption must be 0..100")
    payload = _corruption_data(data)
    for stage in payload["stages"]:
        if stage["min"] <= corruption <= stage["max"]:
            return {
                "id": stage["id"],
                "label": stage["label"],
                "min": stage["min"],
                "max": stage["max"],
                "threshold": stage.get("threshold"),
                "blight_severity": stage.get("blight_severity"),
                "willpower_test": bool(stage.get("willpower_test")),
                "lost_to_hollow": bool(stage.get("lost_to_hollow")),
                "corruption": corruption,
            }
    raise ValueError(f"no corruption stage for {corruption}")


def _willpower_target(character, data, test_modifier, faith_bonus=True):
    target = character.characteristics["wp"] + test_modifier
    if faith_bonus:
        target += talent_effect_bonus(character, data, "corruption_resist_bonus")
    return target


def _roll_unowned_blight(rng, character, payload):
    owned = set(character.blights)
    last = None
    attempts = payload.get("max_blight_rerolls", 12)
    for _ in range(attempts):
        roll = roll_d100(rng)
        entry = lookup_band(payload["blights"], roll)
        last = (roll, entry)
        if entry["id"] not in owned:
            return roll, entry, False
    unused = [b for b in payload["blights"] if b["id"] not in owned]
    if unused:
        return last[0], unused[0], True
    return last[0], last[1], True


def gain_corruption(rng, character, points: int, data, test_modifier: int = 0) -> dict:
    """Add Hollow-Taint, resolve newly crossed thresholds, and flag a lost soul.

    RNG order per crossed threshold (30, then 60, then 90): Willpower d100,
    then a Blight d100 on failure (re-rolled while the Blight is already owned).
    """
    if points < 0:
        raise ValueError("corruption gain must be >= 0")
    ensure_affliction_state(character)
    payload = _corruption_data(data)
    old = character.corruption
    new = min(payload.get("max", 100), old + points)
    character.corruption = new
    crossed = [t for t in payload["thresholds"] if old < t <= new]
    tests = []
    gained = []
    for threshold in crossed:
        stage = get_corruption_stage(threshold, data)
        target = _willpower_target(character, data, test_modifier)
        result = roll_test(rng, target)
        record = {
            "threshold": threshold,
            "stage_id": stage["id"],
            "blight_severity": stage["blight_severity"] or SEVERITY_BY_THRESHOLD[threshold],
            "target": result.target,
            "roll": result.roll,
            "success": result.success,
            "blight_id": None,
            "blight_roll": None,
            "duplicate_resolved": False,
        }
        if not result.success:
            blight_roll, entry, duplicate = _roll_unowned_blight(rng, character, payload)
            record["blight_roll"] = blight_roll
            record["blight_id"] = entry["id"]
            record["duplicate_resolved"] = duplicate
            if entry["id"] not in character.blights:
                character.blights.append(entry["id"])
                gained.append(entry["id"])
        tests.append(record)
    if new >= payload.get("lost_at", 100):
        character.lost_to_hollow = True
    return {
        "old": old,
        "new": new,
        "gained": new - old,
        "thresholds_crossed": crossed,
        "tests": tests,
        "blights_gained": gained,
        "blights": list(character.blights),
        "lost_to_hollow": character.lost_to_hollow,
        "stage": get_corruption_stage(new, data),
    }


def reduce_corruption(character, points: int) -> dict:
    """Lower Hollow-Taint. Blights persist. Lost souls cannot recover."""
    if points < 0:
        raise ValueError("corruption reduction must be >= 0")
    ensure_affliction_state(character)
    old = character.corruption
    if character.lost_to_hollow:
        return {
            "ok": False, "reason": "lost to the Hollow",
            "old": old, "new": old, "removed": 0,
            "blights": list(character.blights), "lost_to_hollow": True,
        }
    character.corruption = max(0, old - points)
    return {
        "ok": True, "reason": "",
        "old": old, "new": character.corruption, "removed": old - character.corruption,
        "blights": list(character.blights), "lost_to_hollow": character.lost_to_hollow,
    }


def purify_corruption(rng, character, data, method: str = "lanternate_rite",
                      points: int = 1, test_modifier: int = 0) -> dict:
    """Reduce Hollow-Taint. Blights persist unless cleanse_blight names one."""
    ensure_affliction_state(character)
    payload = _corruption_data(data)
    rules = payload["purification"]
    if character.lost_to_hollow and rules.get("cannot_restore_lost", True):
        return {
            "ok": False, "reason": "lost to the Hollow", "method": method,
            "old": character.corruption, "new": character.corruption,
            "removed": 0, "blights": list(character.blights),
        }
    old = character.corruption
    test = None
    removed = 0
    xp_spent = 0
    if method == "lanternate_rite":
        cfg = rules["lanternate_rite"]
        target = _willpower_target(character, data, test_modifier)
        result = roll_test(rng, target)
        test = {"roll": result.roll, "target": result.target, "success": result.success}
        removed = cfg["corruption_removed_on_success"] if result.success else cfg["corruption_removed_on_failure"]
    elif method == "penance_xp":
        cfg = rules["penance_xp"]
        want = max(0, min(points, cfg["max_points_per_rite"], old))
        from .progression import ensure_progression_state
        ensure_progression_state(character, data)
        cost = want * cfg["xp_cost_per_point"]
        if character.xp_available < cost:
            return {
                "ok": False, "reason": "insufficient XP", "method": method,
                "old": old, "new": old, "removed": 0, "xp_spent": 0,
                "blights": list(character.blights),
            }
        character.xp_spent += cost
        character.xp = character.xp_total - character.xp_spent
        xp_spent = cost
        removed = want
    else:
        raise ValueError(f"unknown purification method: {method!r}")
    character.corruption = max(0, old - removed)
    return {
        "ok": True, "reason": "", "method": method,
        "old": old, "new": character.corruption, "removed": old - character.corruption,
        "test": test, "xp_spent": xp_spent, "blights": list(character.blights),
        "stage": get_corruption_stage(character.corruption, data),
    }


def cleanse_blight(rng, character, blight_id: str, data, test_modifier: int = 0) -> dict:
    """Spend XP and pass a Willpower test to lift one named Blight."""
    ensure_affliction_state(character)
    payload = _corruption_data(data)
    cfg = payload["purification"]["cleanse_blight"]
    if blight_id not in character.blights:
        return {"ok": False, "reason": f"blight not present: {blight_id}", "blights": list(character.blights)}
    from .progression import ensure_progression_state
    ensure_progression_state(character, data)
    if character.xp_available < cfg["xp_cost"]:
        return {"ok": False, "reason": "insufficient XP", "blights": list(character.blights)}
    character.xp_spent += cfg["xp_cost"]
    character.xp = character.xp_total - character.xp_spent
    target = _willpower_target(character, data, test_modifier)
    result = roll_test(rng, target)
    removed = False
    if result.success:
        character.blights = [bid for bid in character.blights if bid != blight_id]
        removed = True
    return {
        "ok": removed, "reason": "" if removed else "willpower test failed",
        "roll": result.roll, "target": result.target, "success": result.success,
        "xp_spent": cfg["xp_cost"], "blight_id": blight_id, "blights": list(character.blights),
    }
