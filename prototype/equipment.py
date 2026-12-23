"""Armour loadouts, encumbrance, and consumable gear.

Python is the reference implementation. C# Equipment.cs must match these
APIs and the fixtures in tests/fate_gear_parity_fixtures.json.
"""
from .data_loader import by_id
from .dice import characteristic_bonus

HIT_LOCATIONS = ("head", "right_arm", "left_arm", "body", "right_leg", "left_leg")


def _armour_payload(data):
    if data and "armour" in data:
        return data["armour"]
    from .data_loader import load_all
    return load_all()["armour"]


def _gear_payload(data):
    if data and "gear" in data:
        return data["gear"]
    from .data_loader import load_all
    return load_all()["gear"]


def ensure_equipment_state(character):
    """Fill additive inventory, loadout, and coin fields."""
    if not hasattr(character, "inventory") or character.inventory is None:
        character.inventory = []
    if not hasattr(character, "equipped_armour") or character.equipped_armour is None:
        character.equipped_armour = []
    if not hasattr(character, "equipped_gear") or character.equipped_gear is None:
        character.equipped_gear = []
    if not hasattr(character, "crowns") or character.crowns is None:
        character.crowns = 0
    if not hasattr(character, "consumable_uses") or character.consumable_uses is None:
        character.consumable_uses = {}
    character.inventory = [str(item) for item in character.inventory]
    character.equipped_armour = [str(item) for item in character.equipped_armour]
    character.equipped_gear = [str(item) for item in character.equipped_gear]
    character.crowns = max(0, int(character.crowns or 0))
    character.consumable_uses = {str(k): int(v) for k, v in dict(character.consumable_uses).items()}
    return character


def _armour(data, armour_id):
    return by_id(_armour_payload(data)["armour"], armour_id, "armour")


def _gear(data, gear_id):
    return by_id(_gear_payload(data)["gear"], gear_id, "gear")


def _locations(data):
    return tuple(_armour_payload(data).get("locations") or HIT_LOCATIONS)


def compute_location_armour(character, data):
    """Return per-location AP totals for equipped armour."""
    ensure_equipment_state(character)
    totals = {location: 0 for location in _locations(data)}
    for armour_id in character.equipped_armour:
        piece = _armour(data, armour_id)
        ap = int(piece.get("ap", 0) or 0)
        for location in piece.get("locations", []):
            if location in totals:
                totals[location] += ap
    return totals


def _occupied_locations(character, data, ignore_id=None):
    occupied = {}
    for armour_id in character.equipped_armour:
        if armour_id == ignore_id:
            continue
        piece = _armour(data, armour_id)
        for location in piece.get("locations", []):
            occupied.setdefault(location, []).append(piece)
    return occupied


def equip_armour(character, armour_id, data):
    ensure_equipment_state(character)
    piece = _armour(data, armour_id)
    if armour_id in character.equipped_armour:
        return {
            "ok": False,
            "reason": "already_equipped",
            "armour_id": armour_id,
            "equipped_armour": list(character.equipped_armour),
            "location_armour": compute_location_armour(character, data),
        }
    occupied = _occupied_locations(character, data)
    incoming_stackable = bool(piece.get("stackable"))
    for location in piece.get("locations", []):
        for other in occupied.get(location, []):
            if not (incoming_stackable and other.get("stackable")):
                return {
                    "ok": False,
                    "reason": "location_overlap",
                    "armour_id": armour_id,
                    "location": location,
                    "blocking_id": other["id"],
                    "equipped_armour": list(character.equipped_armour),
                    "location_armour": compute_location_armour(character, data),
                }
    character.equipped_armour.append(armour_id)
    if armour_id not in character.inventory:
        character.inventory.append(armour_id)
    location_armour = _sync_character_armour(character, data)
    return {
        "ok": True,
        "reason": None,
        "armour_id": armour_id,
        "equipped_armour": list(character.equipped_armour),
        "location_armour": location_armour,
    }


def unequip_armour(character, armour_id, data):
    ensure_equipment_state(character)
    if armour_id not in character.equipped_armour:
        return {
            "ok": False,
            "reason": "not_equipped",
            "armour_id": armour_id,
            "equipped_armour": list(character.equipped_armour),
            "location_armour": compute_location_armour(character, data),
        }
    character.equipped_armour.remove(armour_id)
    location_armour = _sync_character_armour(character, data)
    return {
        "ok": True,
        "reason": None,
        "armour_id": armour_id,
        "equipped_armour": list(character.equipped_armour),
        "location_armour": location_armour,
    }


def _sync_character_armour(character, data):
    """Write computed per-location AP onto the character for hit-location combat."""
    totals = compute_location_armour(character, data)
    character.armour_by_location = dict(totals)
    character.armour_rating = int(totals.get("body", 0) or 0)
    return totals


