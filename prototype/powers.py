"""Lanternlight channeling: powers, Focus tests, Hollow Ripples, Perils of the Fall.

Python is the reference implementation. C# Powers.cs must match these APIs
and the fixtures in tests/powers_parity_fixtures.json.
"""
from __future__ import annotations

import math
import re

from .corruption import ensure_affliction_state, gain_corruption
from .data_loader import by_id
from .dice import roll_d100, roll_die, roll_test
from .insanity import gain_insanity, resolve_fear_test
from .progression import ensure_progression_state

_DAMAGE_RE = re.compile(r"^(\d+)d(\d+)([+-]\d+)?$")
MODES = ("fettered", "unfettered", "overdriven")


def ensure_powers_state(character):
    """Fill additive channeling fields on new or legacy characters."""
    if not hasattr(character, "channel_rating") or character.channel_rating is None:
        character.channel_rating = 0
    character.channel_rating = max(0, int(character.channel_rating or 0))
    if not hasattr(character, "known_powers") or character.known_powers is None:
        character.known_powers = []
    if not hasattr(character, "sustained_powers") or character.sustained_powers is None:
        character.sustained_powers = []
    character.known_powers = [str(pid) for pid in character.known_powers]
    character.sustained_powers = [str(pid) for pid in character.sustained_powers]
    return character


def _powers_payload(data):
    if data and "powers" in data:
        return data["powers"]
    from .data_loader import load_all
    return load_all()["powers"]


def _perils_payload(data):
    if data and "perils" in data:
        return data["perils"]
    from .data_loader import load_all
    return load_all()["perils"]


def _power(data, power_id):
    return by_id(_powers_payload(data)["powers"], power_id, "power")


def _mode_cfg(data, mode: str) -> dict:
    modes = _perils_payload(data)["casting_modes"]
    if mode not in modes:
        raise ValueError(f"unknown casting mode: {mode!r}")
    return modes[mode]


def _check(ok, reason="", **extra):
    result = {"ok": ok, "reason": reason}
    result.update(extra)
    return result


def available_channel_rating(character, data) -> int:
    """Channel rating after the sustained-power penalty, floored at 0."""
    ensure_powers_state(character)
    penalty = int(_perils_payload(data).get("sustained_penalty_per_power", 1))
    return max(0, character.channel_rating - penalty * len(character.sustained_powers))


def effective_channel_rating(character, mode, data=None, push_bonus: int = 0) -> int:
    """Effective rating for fettered / unfettered / overdriven.

    Sustained powers first reduce the available rating by 1 each (configurable).
    Fettered: ceil(available / 2), minimum 1 when the character can channel.
    Unfettered: available rating.
    Overdriven: available rating + push_bonus (1-3).
    """
    ensure_powers_state(character)
    if data is None:
        from .data_loader import load_all
        data = load_all()
    cfg = _mode_cfg(data, mode)
    available = available_channel_rating(character, data)
    if character.channel_rating <= 0:
        return 0
    if mode == "fettered":
        if available <= 0:
            return int(cfg.get("min_effective_rating", 1))
        return max(int(cfg.get("min_effective_rating", 1)), math.ceil(available / 2))
    if mode == "unfettered":
        return available
    if mode == "overdriven":
        lo = int(cfg.get("push_bonus_min", 1))
        hi = int(cfg.get("push_bonus_max", 3))
        if push_bonus < lo or push_bonus > hi:
            raise ValueError(f"overdriven push_bonus must be {lo}-{hi}, got {push_bonus}")
        return available + push_bonus
    raise ValueError(f"unknown casting mode: {mode!r}")


def can_learn_power(character, power_id, data) -> dict:
    """Validate Channel Rating, XP, and duplicate ownership for a power."""
    ensure_powers_state(character)
    ensure_progression_state(character, data)
    try:
        power = _power(data, power_id)
    except KeyError:
        return _check(False, f"unknown power: {power_id}")
    if character.channel_rating <= 0:
        return _check(False, "not a channeler", power_id=power["id"], cost=power["xp_cost"])
    if power_id in character.known_powers:
        return _check(False, f"{power_id} is already known", power_id=power["id"], cost=power["xp_cost"])
    if character.channel_rating < power["min_channel_rating"]:
        return _check(
            False,
            f"requires channel rating {power['min_channel_rating']}",
            power_id=power["id"], cost=power["xp_cost"],
        )
    if character.xp_available < power["xp_cost"]:
        return _check(False, "insufficient XP", power_id=power["id"], cost=power["xp_cost"])
    return _check(True, "", power_id=power["id"], cost=power["xp_cost"])


