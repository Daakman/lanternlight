"""Mental Fracture (insanity), Trauma, Disorders, Fear, and Shock.

Python is the reference implementation. C# Insanity.cs must match these
APIs and the fixtures in tests/corruption_insanity_parity_fixtures.json.
"""
from .corruption import ensure_affliction_state, lookup_band, talent_effect_bonus
from .dice import roll_d100, roll_test


def _insanity_data(data):
    if data and "insanity" in data:
        return data["insanity"]
    from .data_loader import load_all
    return load_all()["insanity"]


def get_insanity_stage(insanity: int, data) -> dict:
    """Return stage id, label, and threshold info for a Mental Fracture score."""
    if not 0 <= insanity <= 100:
        raise ValueError("insanity must be 0..100")
    payload = _insanity_data(data)
    for stage in payload["stages"]:
        if stage["min"] <= insanity <= stage["max"]:
            return {
                "id": stage["id"],
                "label": stage["label"],
                "min": stage["min"],
                "max": stage["max"],
                "threshold": stage.get("threshold"),
                "trauma_severity": stage.get("trauma_severity"),
                "disorder_severity": stage.get("disorder_severity"),
                "escalate_existing": bool(stage.get("escalate_existing")),
                "willpower_test": bool(stage.get("willpower_test")),
                "mind_shattered": bool(stage.get("mind_shattered")),
                "insanity": insanity,
            }
    raise ValueError(f"no insanity stage for {insanity}")


def _severity_rank(payload, severity: str) -> int:
    order = payload.get("severity_order", ["minor", "severe", "acute"])
    return order.index(severity) if severity in order else 0


def _escalate_severity(payload, severity: str) -> str:
    order = payload.get("severity_order", ["minor", "severe", "acute"])
    idx = _severity_rank(payload, severity)
    return order[min(idx + 1, len(order) - 1)]


def _find_disorder(character, disorder_id):
    for entry in character.disorders:
        if entry.get("id") == disorder_id:
            return entry
    return None


def _assign_or_escalate(character, payload, disorder_id, severity, escalate_existing):
    existing = _find_disorder(character, disorder_id)
    if existing:
        old = existing["severity"]
        existing["severity"] = _escalate_severity(payload, old)
        return {"id": disorder_id, "severity": existing["severity"], "escalated": True, "previous": old}
    if escalate_existing and character.disorders:
        target = character.disorders[0]
        old = target["severity"]
        target["severity"] = _escalate_severity(payload, old)
        return {
            "id": target["id"], "severity": target["severity"],
            "escalated": True, "previous": old, "rolled_id": disorder_id,
        }
    character.disorders.append({"id": disorder_id, "severity": severity})
    return {"id": disorder_id, "severity": severity, "escalated": False, "previous": None}


def _willpower_target(character, test_modifier):
    return character.characteristics["wp"] + test_modifier


def _resolve_trauma(rng, character, data, payload, test_modifier):
    roll = roll_d100(rng)
    entry = lookup_band(payload["trauma"], roll)
    record = {
        "roll": roll,
        "id": entry["id"],
        "name": entry["name"],
        "immediate": dict(entry.get("immediate") or {}),
        "willpower_test": bool(entry.get("willpower_test")),
        "mitigated": False,
        "test": None,
        "insanity_points": int((entry.get("immediate") or {}).get("insanity_points", 0) or 0),
    }
    if entry.get("willpower_test"):
        result = roll_test(rng, _willpower_target(character, test_modifier))
        record["test"] = {"roll": result.roll, "target": result.target, "success": result.success}
        if result.success:
            record["mitigated"] = True
            record["immediate"] = dict(entry.get("mitigated") or {})
            record["insanity_points"] = int((entry.get("mitigated") or {}).get("insanity_points", 0) or 0)
    return record


def _process_thresholds(rng, character, data, payload, old, new, test_modifier):
    crossed = [t for t in payload["thresholds"] if old < t <= new]
    events = []
    extra_insanity = 0
    for threshold in crossed:
        stage = get_insanity_stage(threshold, data)
        trauma = _resolve_trauma(rng, character, data, payload, test_modifier)
        extra_insanity += trauma["insanity_points"]
        disorder_test = roll_test(rng, _willpower_target(character, test_modifier))
        disorder = None
        disorder_roll = None
        if not disorder_test.success:
            disorder_roll = roll_d100(rng)
            rolled = lookup_band(payload["disorders"], disorder_roll)
            disorder = _assign_or_escalate(
                character, payload, rolled["id"],
                stage["disorder_severity"] or "minor",
                bool(stage.get("escalate_existing")),
            )
            disorder["roll"] = disorder_roll
            disorder["rolled_id"] = disorder.get("rolled_id", rolled["id"])
        events.append({
            "threshold": threshold,
            "stage_id": stage["id"],
            "trauma_severity": stage["trauma_severity"],
            "trauma": trauma,
            "disorder_test": {
                "roll": disorder_test.roll,
                "target": disorder_test.target,
                "success": disorder_test.success,
            },
            "disorder": disorder,
        })
    return crossed, events, extra_insanity


