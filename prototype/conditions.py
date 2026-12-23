"""Tactical conditions and Fatigue.

Python is the reference implementation. C# Conditions.cs must match these
APIs and the fixtures in tests/fate_gear_parity_fixtures.json.
"""
import re

from .data_loader import by_id
from .dice import characteristic_bonus, roll_die

_DAMAGE_RE = re.compile(r"^(\d+)d(\d+)([+-]\d+)?$")


def _conditions_payload(data):
    if data and "conditions" in data:
        return data["conditions"]
    from .data_loader import load_all
    return load_all()["conditions"]


def ensure_condition_state(character):
    """Fill additive Fatigue and condition fields on new or legacy characters."""
    if not hasattr(character, "fatigue") or character.fatigue is None:
        character.fatigue = 0
    character.fatigue = max(0, int(character.fatigue or 0))
    if not hasattr(character, "conditions") or character.conditions is None:
        character.conditions = {}
    if isinstance(character.conditions, list):
        mapped = {}
        for entry in character.conditions:
            if isinstance(entry, dict) and entry.get("id"):
                mapped[str(entry["id"])] = int(entry.get("rounds", 0) or 0)
            elif isinstance(entry, str):
                mapped[entry] = 0
        character.conditions = mapped
    else:
        character.conditions = {str(cid): int(rounds or 0) for cid, rounds in dict(character.conditions).items()}
    return character


def _condition(data, condition_id):
    return by_id(_conditions_payload(data)["conditions"], condition_id, "condition")


def fatigue_threshold(character, data) -> int:
    ensure_condition_state(character)
    cfg = _conditions_payload(data)["fatigue"]
    bonus = characteristic_bonus(character.characteristics["tgh"])
    return max(int(cfg.get("threshold_minimum", 1)), bonus)


def apply_condition(character, condition_id, data, rounds=None):
    ensure_condition_state(character)
    spec = _condition(data, condition_id)
    if rounds is None:
        rounds = int(spec.get("default_rounds", 0) or 0)
    character.conditions[condition_id] = int(rounds)
    return {
        "id": condition_id,
        "rounds": character.conditions[condition_id],
        "conditions": dict(character.conditions),
    }


def remove_condition(character, condition_id):
    ensure_condition_state(character)
    existed = condition_id in character.conditions
    character.conditions.pop(condition_id, None)
    return {"id": condition_id, "removed": existed, "conditions": dict(character.conditions)}


def _sync_fatigue_conditions(character, data):
    cfg = _conditions_payload(data)["fatigue"]
    fatigued_id = cfg.get("fatigued_condition", "fatigued")
    unconscious_id = cfg.get("unconscious_condition", "unconscious")
    threshold = fatigue_threshold(character, data)
    if character.fatigue > 0:
        if fatigued_id not in character.conditions:
            apply_condition(character, fatigued_id, data)
    elif fatigued_id in character.conditions:
        remove_condition(character, fatigued_id)
    if character.fatigue > threshold:
        if unconscious_id not in character.conditions:
            apply_condition(character, unconscious_id, data)
    elif unconscious_id in character.conditions and character.fatigue <= threshold:
        # Only auto-lift unconsciousness that Fatigue caused; other sources
        # should call remove_condition explicitly. Fatigue is the only
        # automatic source in this engine.
        remove_condition(character, unconscious_id)
    return threshold


def add_fatigue(character, amount, data):
    if amount < 0:
        raise ValueError("fatigue gain must be >= 0")
    ensure_condition_state(character)
    character.fatigue += int(amount)
    threshold = _sync_fatigue_conditions(character, data)
    return {
        "fatigue": character.fatigue,
        "threshold": threshold,
        "unconscious": "unconscious" in character.conditions,
        "conditions": dict(character.conditions),
        "test_modifier": get_condition_test_modifier(character, data),
    }


def rest_fatigue(character, data, amount=None):
    ensure_condition_state(character)
    if amount is None:
        character.fatigue = 0
    else:
        if amount < 0:
            raise ValueError("fatigue rest must be >= 0")
        character.fatigue = max(0, character.fatigue - int(amount))
    threshold = _sync_fatigue_conditions(character, data)
    return {
        "fatigue": character.fatigue,
        "threshold": threshold,
        "unconscious": "unconscious" in character.conditions,
        "conditions": dict(character.conditions),
        "test_modifier": get_condition_test_modifier(character, data),
    }


def get_condition_test_modifier(character, data) -> int:
    ensure_condition_state(character)
    payload = _conditions_payload(data)
    total = 0
    catalog = {entry["id"]: entry for entry in payload["conditions"]}
    for condition_id in character.conditions:
        spec = catalog.get(condition_id)
        if spec:
            total += int(spec.get("test_modifier", 0) or 0)
    if character.fatigue > 0:
        total += int(payload["fatigue"].get("test_modifier", -10))
    return total


def _roll_damage_expression(rng, expression: str) -> int:
    match = _DAMAGE_RE.match(str(expression))
    if not match:
        raise ValueError(f"bad damage expression {expression!r}")
    count, sides, modifier = int(match.group(1)), int(match.group(2)), match.group(3)
    total = sum(roll_die(rng, sides) for _ in range(count))
    if modifier:
        total += int(modifier)
    return total


def tick_conditions(rng, character, data):
    """Apply per-turn bleeding, burning, and duration expiry."""
    ensure_condition_state(character)
    payload = _conditions_payload(data)
    catalog = {entry["id"]: entry for entry in payload["conditions"]}
    events = []
    expired = []
    damage_total = 0
    for condition_id in list(character.conditions):
        spec = catalog.get(condition_id)
        if not spec:
            continue
        tick = spec.get("tick", "none")
        event = {"id": condition_id, "tick": tick, "damage": 0, "damage_roll": None, "rounds": character.conditions[condition_id]}
        if tick == "damage":
            dealt = int(spec.get("damage", 0) or 0)
            if dealt:
                character.take_damage(dealt)
            event["damage"] = dealt
            damage_total += dealt
        elif tick == "damage_die":
            rolled = _roll_damage_expression(rng, spec.get("damage", "1d10"))
            character.take_damage(rolled)
            event["damage"] = rolled
            event["damage_roll"] = rolled
            damage_total += rolled
        elif tick == "decrement":
            remaining = int(character.conditions[condition_id]) - 1
            if remaining <= 0:
                remove_condition(character, condition_id)
                expired.append(condition_id)
                event["rounds"] = 0
                event["expired"] = True
            else:
                character.conditions[condition_id] = remaining
                event["rounds"] = remaining
                event["expired"] = False
        events.append(event)
    return {
        "events": events,
        "expired": expired,
        "damage": damage_total,
        "wounds": character.wounds,
        "critical_damage": character.critical_damage,
        "conditions": dict(character.conditions),
        "dead": character.dead,
    }