def learn_power(character, power_id, data) -> dict:
    """Spend XP and add the power to known_powers when can_learn_power succeeds."""
    check = can_learn_power(character, power_id, data)
    if not check["ok"]:
        return check
    power = _power(data, power_id)
    character.xp_spent += power["xp_cost"]
    character.xp = character.xp_total - character.xp_spent
    character.known_powers.append(power["id"])
    return _check(
        True, "", power_id=power["id"], cost=power["xp_cost"],
        known_powers=list(character.known_powers),
        xp_spent=character.xp_spent, xp_available=character.xp_available,
    )


def roll_expression(rng, expression: str) -> int:
    match = _DAMAGE_RE.match(str(expression).strip())
    if not match:
        raise ValueError(f"bad dice expression: {expression!r}")
    count, sides, mod = int(match.group(1)), int(match.group(2)), int(match.group(3) or 0)
    return sum(roll_die(rng, sides) for _ in range(count)) + mod


def _lookup_table(entries, roll: int):
    if roll < 1:
        roll = 1
    for entry in entries:
        if entry["min"] <= roll <= entry["max"]:
            return entry
    return entries[-1]


def roll_hollow_ripples(rng, data, bonus: int = 0) -> dict:
    """Roll Hollow Ripples as d100 + bonus and return the matching band."""
    payload = _perils_payload(data)
    roll = roll_d100(rng)
    total = roll + int(bonus or 0)
    entry = _lookup_table(payload["hollow_ripples"], total)
    return {
        "roll": roll,
        "bonus": int(bonus or 0),
        "total": total,
        "id": entry["id"],
        "name": entry["name"],
        "escalate_to_perils": bool(entry.get("escalate_to_perils")),
        "effects": dict(entry.get("effects") or {}),
        "description": entry.get("description", ""),
    }


def roll_perils_of_the_fall(rng, data, bonus: int = 0) -> dict:
    """Roll Perils of the Fall as d100 + bonus and return the matching band."""
    payload = _perils_payload(data)
    roll = roll_d100(rng)
    total = roll + int(bonus or 0)
    entry = _lookup_table(payload["perils_of_the_fall"], total)
    return {
        "roll": roll,
        "bonus": int(bonus or 0),
        "total": total,
        "id": entry["id"],
        "name": entry["name"],
        "effects": dict(entry.get("effects") or {}),
        "description": entry.get("description", ""),
    }


def _is_doubles(roll: int, data) -> bool:
    doubles = _perils_payload(data).get("doubles") or [11, 22, 33, 44, 55, 66, 77, 88, 99, 100]
    return roll in doubles


def _apply_heal(target, amount: int) -> int:
    if target is None or amount <= 0:
        return 0
    before = target.wounds
    target.wounds = min(target.max_wounds, target.wounds + amount)
    return target.wounds - before


def _apply_peril_effects(rng, character, data, peril: dict) -> dict:
    """Apply backlash: damage, stun, fatigue, Hollow-Taint, Fracture, Fear."""
    ensure_affliction_state(character)
    effects = peril.get("effects") or {}
    outcome = {
        "damage": 0,
        "wounds_lost": 0,
        "critical_gained": 0,
        "stun_rounds": int(effects.get("stun_rounds", 0) or 0),
        "fatigue": int(effects.get("fatigue", 0) or 0),
        "corruption_gained": 0,
        "insanity_gained": 0,
        "corruption_result": None,
        "insanity_result": None,
        "fear_result": None,
    }
    damage_expr = effects.get("damage_expr")
    if damage_expr:
        rolled = roll_expression(rng, damage_expr)
        outcome["damage"] = rolled
        taken = character.take_damage(rolled)
        outcome["wounds_lost"] = taken.wounds_lost
        outcome["critical_gained"] = taken.critical_gained
    corruption = int(effects.get("corruption", 0) or 0)
    if corruption:
        before = character.corruption
        outcome["corruption_result"] = gain_corruption(rng, character, corruption, data)
        outcome["corruption_gained"] = character.corruption - before
    insanity = int(effects.get("insanity", 0) or 0)
    if insanity:
        before = character.insanity
        outcome["insanity_result"] = gain_insanity(rng, character, insanity, data)
        outcome["insanity_gained"] = character.insanity - before
    fear_rating = effects.get("fear_rating")
    if fear_rating:
        outcome["fear_result"] = resolve_fear_test(rng, character, int(fear_rating), data)
        if outcome["fear_result"].get("insanity_awarded"):
            outcome["insanity_gained"] += int(outcome["fear_result"]["insanity_awarded"])
    return outcome


def _test_payload(result) -> dict:
    return {
        "roll": result.roll,
        "target": result.target,
        "success": result.success,
        "degrees_of_success": result.degrees_of_success,
        "degrees_of_failure": result.degrees_of_failure,
        "critical_success": result.critical_success,
        "critical_failure": result.critical_failure,
        "dramatic_success": result.dramatic_success,
        "dramatic_failure": result.dramatic_failure,
    }


