"""Lantern-Sparks (Fate): spend, burn, and refresh.

Python is the reference implementation. C# Fate.cs must match these APIs
and the fixtures in tests/fate_gear_parity_fixtures.json.
"""
from .data_loader import by_id
from .dice import roll_die


def _fate_payload(data):
    if data and "fate" in data:
        return data["fate"]
    from .data_loader import load_all
    return load_all()["fate"]


def ensure_fate_state(character, data=None):
    """Fill additive Lantern-Spark fields on new or legacy characters."""
    default_max = int(_fate_payload(data).get("starting_fate_max", 2))
    if not hasattr(character, "fate_max") or character.fate_max is None:
        character.fate_max = default_max
    if not hasattr(character, "fate_current") or character.fate_current is None:
        character.fate_current = int(character.fate_max)
    character.fate_max = max(0, int(character.fate_max))
    character.fate_current = max(0, min(int(character.fate_current), character.fate_max))
    return character


def _use(data, use_id):
    payload = _fate_payload(data)
    if use_id == payload.get("burn", {}).get("id"):
        raise ValueError("burn_fate is not a spend use; call burn_fate_to_survive")
    return by_id(payload["uses"], use_id, "fate use")


def spend_fate(rng, character, use_id, data):
    """Spend one Lantern-Spark if fate_current > 0 and apply the use."""
    ensure_fate_state(character, data)
    use = _use(data, use_id)
    cost = int(use.get("cost", _fate_payload(data).get("spend_cost", 1)))
    if character.fate_current < cost:
        return {
            "ok": False,
            "reason": "no_fate",
            "use_id": use_id,
            "fate_current": character.fate_current,
            "fate_max": character.fate_max,
        }
    character.fate_current -= cost
    result = {
        "ok": True,
        "reason": None,
        "use_id": use_id,
        "effect": use["effect"],
        "fate_current": character.fate_current,
        "fate_max": character.fate_max,
        "healed": 0,
        "wounds": character.wounds,
        "bonus_dos": 0,
        "reroll": False,
        "auto_win_initiative": False,
        "cleared_conditions": [],
        "fatigue": getattr(character, "fatigue", 0),
    }
    effect = use["effect"]
    if effect == "heal":
        sides = int(use.get("heal_die_sides", 5))
        rolled = roll_die(rng, sides)
        before = character.wounds
        character.wounds = min(character.max_wounds, character.wounds + rolled)
        result["healed"] = character.wounds - max(before, 0)
        result["heal_roll"] = rolled
        result["wounds"] = character.wounds
    elif effect == "shrug":
        from .conditions import ensure_condition_state, remove_condition
        ensure_condition_state(character)
        cleared = []
        for condition_id in use.get("clears_conditions", []):
            if condition_id in character.conditions:
                remove_condition(character, condition_id)
                cleared.append(condition_id)
        if use.get("clears_fatigue"):
            character.fatigue = 0
            if "unconscious" in character.conditions:
                remove_condition(character, "unconscious")
                if "unconscious" not in cleared:
                    cleared.append("unconscious")
            if "fatigued" in character.conditions:
                remove_condition(character, "fatigued")
                if "fatigued" not in cleared:
                    cleared.append("fatigued")
        result["cleared_conditions"] = cleared
        result["fatigue"] = character.fatigue
    elif effect == "reroll":
        result["reroll"] = True
    elif effect == "bonus_dos":
        result["bonus_dos"] = int(use.get("bonus_dos", 1))
    elif effect == "initiative":
        result["auto_win_initiative"] = True
    else:
        raise ValueError(f"unknown fate effect: {effect!r}")
    return result


def burn_fate_to_survive(character, data=None):
    """Permanently burn one Lantern-Spark to survive a fatal hit."""
    ensure_fate_state(character, data)
    from .conditions import ensure_condition_state, remove_condition
    ensure_condition_state(character)
    burn = (_fate_payload(data) if data is not None else _fate_payload(None)).get("burn", {})
    if character.fate_max <= 0:
        return {
            "ok": False,
            "reason": "no_fate_max",
            "fate_max": character.fate_max,
            "fate_current": character.fate_current,
            "wounds": character.wounds,
            "critical_damage": character.critical_damage,
            "cleared_conditions": [],
            "survived": False,
        }
    character.fate_max -= 1
    character.fate_current = min(character.fate_current, character.fate_max)
    remaining = int(burn.get("wounds_remaining", 1))
    character.wounds = remaining
    if burn.get("clears_fatal_critical", True) and character.critical_damage >= character.max_critical_damage:
        character.critical_damage = max(0, character.max_critical_damage - 1)
    cleared = []
    for condition_id in burn.get("clears_conditions", ["bleeding", "stunned"]):
        if condition_id in character.conditions:
            remove_condition(character, condition_id)
            cleared.append(condition_id)
    return {
        "ok": True,
        "reason": None,
        "fate_max": character.fate_max,
        "fate_current": character.fate_current,
        "wounds": character.wounds,
        "critical_damage": character.critical_damage,
        "cleared_conditions": cleared,
        "survived": True,
        "dead": character.dead,
    }


def refresh_fate(character, data=None):
    """Restore fate_current to fate_max between missions."""
    ensure_fate_state(character, data)
    character.fate_current = character.fate_max
    return {
        "fate_max": character.fate_max,
        "fate_current": character.fate_current,
    }
