"""XP advances, fate points, and corruption/insanity meters."""
from .data_loader import by_id

CORRUPTION_THRESHOLDS = (10, 20, 30, 40, 50, 60, 70, 80, 90, 100)
INSANITY_THRESHOLDS = CORRUPTION_THRESHOLDS


def _next_threshold(data, advance_count: int):
    thresholds = data["careers"]["advance_thresholds_xp"]
    return thresholds[advance_count] if advance_count < len(thresholds) else None


def advance_characteristic(data, character, characteristic_id: str) -> bool:
    count = character.characteristic_advances.get(characteristic_id, 0)
    cost = _next_threshold(data, count)
    if cost is None or character.xp < cost:
        return False
    character.xp -= cost
    character.characteristics[characteristic_id] += 10
    character.characteristic_advances[characteristic_id] = count + 1
    return True


def advance_skill(data, character, skill_id: str) -> bool:
    by_id(data["skills"]["skills"], skill_id, "skill")
    count = character.skill_advances.get(skill_id, 0)
    cost = _next_threshold(data, count)
    if cost is None or character.xp < cost:
        return False
    character.xp -= cost
    character.skills[skill_id] = character.skills.get(skill_id, 0) + 10
    character.skill_advances[skill_id] = count + 1
    return True


def award_xp(character, amount: int) -> None:
    if amount < 0:
        raise ValueError("xp award must be >= 0")
    character.xp += amount


def spend_fate(character) -> bool:
    if character.fate_points <= 0:
        return False
    character.fate_points -= 1
    return True


def _apply_meter(character, attr, amount, thresholds):
    if amount < 0:
        raise ValueError("meter gain must be >= 0")
    old = getattr(character, attr)
    new = min(100, old + amount)
    setattr(character, attr, new)
    return [t for t in thresholds if old < t <= new]


def gain_corruption(character, amount: int):
    """Returns thresholds crossed (each triggers a consequence in Phase 2+)."""
    return _apply_meter(character, "corruption", amount, CORRUPTION_THRESHOLDS)


def gain_insanity(character, amount: int):
    return _apply_meter(character, "insanity", amount, INSANITY_THRESHOLDS)