def gain_insanity(rng, character, points: int, data, test_modifier: int = 0) -> dict:
    """Add Mental Fracture, resolve newly crossed thresholds, and flag a shattered mind.

    RNG order per crossed threshold (10, 40, 60, 80):
      trauma d100; optional trauma Willpower d100; disorder Willpower d100;
      disorder d100 on failure.
    Trauma may award extra insanity, which is applied afterwards and can
    cross further thresholds.
    """
    if points < 0:
        raise ValueError("insanity gain must be >= 0")
    ensure_affliction_state(character)
    payload = _insanity_data(data)
    old = character.insanity
    new = min(payload.get("max", 100), old + points)
    character.insanity = new
    all_crossed = []
    events = []
    pending = new
    cursor = old
    safety = 0
    while safety < 8:
        safety += 1
        crossed, batch, extra = _process_thresholds(
            rng, character, data, payload, cursor, pending, test_modifier)
        all_crossed.extend(crossed)
        events.extend(batch)
        if extra <= 0:
            break
        cursor = character.insanity
        character.insanity = min(payload.get("max", 100), character.insanity + extra)
        pending = character.insanity
        if pending == cursor:
            break
    if character.insanity >= payload.get("shattered_at", 100):
        character.mind_shattered = True
    return {
        "old": old,
        "new": character.insanity,
        "gained": character.insanity - old,
        "requested": points,
        "thresholds_crossed": all_crossed,
        "events": events,
        "disorders": [dict(entry) for entry in character.disorders],
        "mind_shattered": character.mind_shattered,
        "stage": get_insanity_stage(character.insanity, data),
    }


def reduce_insanity(character, points: int) -> dict:
    """Lower Mental Fracture. Disorders persist. Shattered minds cannot recover."""
    if points < 0:
        raise ValueError("insanity reduction must be >= 0")
    ensure_affliction_state(character)
    old = character.insanity
    if character.mind_shattered:
        return {
            "ok": False, "reason": "mind shattered",
            "old": old, "new": old, "removed": 0,
            "disorders": [dict(entry) for entry in character.disorders],
            "mind_shattered": True,
        }
    character.insanity = max(0, old - points)
    return {
        "ok": True, "reason": "",
        "old": old, "new": character.insanity, "removed": old - character.insanity,
        "disorders": [dict(entry) for entry in character.disorders],
        "mind_shattered": character.mind_shattered,
    }


def _fear_rating(payload, fear_rating: int) -> dict:
    for entry in payload["fear_ratings"]:
        if entry["rating"] == fear_rating:
            return entry
    raise ValueError(f"fear rating must be 1-4, got {fear_rating!r}")


def resolve_fear_test(rng, character, fear_rating: int, data, modifier: int = 0) -> dict:
    """Willpower test versus Fear. Failure rolls Shock as d100 + 10 * DoF.

    Talent bonuses: Fear Ward and Lantern Oath. Case-Hardened reduces
    insanity awarded by Shock. Shock insanity is applied through gain_insanity.
    """
    ensure_affliction_state(character)
    payload = _insanity_data(data)
    rating = _fear_rating(payload, fear_rating)
    talent_bonus = (
        talent_effect_bonus(character, data, "fear_test_bonus")
        + talent_effect_bonus(character, data, "corruption_resist_bonus")
    )
    target = character.characteristics["wp"] + rating["modifier"] + modifier + talent_bonus
    result = roll_test(rng, target)
    outcome = {
        "fear_rating": fear_rating,
        "rating_label": rating["label"],
        "rating_modifier": rating["modifier"],
        "talent_bonus": talent_bonus,
        "modifier": modifier,
        "target": result.target,
        "roll": result.roll,
        "success": result.success,
        "degrees_of_failure": result.degrees_of_failure,
        "shock_roll": None,
        "shock_total": None,
        "shock": None,
        "insanity_awarded": 0,
        "insanity_result": None,
        "jaded_reduction": 0,
    }
    if result.success:
        return outcome
    shock_roll = roll_d100(rng)
    shock_total = shock_roll + 10 * result.degrees_of_failure
    shock = lookup_band(payload["shock"], shock_total)
    awarded = int(shock.get("insanity_points", 0) or 0)
    reduction = talent_effect_bonus(character, data, "shock_insanity_reduction")
    if reduction:
        awarded = max(0, awarded - reduction)
        outcome["jaded_reduction"] = reduction
    outcome["shock_roll"] = shock_roll
    outcome["shock_total"] = shock_total
    outcome["shock"] = {
        "id": shock["id"],
        "name": shock["name"],
        "insanity_points": int(shock.get("insanity_points", 0) or 0),
        "effects": dict(shock.get("effects") or {}),
    }
    outcome["insanity_awarded"] = awarded
    if awarded:
        outcome["insanity_result"] = gain_insanity(rng, character, awarded, data, test_modifier=modifier)
    if shock.get("effects", {}).get("gain_disorder") and not character.mind_shattered:
        disorder_roll = roll_d100(rng)
        rolled = lookup_band(payload["disorders"], disorder_roll)
        assigned = _assign_or_escalate(character, payload, rolled["id"], "severe", False)
        assigned["roll"] = disorder_roll
        outcome["shock_disorder"] = assigned
    return outcome