def _item_weight(data, item_id) -> float:
    armour_ids = {piece["id"] for piece in _armour_payload(data)["armour"]}
    if item_id in armour_ids:
        return float(_armour(data, item_id).get("weight_kg", 0) or 0)
    gear_ids = {item["id"] for item in _gear_payload(data)["gear"]}
    if item_id in gear_ids:
        return float(_gear(data, item_id).get("weight_kg", 0) or 0)
    return 0.0


def _carry_limit(character, data) -> float:
    table = _gear_payload(data)["encumbrance"]["carry_kg_by_bonus_sum"]
    bonus_sum = characteristic_bonus(character.characteristics["str"]) + characteristic_bonus(character.characteristics["tgh"])
    key = str(bonus_sum)
    if key in table:
        return float(table[key])
    numeric = sorted(int(k) for k in table)
    if bonus_sum <= numeric[0]:
        return float(table[str(numeric[0])])
    return float(table[str(numeric[-1])])


def compute_encumbrance(character, data):
    ensure_equipment_state(character)
    carried = []
    seen = set()
    for item_id in list(character.inventory) + list(character.equipped_armour) + list(character.equipped_gear):
        if item_id in seen:
            continue
        seen.add(item_id)
        carried.append(item_id)
    total = round(sum(_item_weight(data, item_id) for item_id in carried), 3)
    limit = _carry_limit(character, data)
    over = total > limit
    cfg = _gear_payload(data)["encumbrance"]
    return {
        "total_weight_kg": total,
        "carry_limit_kg": limit,
        "overencumbered": over,
        "agility_penalty": int(cfg.get("overencumbered_agility_penalty", -10)) if over else 0,
        "movement_penalty": int(cfg.get("overencumbered_movement_penalty", 1)) if over else 0,
        "items": carried,
    }


def add_to_inventory(character, item_id, data):
    """Helper used by tests and loadouts: carry an armour or gear id."""
    ensure_equipment_state(character)
    armour_ids = {piece["id"] for piece in _armour_payload(data)["armour"]}
    gear_ids = {item["id"] for item in _gear_payload(data)["gear"]}
    if item_id not in armour_ids and item_id not in gear_ids:
        raise KeyError(f"unknown item: {item_id!r}")
    if item_id not in character.inventory:
        character.inventory.append(item_id)
    if item_id in gear_ids:
        spec = _gear(data, item_id)
        if spec.get("consumable") and item_id not in character.consumable_uses:
            character.consumable_uses[item_id] = int(spec.get("uses") or 1)
        if item_id not in character.equipped_gear and spec.get("slot") != "pack":
            pass
    return list(character.inventory)


def use_consumable_gear(rng, character, gear_id, data):
    """Spend one use of a consumable. rng is accepted for parity with future dice effects."""
    del rng  # reserved for later rolled consumable effects
    ensure_equipment_state(character)
    spec = _gear(data, gear_id)
    if not spec.get("consumable"):
        return {"ok": False, "reason": "not_consumable", "gear_id": gear_id}
    carried = gear_id in character.inventory or gear_id in character.equipped_gear
    if not carried:
        return {"ok": False, "reason": "not_carried", "gear_id": gear_id}
    uses = character.consumable_uses.get(gear_id, int(spec.get("uses") or 0))
    if uses <= 0:
        return {"ok": False, "reason": "no_uses", "gear_id": gear_id, "uses": 0}
    uses -= 1
    character.consumable_uses[gear_id] = uses
    effect = spec.get("effect") or {}
    cleared = []
    healed = 0
    if effect.get("clears_conditions") or effect.get("clears_fatigue") or effect.get("heal_wounds"):
        from .conditions import ensure_condition_state, remove_condition, rest_fatigue
        ensure_condition_state(character)
        for condition_id in effect.get("clears_conditions", []):
            if condition_id in character.conditions:
                remove_condition(character, condition_id)
                cleared.append(condition_id)
        if effect.get("clears_fatigue"):
            rest_fatigue(character, data)
        heal = int(effect.get("heal_wounds", 0) or 0)
        if heal:
            before = max(character.wounds, 0)
            character.wounds = min(character.max_wounds, before + heal)
            healed = character.wounds - before
    if uses <= 0:
        if gear_id in character.inventory:
            character.inventory.remove(gear_id)
        if gear_id in character.equipped_gear:
            character.equipped_gear.remove(gear_id)
        character.consumable_uses.pop(gear_id, None)
    return {
        "ok": True,
        "reason": None,
        "gear_id": gear_id,
        "uses": uses,
        "healed": healed,
        "wounds": character.wounds,
        "cleared_conditions": cleared,
        "fatigue": getattr(character, "fatigue", 0),
        "conditions": dict(getattr(character, "conditions", {}) or {}),
    }