def focus_power(rng, character, power_id, data, mode: str = "unfettered",
                push_bonus: int = 0, modifier: int = 0, target=None) -> dict:
    """Focus a known power with a Willpower test and resolve Hollow backlash.

    Target number: WP + 5 * effective_rating + power.focus_modifier + modifier.

    RNG order:
      1. Focus Willpower d100
      2. On success: damage dice, then heal dice, then opposed target d100
      3. Hollow Ripples d100 when the mode requires it
      4. Perils of the Fall d100 on escalation
      5. Peril damage dice, then Corruption / Insanity / Fear resolution
    """
    ensure_powers_state(character)
    ensure_affliction_state(character)
    empty = {
        "ok": False, "reason": "", "power_id": power_id, "mode": mode,
        "push_bonus": push_bonus, "effective_rating": 0, "test": None,
        "success": False, "degrees_of_success": 0, "damage": 0, "healing": 0,
        "opposed": None, "doubles": False, "ripple": None, "peril": None,
        "ripple_triggered": False, "peril_triggered": False,
        "corruption_gained": 0, "insanity_gained": 0, "fatigue_gained": 0,
        "stun_rounds": 0, "backlash": None, "sustained": False,
    }
    if character.channel_rating <= 0:
        empty["reason"] = "not a channeler"
        return empty
    try:
        power = _power(data, power_id)
    except KeyError:
        empty["reason"] = f"unknown power: {power_id}"
        return empty
    if power_id not in character.known_powers:
        empty["reason"] = f"{power_id} is not known"
        return empty
    if mode not in MODES:
        empty["reason"] = f"unknown casting mode: {mode}"
        return empty
    try:
        rating = effective_channel_rating(character, mode, data, push_bonus=push_bonus)
    except ValueError as exc:
        empty["reason"] = str(exc)
        return empty
    if rating <= 0:
        empty["reason"] = "effective channel rating is 0"
        empty["effective_rating"] = rating
        return empty

    cfg = _mode_cfg(data, mode)
    perils = _perils_payload(data)
    bonus_per = int(perils.get("focus_bonus_per_rating", 5))
    focus_target = (
        character.characteristics["wp"]
        + bonus_per * rating
        + int(power.get("focus_modifier") or 0)
        + int(modifier or 0)
    )
    test = roll_test(rng, focus_target)
    doubles = _is_doubles(test.roll, data)
    result = dict(empty)
    result.update({
        "ok": True, "reason": "", "effective_rating": rating,
        "test": _test_payload(test), "success": test.success,
        "degrees_of_success": test.degrees_of_success, "doubles": doubles,
        "focus_target": focus_target,
    })

    if test.success:
        if power.get("damage_expr"):
            damage = roll_expression(rng, power["damage_expr"])
            if power.get("damage_scales_with_pr"):
                damage += rating
            result["damage"] = damage
        effects = power.get("effects") or {}
        heal_target = target if target is not None else character
        healing = 0
        if effects.get("heal_expr"):
            healing = roll_expression(rng, effects["heal_expr"])
            if effects.get("heal_scales_with_pr"):
                healing += rating
        elif effects.get("heal_flat"):
            healing = int(effects["heal_flat"])
        if healing:
            result["healing"] = _apply_heal(heal_target, healing)
        opposed_char = power.get("opposed_characteristic")
        if opposed_char and target is not None:
            opposed = roll_test(rng, target.characteristics[opposed_char])
            result["opposed"] = {
                "characteristic": opposed_char,
                "test": _test_payload(opposed),
                "resisted": opposed.success,
            }
        if power.get("sustained") and power_id not in character.sustained_powers:
            character.sustained_powers.append(power_id)
            result["sustained"] = True

    ripple_bonus = 0
    trigger_ripples = False
    if cfg.get("always_triggers_ripples"):
        trigger_ripples = True
        ripple_bonus = int(cfg.get("ripple_bonus_per_push", 0) or 0) * int(push_bonus or 0)
    elif cfg.get("triggers_ripples_on_doubles") and doubles:
        trigger_ripples = True

    if trigger_ripples:
        ripple = roll_hollow_ripples(rng, data, bonus=ripple_bonus)
        result["ripple"] = ripple
        result["ripple_triggered"] = True
        escalate_at = cfg.get("overdriven_perils_at")
        escalate = bool(ripple.get("escalate_to_perils"))
        if escalate_at is not None and ripple["total"] >= int(escalate_at):
            escalate = True
        if escalate:
            peril = roll_perils_of_the_fall(rng, data)
            result["peril"] = peril
            result["peril_triggered"] = True
            backlash = _apply_peril_effects(rng, character, data, peril)
            result["backlash"] = backlash
            result["corruption_gained"] = backlash["corruption_gained"]
            result["insanity_gained"] = backlash["insanity_gained"]
            result["fatigue_gained"] = backlash["fatigue"]
            result["stun_rounds"] = backlash["stun_rounds"]
    return result
