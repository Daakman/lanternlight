"""Tactical turn-order, action economy, and encounter loop.

Python is the reference implementation. C# TacticalLoop.cs must match these
APIs and the fixtures in tests/tactical_loop_parity_fixtures.json.

This module loads data/turn_order.json on its own so it does not depend on
data_loader.py. Positioning uses prototype.tactical_grid. Bestiary intent
uses prototype.bestiary when a combatant names a template.
"""
from __future__ import annotations

import json
import pathlib
import re
from dataclasses import dataclass, field

from prototype.bestiary import (
    choose_tactical_intent,
    get_adversary,
    load_bestiary,
    spawn_adversary,
)
from prototype.dice import resolve_test
from prototype.rng import fnv1a32 as _fnv1a32
from prototype.rng import lcg_next as _lcg_next
from prototype.rng import range_inclusive
from prototype.tactical_grid import (
    GridUnit,
    TacticalBoard,
    TacticalGridError,
    chebyshev_distance,
    disengage_triggers_opportunity_attack,
    evaluate_melee_engagement,
    evaluate_ranged_shot,
    load_tactical_maps,
    move_unit,
    reachable_tiles,
    terrain_at,
)

_DAMAGE_RE = re.compile(r"^(\d+)d(\d+)([+-]\d+)?$")

REQUIRED_ACTIONS = (
    "half_move", "full_move", "aim_half", "aim_full", "standard_attack",
    "semi_burst", "full_burst", "charge",
    "defensive_stance", "reload", "clear_jam", "use_power", "disengage", "delay", "end_turn",
)
REQUIRED_REACTIONS = ("dodge", "parry", "opportunity_attack")
REQUIRED_AI_ROLES = ("skirmisher", "bruiser", "marksman", "acolyte_caster")
REQUIRED_STATUSES = ("active", "victory", "defeat", "retreated")
REQUIRED_CONDITIONS = ("burning", "bleeding", "stunned", "pinned")
HIT_LOCATIONS = ("head", "right_arm", "left_arm", "body", "right_leg", "left_leg")
DAMAGE_TYPES = ("impact", "rending", "energy", "explosive")
DEFAULT_DAMAGE_TYPE = "impact"
_DEFAULT_HIT_LOCATIONS = (
    {"min": 1, "max": 6, "location": "head"},
    {"min": 7, "max": 18, "location": "right_arm"},
    {"min": 19, "max": 30, "location": "left_arm"},
    {"min": 31, "max": 64, "location": "body"},
    {"min": 65, "max": 82, "location": "right_leg"},
    {"min": 83, "max": 100, "location": "left_leg"},
)
_COMBAT_RULES = None
_CRITICALS = None
_CONDITIONS_RULES = None


class TacticalLoopError(ValueError):
    """Structured turn-order or encounter-loop failure."""

    def __init__(self, code: str, message: str):
        super().__init__(message)
        self.code = code
        self.message = message


def default_data_dir() -> pathlib.Path:
    return pathlib.Path(__file__).resolve().parents[1] / "data"


def _require(condition, code, message):
    if not condition:
        raise TacticalLoopError(code, message)


def _as_int(value, code, message):
    if isinstance(value, bool) or not isinstance(value, int):
        raise TacticalLoopError(code, message)
    return value


def _as_uint32(value, code, message):
    number = _as_int(value, code, message)
    _require(0 <= number <= 0xFFFFFFFF, code, message)
    return number


def _as_bool(value, code, message):
    if not isinstance(value, bool):
        raise TacticalLoopError(code, message)
    return value


def characteristic_bonus(value: int) -> int:
    _require(isinstance(value, int) and not isinstance(value, bool) and value >= 1,
             "invalid_characteristic", "characteristic must be an integer >= 1")
    return (value - 1) // 10


def validate_turn_order(payload: dict) -> dict:
    """Raise TacticalLoopError on the first schema problem."""
    _require(isinstance(payload, dict), "invalid_payload", "turn_order.json must be an object")
    _require(payload.get("schema_version") == 1, "invalid_schema", "schema_version must be 1")

    lcg = payload.get("lcg")
    _require(isinstance(lcg, dict), "invalid_lcg", "lcg constants are required")
    for key in ("multiplier", "increment", "modulus_mask", "fnv_offset", "fnv_prime"):
        _as_int(lcg.get(key), "invalid_lcg", f"lcg.{key} must be an integer")
    _require(lcg["multiplier"] == 1664525, "invalid_lcg", "lcg.multiplier must match the shared 32-bit LCG")
    _require(lcg["increment"] == 1013904223, "invalid_lcg", "lcg.increment must match the shared 32-bit LCG")
    _require(lcg["modulus_mask"] == 4294967295, "invalid_lcg", "lcg.modulus_mask must be 2^32-1")

    factions = payload.get("player_factions")
    _require(isinstance(factions, list) and factions, "invalid_factions", "player_factions must be a non-empty list")
    for faction in factions:
        _require(isinstance(faction, str) and faction, "invalid_factions", "player faction ids must be strings")

    _require(payload.get("statuses") == list(REQUIRED_STATUSES), "invalid_statuses",
             "statuses must be active, victory, defeat, retreated")

    initiative = payload.get("initiative")
    _require(isinstance(initiative, dict), "invalid_initiative", "initiative rules are required")
    _require(initiative.get("die_sides") == 10, "invalid_initiative", "initiative die_sides must be 10")
    _require(initiative.get("use_agility_bonus") is True, "invalid_initiative", "use_agility_bonus must be true")
    _as_int(initiative.get("surprise_modifier"), "invalid_initiative", "surprise_modifier must be an integer")
    talents = initiative.get("talent_modifiers")
    _require(isinstance(talents, dict), "invalid_initiative", "talent_modifiers must be an object")
    for talent_id, bonus in talents.items():
        _require(isinstance(talent_id, str) and talent_id, "invalid_initiative", "talent ids must be strings")
        _as_int(bonus, "invalid_initiative", f"talent {talent_id} modifier must be an integer")
    _require(initiative.get("tie_break") == ["initiative", "agility", "player_faction_first", "unit_id"],
             "invalid_initiative", "tie_break order is locked")

    economy = payload.get("action_economy")
    _require(isinstance(economy, dict), "invalid_economy", "action_economy is required")
    _require(economy.get("half_actions_per_turn") == 2, "invalid_economy", "half_actions_per_turn must be 2")
    _require(economy.get("full_action_half_cost") == 2, "invalid_economy", "full_action_half_cost must be 2")
    _require(economy.get("reactions_per_round") == 1, "invalid_economy", "reactions_per_round must be 1")

    movement = payload.get("movement")
    _require(isinstance(movement, dict), "invalid_movement", "movement rules are required")
    _as_int(movement.get("minimum_points"), "invalid_movement", "minimum_points must be an integer")
    _require(movement["minimum_points"] >= 1, "invalid_movement", "minimum_points must be >= 1")
    _require(movement.get("half_move_uses_agility_bonus") is True, "invalid_movement",
             "half_move_uses_agility_bonus must be true")
    _require(movement.get("full_move_multiplier") == 2, "invalid_movement", "full_move_multiplier must be 2")
    _require(movement.get("charge_multiplier") == 2, "invalid_movement", "charge_multiplier must be 2")
    _require(movement.get("disengage_uses_half_move") is True, "invalid_movement",
             "disengage_uses_half_move must be true")

    actions = payload.get("actions")
    _require(isinstance(actions, dict), "invalid_actions", "actions catalog is required")
    for action_id in REQUIRED_ACTIONS:
        entry = actions.get(action_id)
        _require(isinstance(entry, dict), "invalid_actions", f"missing action {action_id}")
        _require(entry.get("id") == action_id, "invalid_actions", f"action {action_id} id mismatch")
        _require(entry.get("cost") in ("half", "full", "free"), "invalid_actions", f"{action_id} cost is invalid")
        half_cost = _as_int(entry.get("half_actions"), "invalid_actions", f"{action_id} half_actions must be an integer")
        expected = {"half": 1, "full": 2, "free": 0}[entry["cost"]]
        _require(half_cost == expected, "invalid_actions", f"{action_id} half_actions must match its cost")

    reactions = payload.get("reactions")
    _require(isinstance(reactions, dict), "invalid_reactions", "reactions catalog is required")
    for reaction_id in REQUIRED_REACTIONS:
        entry = reactions.get(reaction_id)
        _require(isinstance(entry, dict), "invalid_reactions", f"missing reaction {reaction_id}")
        _require(entry.get("id") == reaction_id, "invalid_reactions", f"reaction {reaction_id} id mismatch")
        _require(isinstance(entry.get("characteristic"), str), "invalid_reactions",
                 f"{reaction_id} characteristic is required")
        _as_int(entry.get("modifier"), "invalid_reactions", f"{reaction_id} modifier must be an integer")

    combat = payload.get("combat")
    _require(isinstance(combat, dict), "invalid_combat", "combat rules are required")
    _require(combat.get("melee_range") == 1, "invalid_combat", "melee_range must be 1")
    _as_bool(combat.get("cover_adds_armour"), "invalid_combat", "cover_adds_armour must be a boolean")
    _as_int(combat.get("minimum_damage"), "invalid_combat", "minimum_damage must be an integer")
    _as_bool(combat.get("ai_auto_react"), "invalid_combat", "ai_auto_react must be a boolean")

    conditions = payload.get("conditions")
    _require(isinstance(conditions, dict), "invalid_conditions", "conditions catalog is required")
    for condition_id in REQUIRED_CONDITIONS:
        entry = conditions.get(condition_id)
        _require(isinstance(entry, dict), "invalid_conditions", f"missing condition {condition_id}")
        _require(entry.get("id") == condition_id, "invalid_conditions", f"condition {condition_id} id mismatch")
        _require(entry.get("tick") in ("none", "damage", "damage_die", "decrement"),
                 "invalid_conditions", f"{condition_id} tick is invalid")
        _as_bool(entry.get("can_act"), "invalid_conditions", f"{condition_id} can_act must be a boolean")
        _as_bool(entry.get("can_move"), "invalid_conditions", f"{condition_id} can_move must be a boolean")
        _as_bool(entry.get("skip_turn"), "invalid_conditions", f"{condition_id} skip_turn must be a boolean")

    hazards = payload.get("hazards")
    _require(isinstance(hazards, dict), "invalid_hazards", "hazard rules are required")
    _as_bool(hazards.get("apply_on_turn_start"), "invalid_hazards", "apply_on_turn_start must be a boolean")
    _as_bool(hazards.get("apply_condition"), "invalid_hazards", "apply_condition must be a boolean")
    _as_bool(hazards.get("soak_with_toughness"), "invalid_hazards", "soak_with_toughness must be a boolean")

    ai = payload.get("ai")
    _require(isinstance(ai, dict), "invalid_ai", "ai rules are required")
    _require(ai.get("roles") == list(REQUIRED_AI_ROLES), "invalid_ai",
             "ai.roles must be skirmisher, bruiser, marksman, acolyte_caster")
    role_map = ai.get("bestiary_role_map")
    _require(isinstance(role_map, dict) and role_map, "invalid_ai", "bestiary_role_map is required")
    for source, mapped in role_map.items():
        _require(mapped in REQUIRED_AI_ROLES, "invalid_ai", f"bestiary role {source} maps to unknown {mapped}")
    bands = ai.get("distance_bands")
    _require(isinstance(bands, dict), "invalid_ai", "distance_bands required")
    for band_id in ("engaged", "short", "medium", "long"):
        band = bands.get(band_id)
        _require(isinstance(band, dict), "invalid_ai", f"missing distance band {band_id}")
        lo = _as_int(band.get("min"), "invalid_ai", f"{band_id} min must be an integer")
        hi = _as_int(band.get("max"), "invalid_ai", f"{band_id} max must be an integer")
        _require(1 <= lo <= hi, "invalid_ai", f"{band_id} has an invalid span")
    intents = ai.get("intents")
    _require(isinstance(intents, dict), "invalid_ai", "ai.intents required")
    for role in REQUIRED_AI_ROLES:
        table = intents.get(role)
        _require(isinstance(table, dict), "invalid_ai", f"missing intent table for {role}")
        for band_id in ("engaged", "short", "medium", "long"):
            _require(isinstance(table.get(band_id), str) and table[band_id],
                     "invalid_ai", f"{role}.{band_id} intent is required")
    _require(isinstance(ai.get("fallback_intent"), str) and ai["fallback_intent"],
             "invalid_ai", "fallback_intent is required")
    _as_int(ai.get("low_health_percent"), "invalid_ai", "low_health_percent must be an integer")
    return payload


def load_turn_order(path: str | pathlib.Path | None = None) -> dict:
    target = pathlib.Path(path) if path else default_data_dir() / "turn_order.json"
    with open(target, encoding="utf-8") as handle:
        payload = json.load(handle)
    return validate_turn_order(payload)


def _catalog(catalog: dict | None) -> dict:
    return catalog if catalog is not None else load_turn_order()


def _combat_rules() -> dict:
    global _COMBAT_RULES
    if _COMBAT_RULES is None:
        path = default_data_dir() / "combat.json"
        with open(path, encoding="utf-8") as handle:
            _COMBAT_RULES = json.load(handle)
    return _COMBAT_RULES


def _criticals_catalog() -> dict:
    global _CRITICALS
    if _CRITICALS is None:
        path = default_data_dir() / "criticals.json"
        with open(path, encoding="utf-8") as handle:
            _CRITICALS = json.load(handle)
    return _CRITICALS


def _conditions_rules() -> dict:
    global _CONDITIONS_RULES
    if _CONDITIONS_RULES is None:
        path = default_data_dir() / "conditions.json"
        with open(path, encoding="utf-8") as handle:
            _CONDITIONS_RULES = json.load(handle)
    return _CONDITIONS_RULES


def max_critical_damage() -> int:
    try:
        section = _combat_rules().get("critical_damage")
        if isinstance(section, dict) and isinstance(section.get("max"), int) and not isinstance(section.get("max"), bool):
            return max(1, int(section["max"]))
    except OSError:
        pass
    return 10


def clamp_critical_severity(severity: int) -> int:
    return min(max_critical_damage(), max(1, int(severity)))


def lookup_critical_injury(damage_type: str, location: str, severity: int):
    """Table entry for (damage_type, location, severity clamped to 1..max)."""
    damage_type = str(damage_type or DEFAULT_DAMAGE_TYPE)
    if damage_type not in DAMAGE_TYPES:
        damage_type = DEFAULT_DAMAGE_TYPE
    location = str(location or "body")
    severity = clamp_critical_severity(severity)
    try:
        entries = _criticals_catalog().get("critical_injuries")
    except OSError:
        return None
    if not isinstance(entries, list):
        return None
    for entry in entries:
        if not isinstance(entry, dict):
            continue
        if (entry.get("damage_type") == damage_type and entry.get("location") == location
                and entry.get("severity") == severity):
            effects = dict(entry.get("effects") or {})
            fatal = bool(entry.get("instant_death", False))
            return {
                "severity": severity,
                "location": location,
                "damage_type": damage_type,
                "description": str(entry.get("description") or ""),
                "effects": effects,
                "instant_death": fatal,
                "fatal": fatal,
            }
    return None


def reverse_d100_digits(roll: int) -> int:
    """Reverse the two digits of a d100 attack roll. 01 → 10, 100 → 00 → 100."""
    _require(isinstance(roll, int) and not isinstance(roll, bool) and 1 <= roll <= 100,
             "invalid_roll", "roll must be 1..100")
    two_digits = "00" if roll == 100 else f"{roll:02d}"
    reversed_digits = two_digits[::-1]
    return 100 if reversed_digits == "00" else int(reversed_digits)


def hit_location(roll: int) -> str:
    """Hit location for a d100 attack roll, from data/combat.json bands."""
    value = reverse_d100_digits(roll)
    bands = _DEFAULT_HIT_LOCATIONS
    try:
        section = _combat_rules().get("hit_locations")
        if isinstance(section, list) and section:
            bands = section
    except OSError:
        bands = _DEFAULT_HIT_LOCATIONS
    for band in bands:
        lo = int(band.get("min", 1))
        hi = int(band.get("max", 100))
        if lo <= value <= hi:
            return str(band.get("location") or "body")
    return "body"


def uniform_location_armour(rating: int) -> dict:
    return {location: int(rating) for location in HIT_LOCATIONS}


_DEFAULT_FIRING_MODES = {
    "single": {"modifier": 0, "dos_per_extra_hit": 0, "jam_threshold": 96},
    "semi": {"modifier": 10, "dos_per_extra_hit": 2, "jam_threshold": 94},
    "full": {"modifier": 20, "dos_per_extra_hit": 1, "jam_threshold": 94},
}
_DEFAULT_BURST_PROGRESSION = {
    "head": ["head", "body", "arm", "body", "leg", "body"],
    "right_arm": ["arm", "body", "head", "body", "arm", "leg"],
    "left_arm": ["arm", "body", "head", "body", "arm", "leg"],
    "body": ["body", "arm", "body", "leg", "head", "body"],
    "right_leg": ["leg", "body", "arm", "body", "head", "leg"],
    "left_leg": ["leg", "body", "arm", "body", "head", "leg"],
}


def firing_mode_config(mode: str) -> dict:
    key = str(mode or "single").lower()
    merged = dict(_DEFAULT_FIRING_MODES.get(key) or _DEFAULT_FIRING_MODES["single"])
    try:
        section = _combat_rules().get("firing_modes")
        if isinstance(section, dict) and isinstance(section.get(key), dict):
            merged.update({name: int(value) for name, value in section[key].items() if isinstance(value, int) and not isinstance(value, bool)})
    except OSError:
        pass
    return merged


def _resolve_burst_token(token: str, starting_location: str) -> str:
    if token == "arm":
        return starting_location if starting_location in ("right_arm", "left_arm") else "right_arm"
    if token == "leg":
        return starting_location if starting_location in ("right_leg", "left_leg") else "right_leg"
    return token


def burst_hit_locations(starting_location: str, hit_count: int) -> list:
    """Ordered locations for hits 1..hit_count of a burst."""
    if hit_count <= 0:
        return []
    progression = None
    try:
        section = _combat_rules().get("burst_location_progression")
        if isinstance(section, dict) and isinstance(section.get(starting_location), list):
            progression = section[starting_location]
    except OSError:
        progression = None
    if not progression:
        progression = _DEFAULT_BURST_PROGRESSION.get(starting_location, [starting_location])
    resolved = [_resolve_burst_token(str(token), starting_location) for token in progression]
    if hit_count <= len(resolved):
        return resolved[:hit_count]
    return resolved + [resolved[-1]] * (hit_count - len(resolved))


def jam_threshold_for(combatant: "Combatant", mode: str) -> int:
    cfg = firing_mode_config(mode)
    threshold = int(cfg.get("jam_threshold", 96))
    traits = [str(item).lower() for item in (combatant.weapon_traits or [])]
    try:
        qualities = _combat_rules().get("weapon_qualities")
    except OSError:
        qualities = None
    if not isinstance(qualities, dict):
        qualities = {
            "reliable": {"jam_threshold": 100},
            "unreliable": {"jam_threshold_modifier": -5},
        }
    if "reliable" in traits and isinstance(qualities.get("reliable"), dict):
        reliable = qualities["reliable"]
        if "jam_threshold" in reliable:
            threshold = int(reliable["jam_threshold"])
        if "jam_threshold_modifier" in reliable:
            threshold += int(reliable["jam_threshold_modifier"])
    if "unreliable" in traits and isinstance(qualities.get("unreliable"), dict):
        unreliable = qualities["unreliable"]
        if "jam_threshold" in unreliable:
            threshold = int(unreliable["jam_threshold"])
        if "jam_threshold_modifier" in unreliable:
            threshold += int(unreliable["jam_threshold_modifier"])
    return threshold


def fnv1a_32(text: str, catalog: dict | None = None) -> int:
    _catalog(catalog)
    return _fnv1a32(text)


def lcg_next(state: int, catalog: dict | None = None) -> int:
    _catalog(catalog)
    return _lcg_next(state)


class LcgRng:
    """Deterministic RNG matching C# TacticalLoop LCG. randint is inclusive."""

    def __init__(self, state: int, catalog: dict | None = None):
        self.catalog = _catalog(catalog)
        self.state = int(state) & self.catalog["lcg"]["modulus_mask"]

    def randint(self, min_inclusive: int, max_inclusive: int) -> int:
        _require(max_inclusive >= min_inclusive, "invalid_rng", "randint bounds are inverted")
        self.state = lcg_next(self.state, self.catalog)
        return range_inclusive(self.state, min_inclusive, max_inclusive)

    def d100(self) -> int:
        return self.randint(0, 9) * 10 + self.randint(1, 10)

    def die(self, sides: int) -> int:
        _require(sides >= 2, "invalid_rng", "die must have at least 2 sides")
        return self.randint(1, sides)


def _mix_seed(seed: int, map_id: str, catalog: dict) -> int:
    mask = catalog["lcg"]["modulus_mask"]
    return ((int(seed) & mask) ^ fnv1a_32(map_id, catalog)) & mask


def _parse_damage(expression: str) -> tuple[int, int, int]:
    match = _DAMAGE_RE.match(str(expression))
    _require(match is not None, "invalid_damage", f"bad damage expression {expression!r}")
    count = int(match.group(1))
    sides = int(match.group(2))
    bonus = int(match.group(3) or 0)
    return count, sides, bonus


def _roll_expression(rng: LcgRng, expression: str) -> int:
    count, sides, bonus = _parse_damage(expression)
    total = bonus
    for _ in range(count):
        total += rng.die(sides)
    return total


def is_player_faction(faction: str, catalog: dict | None = None) -> bool:
    return faction in _catalog(catalog)["player_factions"]


@dataclass
class Combatant:
    id: str
    faction: str
    agility: int
    ws: int
    bs: int
    tgh: int
    wounds: int
    wounds_max: int
    armour: int
    weapon_damage_sides: int
    weapon_bonus: int
    weapon_pen: int
    weapon_range: int
    half_actions_left: int = 2
    reaction_available: bool = True
    aim_bonus: int = 0
    defensive_stance: bool = False
    conditions: list = field(default_factory=list)
    alive: bool = True
    ai_role: str = ""
    wp: int = 30
    talents: list = field(default_factory=list)
    surprised: bool = False
    template_id: str = ""
    initiative: int = 0
    initiative_roll: int = 0
    delayed: bool = False
    weapon_spent: bool = False
    weapon_clip: int = 0
    ammo: int = 0
    reload_actions: int = 2
    weapon_rof_single: int = 0
    weapon_rof_semi: int = 0
    weapon_rof_full: int = 0
    weapon_traits: list = field(default_factory=list)
    jammed: bool = False
    armour_by_location: dict = field(default_factory=dict)
    condition_rounds: dict = field(default_factory=dict)
    weapon_damage_type: str = DEFAULT_DAMAGE_TYPE
    critical_damage: int = 0
    max_critical_damage: int = 10
    fatigue: int = 0
    critical_injuries: list = field(default_factory=list)
    disabled_limbs: list = field(default_factory=list)
    dead: bool = False
    x: int = 0
    y: int = 0
    facing: str = "n"

    def to_dict(self) -> dict:
        payload = {
            "id": self.id,
            "faction": self.faction,
            "agility": self.agility,
            "ws": self.ws,
            "bs": self.bs,
            "tgh": self.tgh,
            "wounds": self.wounds,
            "wounds_max": self.wounds_max,
            "armour": self.armour,
            "weapon_damage_sides": self.weapon_damage_sides,
            "weapon_bonus": self.weapon_bonus,
            "weapon_pen": self.weapon_pen,
            "weapon_range": self.weapon_range,
            "half_actions_left": self.half_actions_left,
            "reaction_available": self.reaction_available,
            "aim_bonus": self.aim_bonus,
            "defensive_stance": self.defensive_stance,
            "conditions": list(self.conditions),
            "alive": self.alive,
            "ai_role": self.ai_role,
            "wp": self.wp,
            "talents": list(self.talents),
            "surprised": self.surprised,
            "template_id": self.template_id,
            "initiative": self.initiative,
            "initiative_roll": self.initiative_roll,
            "delayed": self.delayed,
            "weapon_spent": self.weapon_spent,
            "weapon_clip": self.weapon_clip,
            "ammo": self.ammo,
            "reload_actions": self.reload_actions,
            "weapon_rof_single": self.weapon_rof_single,
            "weapon_rof_semi": self.weapon_rof_semi,
            "weapon_rof_full": self.weapon_rof_full,
            "weapon_traits": list(self.weapon_traits),
            "jammed": bool(self.jammed),
            "condition_rounds": dict(self.condition_rounds),
            "weapon_damage_type": self.weapon_damage_type or DEFAULT_DAMAGE_TYPE,
            "critical_damage": int(self.critical_damage),
            "max_critical_damage": int(self.max_critical_damage or max_critical_damage()),
            "fatigue": int(self.fatigue),
            "critical_injuries": [dict(item) for item in self.critical_injuries],
            "disabled_limbs": list(self.disabled_limbs),
            "dead": bool(self.dead),
            "x": self.x,
            "y": self.y,
            "facing": self.facing,
        }
        if self.armour_by_location:
            payload["armour_by_location"] = dict(self.armour_by_location)
        return payload

    @classmethod
    def from_dict(cls, payload: dict) -> Combatant:
        _require(isinstance(payload, dict), "invalid_combatant", "combatant payload must be an object")
        unit_id = payload.get("id")
        faction = payload.get("faction")
        _require(isinstance(unit_id, str) and unit_id, "invalid_combatant", "combatant id is required")
        _require(isinstance(faction, str) and faction, "invalid_combatant", "combatant faction is required")
        conditions = payload.get("conditions") or []
        _require(isinstance(conditions, list), "invalid_combatant", "conditions must be a list")
        talents = payload.get("talents") or []
        _require(isinstance(talents, list), "invalid_combatant", "talents must be a list")
        traits = payload.get("weapon_traits") or []
        _require(isinstance(traits, list), "invalid_combatant", "weapon_traits must be a list")
        rounds = payload.get("condition_rounds") or {}
        _require(isinstance(rounds, dict), "invalid_combatant", "condition_rounds must be an object")
        wounds = _as_int(payload.get("wounds"), "invalid_combatant", "wounds must be an integer")
        alive = payload.get("alive", wounds > 0)
        _require(isinstance(alive, bool), "invalid_combatant", "alive must be a boolean")
        damage_type = str(payload.get("weapon_damage_type") or DEFAULT_DAMAGE_TYPE)
        if damage_type not in DAMAGE_TYPES:
            damage_type = DEFAULT_DAMAGE_TYPE
        crit_max = payload.get("max_critical_damage", max_critical_damage())
        crit_max = _as_int(crit_max, "invalid_combatant", "max_critical_damage must be an integer")
        _require(crit_max >= 1, "invalid_combatant", "max_critical_damage must be >= 1")
        critical = payload.get("critical_damage", 0)
        critical = _as_int(critical, "invalid_combatant", "critical_damage must be an integer")
        _require(critical >= 0, "invalid_combatant", "critical_damage must be >= 0")
        fatigue = payload.get("fatigue", 0)
        fatigue = _as_int(fatigue, "invalid_combatant", "fatigue must be an integer")
        _require(fatigue >= 0, "invalid_combatant", "fatigue must be >= 0")
        injuries = payload.get("critical_injuries") or []
        _require(isinstance(injuries, list), "invalid_combatant", "critical_injuries must be a list")
        limbs = payload.get("disabled_limbs") or []
        _require(isinstance(limbs, list), "invalid_combatant", "disabled_limbs must be a list")
        dead = critical >= crit_max or bool(payload.get("dead", False))
        return cls(
            id=unit_id,
            faction=faction,
            agility=_as_int(payload.get("agility"), "invalid_combatant", "agility must be an integer"),
            ws=_as_int(payload.get("ws"), "invalid_combatant", "ws must be an integer"),
            bs=_as_int(payload.get("bs"), "invalid_combatant", "bs must be an integer"),
            tgh=_as_int(payload.get("tgh"), "invalid_combatant", "tgh must be an integer"),
            wounds=wounds,
            wounds_max=_as_int(payload.get("wounds_max"), "invalid_combatant", "wounds_max must be an integer"),
            armour=_as_int(payload.get("armour"), "invalid_combatant", "armour must be an integer"),
            weapon_damage_sides=_as_int(payload.get("weapon_damage_sides"), "invalid_combatant",
                                        "weapon_damage_sides must be an integer"),
            weapon_bonus=_as_int(payload.get("weapon_bonus"), "invalid_combatant", "weapon_bonus must be an integer"),
            weapon_pen=_as_int(payload.get("weapon_pen"), "invalid_combatant", "weapon_pen must be an integer"),
            weapon_range=_as_int(payload.get("weapon_range"), "invalid_combatant", "weapon_range must be an integer"),
            half_actions_left=_as_int(payload.get("half_actions_left", 2), "invalid_combatant",
                                      "half_actions_left must be an integer"),
            reaction_available=_as_bool(payload.get("reaction_available", True), "invalid_combatant",
                                        "reaction_available must be a boolean"),
            aim_bonus=_as_int(payload.get("aim_bonus", 0), "invalid_combatant", "aim_bonus must be an integer"),
            defensive_stance=_as_bool(payload.get("defensive_stance", False), "invalid_combatant",
                                      "defensive_stance must be a boolean"),
            conditions=[str(item) for item in conditions],
            alive=alive and wounds > 0 and not dead,
            ai_role=str(payload.get("ai_role") or ""),
            wp=_as_int(payload.get("wp", 30), "invalid_combatant", "wp must be an integer"),
            talents=[str(item) for item in talents],
            surprised=_as_bool(payload.get("surprised", False), "invalid_combatant", "surprised must be a boolean"),
            template_id=str(payload.get("template_id") or ""),
            initiative=_as_int(payload.get("initiative", 0), "invalid_combatant", "initiative must be an integer"),
            initiative_roll=_as_int(payload.get("initiative_roll", 0), "invalid_combatant",
                                    "initiative_roll must be an integer"),
            delayed=_as_bool(payload.get("delayed", False), "invalid_combatant", "delayed must be a boolean"),
            weapon_spent=_as_bool(payload.get("weapon_spent", False), "invalid_combatant",
                                  "weapon_spent must be a boolean"),
            weapon_clip=_as_int(payload.get("weapon_clip", 1 if int(payload.get("weapon_range") or 0) > 1 else 0),
                                "invalid_combatant", "weapon_clip must be an integer"),
            ammo=_as_int(payload["ammo"], "invalid_combatant", "ammo must be an integer") if "ammo" in payload else (
                0 if payload.get("weapon_spent") else _as_int(
                    payload.get("weapon_clip", 1 if int(payload.get("weapon_range") or 0) > 1 else 0),
                    "invalid_combatant", "weapon_clip must be an integer")
            ),
            reload_actions=_as_int(payload.get("reload_actions", 2), "invalid_combatant",
                                   "reload_actions must be an integer"),
            weapon_rof_single=_as_int(payload.get("weapon_rof_single", 0), "invalid_combatant",
                                      "weapon_rof_single must be an integer"),
            weapon_rof_semi=_as_int(payload.get("weapon_rof_semi", 0), "invalid_combatant",
                                    "weapon_rof_semi must be an integer"),
            weapon_rof_full=_as_int(payload.get("weapon_rof_full", 0), "invalid_combatant",
                                    "weapon_rof_full must be an integer"),
            weapon_traits=[str(item) for item in traits],
            jammed=_as_bool(payload.get("jammed", False), "invalid_combatant", "jammed must be a boolean"),
            armour_by_location={str(key): int(value) for key, value in dict(payload.get("armour_by_location") or {}).items()},
            condition_rounds={str(key): int(value) for key, value in rounds.items()},
            weapon_damage_type=damage_type,
            critical_damage=min(critical, crit_max),
            max_critical_damage=crit_max,
            fatigue=fatigue,
            critical_injuries=[dict(item) for item in injuries if isinstance(item, dict)],
            disabled_limbs=[str(item) for item in limbs],
            dead=dead,
            x=_as_int(payload.get("x", 0), "invalid_combatant", "x must be an integer"),
            y=_as_int(payload.get("y", 0), "invalid_combatant", "y must be an integer"),
            facing=str(payload.get("facing") or "n"),
        )



@dataclass
class TacticalEncounterState:
    round_number: int
    turn_index: int
    initiative_order: list
    board: TacticalBoard
    combatants: dict
    combat_log: list
    status: str
    rng_state: int
    turn_begun: bool = False
    map_id: str = ""
    seed: int = 0
    interactive_player_reactions: bool = False
    pending_reaction: dict | None = None

    def to_dict(self) -> dict:
        payload = {
            "round_number": self.round_number,
            "turn_index": self.turn_index,
            "initiative_order": list(self.initiative_order),
            "board": self.board.to_dict(),
            "combatants": [self.combatants[unit_id].to_dict() for unit_id in sorted(self.combatants)],
            "combat_log": [dict(entry) for entry in self.combat_log],
            "status": self.status,
            "rng_state": self.rng_state,
            "turn_begun": self.turn_begun,
            "map_id": self.map_id,
            "seed": self.seed,
        }
        if self.interactive_player_reactions:
            payload["interactive_player_reactions"] = True
        if self.pending_reaction:
            payload["pending_reaction"] = dict(self.pending_reaction)
        return payload

    @classmethod
    def from_dict(cls, payload: dict, catalog: dict | None = None, grid_catalog: dict | None = None):
        data = _catalog(catalog)
        grid = grid_catalog if grid_catalog is not None else load_tactical_maps()
        _require(isinstance(payload, dict), "invalid_state", "encounter payload must be an object")
        board = TacticalBoard.from_dict(payload.get("board") or {}, grid)
        combatants = {}
        entries = payload.get("combatants") or []
        _require(isinstance(entries, list), "invalid_state", "combatants must be a list")
        for entry in entries:
            combatant = Combatant.from_dict(entry)
            _require(combatant.id not in combatants, "duplicate_id", f"duplicate combatant {combatant.id!r}")
            _require(combatant.id in board.units, "unknown_unit", f"combatant {combatant.id!r} is not on the board")
            combatants[combatant.id] = combatant
        order = payload.get("initiative_order") or []
        _require(isinstance(order, list), "invalid_state", "initiative_order must be a list")
        for unit_id in order:
            _require(unit_id in combatants, "unknown_unit", f"initiative unit {unit_id!r} is missing")
        status = payload.get("status")
        _require(status in data["statuses"], "invalid_status", f"unknown status {status!r}")
        log = payload.get("combat_log") or []
        _require(isinstance(log, list), "invalid_state", "combat_log must be a list")
        return cls(
            round_number=_as_int(payload.get("round_number"), "invalid_state", "round_number must be an integer"),
            turn_index=_as_int(payload.get("turn_index"), "invalid_state", "turn_index must be an integer"),
            initiative_order=list(order),
            board=board,
            combatants=combatants,
            combat_log=[dict(entry) for entry in log],
            status=status,
            rng_state=_as_uint32(payload.get("rng_state"), "invalid_state", "rng_state must be an integer in 0..4294967295"),
            turn_begun=_as_bool(payload.get("turn_begun", False), "invalid_state", "turn_begun must be a boolean"),
            map_id=str(payload.get("map_id") or board.map_id),
            seed=_as_int(payload.get("seed", 0), "invalid_state", "seed must be an integer"),
            interactive_player_reactions=_as_bool(payload.get("interactive_player_reactions", False), "invalid_state",
                                                 "interactive_player_reactions must be a boolean"),
            pending_reaction=dict(payload["pending_reaction"]) if isinstance(payload.get("pending_reaction"), dict) else None,
        )


def serialize_encounter(state: TacticalEncounterState) -> str:
    return json.dumps(state.to_dict(), sort_keys=True, separators=(",", ":"))


def deserialize_encounter(blob: str, catalog: dict | None = None, grid_catalog: dict | None = None):
    return TacticalEncounterState.from_dict(json.loads(blob), catalog, grid_catalog)


def _log(state: TacticalEncounterState, event: dict) -> None:
    state.combat_log.append(event)


def _sync_positions(state: TacticalEncounterState) -> None:
    for unit_id, combatant in state.combatants.items():
        unit = state.board.units.get(unit_id)
        if unit is None:
            continue
        combatant.x = unit.x
        combatant.y = unit.y
        combatant.facing = unit.facing
        combatant.dead = combatant.critical_damage >= combatant.max_critical_damage
        combatant.alive = combatant.alive and (not combatant.dead) and combatant.wounds > 0
        unit.alive = not combatant.dead


def current_combatant(state: TacticalEncounterState) -> Combatant | None:
    if not state.initiative_order:
        return None
    if state.turn_index < 0 or state.turn_index >= len(state.initiative_order):
        return None
    return state.combatants[state.initiative_order[state.turn_index]]


def _living(state: TacticalEncounterState, player: bool, catalog: dict) -> list[Combatant]:
    found = []
    for combatant in state.combatants.values():
        if not combatant.alive or combatant.wounds <= 0:
            continue
        if is_player_faction(combatant.faction, catalog) == player:
            found.append(combatant)
    found.sort(key=lambda item: item.id)
    return found


def refresh_status(state: TacticalEncounterState, catalog: dict | None = None) -> str:
    data = _catalog(catalog)
    if state.status == "retreated":
        return state.status
    players = _living(state, True, data)
    enemies = _living(state, False, data)
    if not enemies and players:
        state.status = "victory"
    elif not players:
        state.status = "defeat"
    else:
        state.status = "active"
    return state.status


def _half_move_points(combatant: Combatant, catalog: dict) -> int:
    bonus = characteristic_bonus(combatant.agility)
    return max(catalog["movement"]["minimum_points"], bonus)


def _can_act(combatant: Combatant, catalog: dict) -> bool:
    if not combatant.alive or combatant.wounds <= 0:
        return False
    for condition_id in combatant.conditions:
        rules = catalog["conditions"].get(condition_id)
        if rules and (rules.get("skip_turn") or not rules.get("can_act", True)):
            return False
    return True


def _can_move(combatant: Combatant, catalog: dict) -> bool:
    if not _can_act(combatant, catalog):
        return False
    for condition_id in combatant.conditions:
        rules = catalog["conditions"].get(condition_id)
        if rules and not rules.get("can_move", True):
            return False
    return True


def _refresh_life(state: TacticalEncounterState, combatant: Combatant) -> None:
    combatant.dead = combatant.critical_damage >= combatant.max_critical_damage
    if combatant.wounds <= 0 and "downed" not in combatant.conditions:
        combatant.conditions.append("downed")
        combatant.conditions.sort()
    combatant.alive = (not combatant.dead) and combatant.wounds > 0
    unit = state.board.units.get(combatant.id)
    if unit is not None:
        unit.alive = not combatant.dead


def _apply_wounds(state: TacticalEncounterState, combatant: Combatant, amount: int, catalog: dict) -> dict:
    dealt = max(0, int(amount))
    if combatant.dead or dealt <= 0:
        return {
            "dealt": 0 if combatant.dead else dealt,
            "wounds_lost": 0,
            "critical_gained": 0,
            "critical_damage": combatant.critical_damage,
            "incapacitated": combatant.wounds <= 0 or combatant.dead,
            "dead": combatant.dead,
        }
    wounds_lost = min(dealt, max(combatant.wounds, 0))
    excess = dealt - wounds_lost
    combatant.wounds = max(0, combatant.wounds - wounds_lost)
    gained = min(excess, max(combatant.max_critical_damage - combatant.critical_damage, 0))
    combatant.critical_damage += gained
    _refresh_life(state, combatant)
    refresh_status(state, catalog)
    return {
        "dealt": dealt,
        "wounds_lost": wounds_lost,
        "critical_gained": gained,
        "critical_damage": combatant.critical_damage,
        "incapacitated": combatant.wounds <= 0 or combatant.dead,
        "dead": combatant.dead,
    }


def _add_condition(combatant: Combatant, condition_id: str, catalog: dict, rounds: int | None = None) -> None:
    if condition_id not in combatant.conditions:
        combatant.conditions.append(condition_id)
        combatant.conditions.sort()
    rules = catalog["conditions"].get(condition_id) or {}
    if rules.get("tick") == "decrement":
        wanted = int(rounds if rounds is not None else (rules.get("default_rounds") or 1))
        current = int(combatant.condition_rounds.get(condition_id) or 0)
        combatant.condition_rounds[condition_id] = max(current, wanted)


def _fatigue_threshold(combatant: Combatant) -> int:
    try:
        minimum = int((_conditions_rules().get("fatigue") or {}).get("threshold_minimum") or 1)
    except OSError:
        minimum = 1
    return max(minimum, characteristic_bonus(combatant.tgh) if combatant.tgh >= 1 else 0)


def _sync_fatigue(combatant: Combatant, catalog: dict) -> None:
    try:
        cfg = _conditions_rules().get("fatigue") or {}
    except OSError:
        cfg = {}
    fatigued_id = str(cfg.get("fatigued_condition") or "fatigued")
    unconscious_id = str(cfg.get("unconscious_condition") or "unconscious")
    if combatant.fatigue > 0:
        _add_condition(combatant, fatigued_id, catalog)
    elif fatigued_id in combatant.conditions:
        combatant.conditions = [item for item in combatant.conditions if item != fatigued_id]
    threshold = _fatigue_threshold(combatant)
    if combatant.fatigue > threshold:
        _add_condition(combatant, unconscious_id, catalog)
    elif unconscious_id in combatant.conditions and combatant.fatigue <= threshold:
        combatant.conditions = [item for item in combatant.conditions if item != unconscious_id]


def _apply_critical_injury(state: TacticalEncounterState, combatant: Combatant, injury: dict | None,
                           catalog: dict) -> dict | None:
    if not injury:
        return None
    recorded = dict(injury)
    combatant.critical_injuries.append(recorded)
    effects = recorded.get("effects") or {}
    stunned = int(effects.get("stunned_rounds") or 0)
    if stunned > 0:
        _add_condition(combatant, "stunned", catalog, rounds=stunned)
    if effects.get("bleeding"):
        _add_condition(combatant, "bleeding", catalog)
    fatigue = int(effects.get("fatigue") or 0)
    if fatigue > 0:
        combatant.fatigue += fatigue
        _sync_fatigue(combatant, catalog)
    if effects.get("limb_disabled"):
        location = str(recorded.get("location") or "")
        if location and location not in combatant.disabled_limbs:
            combatant.disabled_limbs.append(location)
            combatant.disabled_limbs.sort()
        if location.endswith("_leg"):
            _add_condition(combatant, "prone", catalog)
    if recorded.get("instant_death") or recorded.get("fatal"):
        combatant.wounds = 0
        combatant.critical_damage = combatant.max_critical_damage
        _refresh_life(state, combatant)
        refresh_status(state, catalog)
    return recorded


def _resolve_critical_hit(state: TacticalEncounterState, attacker: Combatant, defender: Combatant,
                          location: str, outcome: dict, catalog: dict, damage_type: str | None = None):
    if int(outcome.get("critical_gained") or 0) <= 0:
        return None
    injury = lookup_critical_injury(
        damage_type or attacker.weapon_damage_type or DEFAULT_DAMAGE_TYPE,
        location,
        int(outcome.get("critical_damage") or defender.critical_damage),
    )
    return _apply_critical_injury(state, defender, injury, catalog)


def _initiative_score(combatant: Combatant, roll: int, catalog: dict) -> int:
    score = roll
    if catalog["initiative"]["use_agility_bonus"]:
        score += characteristic_bonus(combatant.agility)
    for talent_id in combatant.talents:
        score += int(catalog["initiative"]["talent_modifiers"].get(talent_id, 0))
    if combatant.surprised:
        score += int(catalog["initiative"]["surprise_modifier"])
    return score


def _sort_initiative(combatants: list[Combatant], catalog: dict) -> list[str]:
    def key(combatant: Combatant):
        player_rank = 0 if is_player_faction(combatant.faction, catalog) else 1
        return (-combatant.initiative, -combatant.agility, player_rank, combatant.id)

    ordered = sorted(combatants, key=key)
    return [combatant.id for combatant in ordered]


def roll_initiative(combatants: list[Combatant], rng: LcgRng, catalog: dict) -> list[dict]:
    results = []
    for combatant in sorted(combatants, key=lambda item: item.id):
        roll = rng.die(catalog["initiative"]["die_sides"])
        combatant.initiative_roll = roll
        combatant.initiative = _initiative_score(combatant, roll, catalog)
        results.append({
            "id": combatant.id,
            "roll": roll,
            "initiative": combatant.initiative,
            "agility": combatant.agility,
        })
    return results


def start_tactical_encounter(map_id: str, combatants, seed: int, catalog: dict | None = None,
                             grid_catalog: dict | None = None) -> TacticalEncounterState:
    data = _catalog(catalog)
    grid = grid_catalog if grid_catalog is not None else load_tactical_maps()
    _require(isinstance(combatants, list) and combatants, "invalid_roster", "combatants must be a non-empty list")
    seed = _as_int(seed, "invalid_seed", "seed must be an integer")
    board = TacticalBoard.from_map(map_id, grid)
    parsed = []
    seen = set()
    for entry in combatants:
        combatant = entry if isinstance(entry, Combatant) else Combatant.from_dict(entry)
        _require(combatant.id not in seen, "duplicate_id", f"duplicate combatant {combatant.id!r}")
        seen.add(combatant.id)
        if combatant.max_critical_damage <= 0:
            combatant.max_critical_damage = max_critical_damage()
        combatant.dead = combatant.critical_damage >= combatant.max_critical_damage
        combatant.alive = combatant.wounds > 0 and not combatant.dead
        if combatant.wounds <= 0 and "downed" not in combatant.conditions:
            combatant.conditions.append("downed")
        _ready_weapon(combatant)
        parsed.append(combatant)
        board.place_unit(GridUnit(
            id=combatant.id,
            faction=combatant.faction,
            x=combatant.x,
            y=combatant.y,
            movement_points=_half_move_points(combatant, data),
            facing=combatant.facing,
            alive=not combatant.dead,
        ), grid)
    rng = LcgRng(_mix_seed(seed, map_id, data), data)
    roll_initiative(parsed, rng, data)
    order = _sort_initiative(parsed, data)
    state = TacticalEncounterState(
        round_number=1,
        turn_index=0,
        initiative_order=order,
        board=board,
        combatants={combatant.id: combatant for combatant in parsed},
        combat_log=[],
        status="active",
        rng_state=rng.state,
        turn_begun=False,
        map_id=map_id,
        seed=seed,
    )
    _sync_positions(state)
    _log(state, {"type": "encounter_start", "map_id": map_id, "seed": seed, "order": list(order)})
    refresh_status(state, data)
    if state.status == "active":
        begin_turn(state, data, grid)
    return state


def _tick_hazards(state: TacticalEncounterState, combatant: Combatant, rng: LcgRng,
                  catalog: dict, grid: dict) -> None:
    if not catalog["hazards"]["apply_on_turn_start"]:
        return
    unit = state.board.get_unit(combatant.id)
    terrain = terrain_at(state.board, unit.x, unit.y, grid)
    if not terrain.get("hazard"):
        return
    profile = state.board.hazard_profile
    damage = 0
    expression = profile.get("damage")
    if expression:
        damage = _roll_expression(rng, expression)
        if catalog["hazards"]["soak_with_toughness"]:
            damage = max(0, damage - characteristic_bonus(combatant.tgh))
        outcome = _apply_wounds(state, combatant, damage, catalog)
        _resolve_critical_hit(
            state, combatant, combatant, "body", outcome, catalog,
            damage_type=str(profile.get("damage_type") or DEFAULT_DAMAGE_TYPE),
        )
    condition_id = profile.get("condition")
    if catalog["hazards"]["apply_condition"] and condition_id:
        _add_condition(combatant, condition_id, catalog)
    _log(state, {
        "type": "hazard_tick",
        "unit_id": combatant.id,
        "tag": profile.get("tag"),
        "damage": damage,
        "condition": condition_id,
        "wounds": combatant.wounds,
    })


def _tick_conditions(state: TacticalEncounterState, combatant: Combatant, rng: LcgRng, catalog: dict) -> None:
    remaining = []
    for condition_id in list(combatant.conditions):
        rules = catalog["conditions"].get(condition_id)
        if rules is None:
            remaining.append(condition_id)
            continue
        tick = rules.get("tick")
        if tick == "damage":
            amount = int(rules.get("damage") or 0)
            outcome = _apply_wounds(state, combatant, amount, catalog)
            tick_type = "rending" if condition_id == "bleeding" else DEFAULT_DAMAGE_TYPE
            _resolve_critical_hit(state, combatant, combatant, "body", outcome, catalog, damage_type=tick_type)
            _log(state, {"type": "condition_tick", "unit_id": combatant.id, "condition": condition_id,
                         "damage": amount, "wounds": combatant.wounds})
        elif tick == "damage_die":
            sides = int(rules.get("damage_sides") or 10)
            amount = rng.die(sides) + int(rules.get("damage_bonus") or 0)
            outcome = _apply_wounds(state, combatant, amount, catalog)
            tick_type = "energy" if condition_id == "burning" else DEFAULT_DAMAGE_TYPE
            _resolve_critical_hit(state, combatant, combatant, "body", outcome, catalog, damage_type=tick_type)
            _log(state, {"type": "condition_tick", "unit_id": combatant.id, "condition": condition_id,
                         "damage": amount, "wounds": combatant.wounds})
        elif tick == "decrement":
            left = int(combatant.condition_rounds.get(condition_id, rules.get("default_rounds") or 1)) - 1
            combatant.condition_rounds[condition_id] = max(0, left)
            _log(state, {"type": "condition_tick", "unit_id": combatant.id, "condition": condition_id,
                         "rounds_left": combatant.condition_rounds[condition_id]})
            if left > 0:
                remaining.append(condition_id)
            else:
                combatant.condition_rounds.pop(condition_id, None)
            continue
        if rules.get("persistent", True) or condition_id in combatant.conditions:
            if condition_id not in remaining:
                remaining.append(condition_id)
    combatant.conditions = remaining
    if combatant.wounds <= 0 and "downed" not in combatant.conditions:
        combatant.conditions.append("downed")


def begin_turn(state: TacticalEncounterState, catalog: dict | None = None,
               grid_catalog: dict | None = None) -> dict:
    data = _catalog(catalog)
    grid = grid_catalog if grid_catalog is not None else load_tactical_maps()
    _require(state.status == "active", "encounter_over", f"encounter status is {state.status}")
    combatant = current_combatant(state)
    _require(combatant is not None, "no_actor", "no current combatant")
    if state.turn_begun:
        return {"ok": True, "unit_id": combatant.id, "skipped": False, "already_begun": True}

    half_actions = data["action_economy"]["half_actions_per_turn"]
    combatant.half_actions_left = half_actions
    combatant.reaction_available = data["action_economy"]["reactions_per_round"] > 0
    combatant.defensive_stance = False
    combatant.delayed = False
    mp = _half_move_points(combatant, data)
    unit = state.board.get_unit(combatant.id)
    unit.movement_points = mp

    rng = LcgRng(state.rng_state, data)
    if combatant.alive and combatant.wounds > 0:
        _tick_hazards(state, combatant, rng, data, grid)
    skipped = not _can_act(combatant, data)
    if combatant.alive and combatant.wounds > 0:
        _tick_conditions(state, combatant, rng, data)
    state.rng_state = rng.state
    state.turn_begun = True
    _sync_positions(state)
    _log(state, {
        "type": "begin_turn",
        "unit_id": combatant.id,
        "round": state.round_number,
        "skipped": skipped,
        "half_actions_left": combatant.half_actions_left,
    })
    if skipped:
        state.turn_begun = False
        return advance_turn(state, data, grid, skipped_from=combatant.id)
    return {"ok": True, "unit_id": combatant.id, "skipped": False, "already_begun": False}


def _ready_weapon(combatant: Combatant) -> None:
    if combatant.weapon_range <= 1:
        combatant.weapon_clip = 0
        combatant.ammo = 0
        combatant.weapon_spent = False
        combatant.weapon_rof_single = 0
        combatant.weapon_rof_semi = 0
        combatant.weapon_rof_full = 0
        combatant.jammed = False
        return
    if combatant.weapon_clip <= 0 and combatant.ammo <= 0 and not combatant.weapon_spent:
        combatant.weapon_clip = 1
    if combatant.weapon_clip > 0 and combatant.ammo <= 0 and not combatant.weapon_spent:
        combatant.ammo = combatant.weapon_clip
    if combatant.reload_actions <= 0:
        combatant.reload_actions = 2
    if combatant.weapon_rof_single <= 0 and combatant.weapon_rof_semi <= 0 and combatant.weapon_rof_full <= 0:
        combatant.weapon_rof_single = 1
    combatant.weapon_spent = combatant.weapon_clip > 0 and combatant.ammo <= 0


def weapon_rof(combatant: Combatant, mode: str) -> int:
    key = str(mode or "single").lower()
    if key == "semi":
        return int(combatant.weapon_rof_semi)
    if key == "full":
        return int(combatant.weapon_rof_full)
    return int(combatant.weapon_rof_single)


def reload_cost(combatant: Combatant) -> int:
    return 1 if combatant.reload_actions <= 1 else 2


def _spend_ammo(attacker: Combatant, rounds: int = 1) -> int:
    if attacker.weapon_clip <= 0:
        return max(0, int(rounds))
    spent = min(max(0, int(rounds)), max(0, attacker.ammo))
    attacker.ammo = max(0, attacker.ammo - spent)
    attacker.weapon_spent = attacker.ammo <= 0
    return spent


def _spend_actions(combatant: Combatant, action: dict) -> None:
    cost = action["half_actions"]
    if action.get("id") == "reload":
        cost = reload_cost(combatant)
    _require(combatant.half_actions_left >= cost, "insufficient_actions",
             f"{combatant.id} needs {cost} half actions and has {combatant.half_actions_left}")
    combatant.half_actions_left -= cost


def armour_for(combatant: Combatant, location: str) -> int:
    by_location = combatant.armour_by_location or {}
    if location in by_location:
        return int(by_location[location])
    return int(combatant.armour)


def _armour_for(combatant: Combatant, location: str) -> int:
    return armour_for(combatant, location)


def _attack_modifier_from_conditions(combatant: Combatant, catalog: dict) -> int:
    total = 0
    for condition_id in combatant.conditions:
        rules = catalog["conditions"].get(condition_id) or {}
        total += int(rules.get("attack_modifier") or 0)
    if combatant.fatigue > 0:
        try:
            total += int((_conditions_rules().get("fatigue") or {}).get("test_modifier") or -10)
        except OSError:
            total -= 10
    return total


def _resolve_test(roll: int, target: int) -> dict:
    result = resolve_test(roll, target)
    return {
        "roll": result.roll,
        "target": result.target,
        "success": result.success,
        "degrees_of_success": result.degrees_of_success,
        "degrees_of_failure": result.degrees_of_failure,
    }


def _maybe_react(state: TacticalEncounterState, defender: Combatant, attack_kind: str,
                 requested: str | None, rng: LcgRng, catalog: dict) -> dict | None:
    if not defender.reaction_available or not defender.alive:
        return None
    reaction_id = requested
    if reaction_id is None and catalog["combat"]["ai_auto_react"] and not is_player_faction(defender.faction, catalog):
        reaction_id = "parry" if attack_kind == "melee" else "dodge"
    if not reaction_id:
        return None
    _require(reaction_id in catalog["reactions"], "unknown_reaction", f"unknown reaction {reaction_id!r}")
    rules = catalog["reactions"][reaction_id]
    if rules.get("vs") == "melee" and attack_kind != "melee":
        return None
    if reaction_id == "opportunity_attack":
        return None
    characteristic = defender.agility if rules["characteristic"] == "agil" else (
        defender.ws if rules["characteristic"] == "ws" else defender.bs
    )
    target = characteristic + int(rules["modifier"])
    roll = rng.d100()
    outcome = _resolve_test(roll, target)
    defender.reaction_available = False
    result = {
        "reaction": reaction_id,
        "unit_id": defender.id,
        "roll": roll,
        "target": target,
        "success": outcome["success"],
    }
    _log(state, {"type": "reaction", **result})
    return result


def resolve_attack(state: TacticalEncounterState, attacker_id: str, defender_id: str, rng: LcgRng,
                   catalog: dict, grid: dict, *, melee: bool | None = None, ws_bonus: int = 0,
                   reaction: str | None = None, opportunity: bool = False,
                   fire_mode: str = "single") -> dict:
    attacker = state.combatants[attacker_id]
    defender = state.combatants[defender_id]
    _require(attacker.alive and not defender.dead, "unit_dead", "attacker and defender must be alive")
    distance = chebyshev_distance(
        state.board.get_unit(attacker_id).x, state.board.get_unit(attacker_id).y,
        state.board.get_unit(defender_id).x, state.board.get_unit(defender_id).y,
    )
    use_melee = melee if melee is not None else distance <= catalog["combat"]["melee_range"]
    mode = "single" if use_melee else str(fire_mode or "single").lower()
    _require(mode in ("single", "semi", "full"), "invalid_fire_mode", f"unknown firing mode {fire_mode!r}")
    ammo_spent = 0
    hits = 1
    degrees = 0
    if not use_melee:
        _ready_weapon(attacker)
        _require(not attacker.jammed, "weapon_jammed",
                 f"{attacker_id} must clear a jam before firing again")
        _require(not attacker.weapon_spent, "weapon_spent",
                 f"{attacker_id} must reload before firing again")
        if mode != "single":
            _require(distance > catalog["combat"]["melee_range"], "burst_requires_ranged",
                     f"{attacker_id} cannot burst while engaged in melee")
        rof = weapon_rof(attacker, mode)
        _require(rof > 0, "fire_mode_unavailable",
                 f"{attacker_id} cannot use firing mode {mode}")
        if attacker.weapon_clip > 0:
            _require(attacker.ammo > 0, "weapon_spent",
                     f"{attacker_id} must reload before firing again")
    cover_ap = 0
    context = {}
    if use_melee:
        context = evaluate_melee_engagement(state.board, attacker_id, defender_id, grid)
        _require(context["ok"], context.get("reason") or "not_adjacent",
                 f"{attacker_id} cannot melee {defender_id}")
        target = attacker.ws + int(context["gang_bonus"]) + ws_bonus + attacker.aim_bonus
        attack_kind = "melee"
    else:
        _require(distance <= attacker.weapon_range, "out_of_range",
                 f"{defender_id} is beyond {attacker_id} weapon range")
        context = evaluate_ranged_shot(state.board, attacker_id, defender_id, grid)
        _require(context["ok"], context.get("reason") or "no_los",
                 f"{attacker_id} cannot shoot {defender_id}")
        cfg = firing_mode_config(mode)
        target = attacker.bs + int(context["total_bs_modifier"]) + attacker.aim_bonus + int(cfg.get("modifier", 0))
        cover_ap = int(context["cover_ap"]) if catalog["combat"]["cover_adds_armour"] else 0
        attack_kind = "ranged"
    target += _attack_modifier_from_conditions(attacker, catalog)
    if defender.defensive_stance:
        target += int(catalog["actions"]["defensive_stance"]["incoming_modifier"])
    if attack_kind == "ranged":
        wanted = 1 if mode == "single" else weapon_rof(attacker, mode)
        ammo_spent = _spend_ammo(attacker, wanted)
    roll = rng.d100()
    test = _resolve_test(roll, target)
    hit = test["success"]
    degrees = int(test["degrees_of_success"])
    jammed_now = False
    if attack_kind == "ranged" and roll >= jam_threshold_for(attacker, mode):
        attacker.jammed = True
        jammed_now = True
        hit = False
    elif hit and attack_kind == "ranged" and mode != "single":
        per = int(firing_mode_config(mode).get("dos_per_extra_hit", 0) or 0)
        rof = weapon_rof(attacker, mode)
        hits = 1 if per <= 0 else min(rof, ammo_spent, 1 + degrees // per)
    aim_used = attacker.aim_bonus
    if catalog["actions"]["standard_attack"].get("consumes_aim"):
        attacker.aim_bonus = 0
    if hit and not opportunity and _should_pause_player_reaction(state, attacker, defender, reaction, catalog):
        pending = {
            "attacker_id": attacker_id,
            "defender_id": defender_id,
            "kind": attack_kind,
            "melee": use_melee,
            "ws_bonus": ws_bonus,
            "opportunity": opportunity,
            "roll": roll,
            "target": target,
            "cover_ap": cover_ap,
            "range_band": context.get("range_band"),
            "total_bs_modifier": context.get("total_bs_modifier", 0),
            "gang_bonus": context.get("gang_bonus", 0),
            "distance": distance,
            "fire_mode": mode,
            "hits": hits,
            "ammo_spent": ammo_spent,
            "degrees_of_success": degrees,
        }
        state.pending_reaction = pending
        _log(state, {
            "type": "incoming_attack",
            "attacker_id": attacker_id,
            "defender_id": defender_id,
            "kind": attack_kind,
            "hit": True,
            "cover_ap": cover_ap,
        })
        return {
            "ok": True,
            "pending_reaction": True,
            "attacker_id": attacker_id,
            "defender_id": defender_id,
            "kind": attack_kind,
            "opportunity": opportunity,
            "hit": True,
            "roll": roll,
            "target": target,
            "damage_roll": 0,
            "damage_dealt": 0,
            "defender_wounds": defender.wounds,
            "defender_alive": defender.alive,
            "cover_ap": cover_ap,
            "range_band": context.get("range_band"),
            "total_bs_modifier": context.get("total_bs_modifier", 0),
            "gang_bonus": context.get("gang_bonus", 0),
            "reaction": None,
            "distance": distance,
            "fire_mode": mode,
            "hits": hits,
            "ammo_spent": ammo_spent,
            "jammed": False,
        }
    return _finish_attack(
        state, attacker, defender, rng, catalog,
        attack_kind=attack_kind, opportunity=opportunity, hit=hit, roll=roll, target=target,
        cover_ap=cover_ap, range_band=context.get("range_band"),
        total_bs_modifier=context.get("total_bs_modifier", 0),
        gang_bonus=context.get("gang_bonus", 0), distance=distance, reaction=reaction, aim_used=aim_used,
        fire_mode=mode, hits=hits if hit else 0, ammo_spent=ammo_spent, jammed=jammed_now,
        degrees_of_success=degrees,
    )


def _should_pause_player_reaction(state: TacticalEncounterState, attacker: Combatant, defender: Combatant,
                                  requested: str | None, catalog: dict) -> bool:
    return (
        bool(state.interactive_player_reactions)
        and requested is None
        and defender.reaction_available
        and defender.alive
        and is_player_faction(defender.faction, catalog)
        and not is_player_faction(attacker.faction, catalog)
    )


def _finish_attack(state: TacticalEncounterState, attacker: Combatant, defender: Combatant, rng: LcgRng,
                   catalog: dict, *, attack_kind: str, opportunity: bool, hit: bool, roll: int, target: int,
                   cover_ap: int, range_band, total_bs_modifier: int, gang_bonus: int, distance: int,
                   reaction: str | None, aim_used: int = 0, fire_mode: str = "single", hits: int = 1,
                   ammo_spent: int = 0, jammed: bool = False, degrees_of_success: int = 0) -> dict:
    reaction_result = None
    if hit:
        reaction_result = _maybe_react(state, defender, attack_kind, reaction, rng, catalog)
        if reaction_result and reaction_result["success"]:
            hit = False
    damage_roll = 0
    damage_dealt = 0
    soak = 0
    struck = ""
    location_ap = 0
    hit_locations: list[str] = []
    hit_details: list[dict] = []
    resolved_hits = 0
    injuries: list[dict] = []
    critical_gained = 0
    if hit:
        struck = hit_location(roll)
        count = max(1, int(hits or 1))
        planned_locations = burst_hit_locations(struck, count) if attack_kind == "ranged" else [struck] * count
        injuries: list[dict] = []
        critical_gained = 0
        for location in planned_locations:
            location_ap = _armour_for(defender, location)
            one_roll = rng.die(attacker.weapon_damage_sides) + attacker.weapon_bonus
            one_soak = characteristic_bonus(defender.tgh) + max(0, location_ap + cover_ap - attacker.weapon_pen)
            one_damage = max(catalog["combat"]["minimum_damage"], one_roll - one_soak)
            outcome = _apply_wounds(state, defender, one_damage, catalog)
            injury = _resolve_critical_hit(state, attacker, defender, location, outcome, catalog)
            damage_roll += one_roll
            soak += one_soak
            damage_dealt += one_damage
            resolved_hits += 1
            critical_gained += int(outcome.get("critical_gained") or 0)
            hit_locations.append(location)
            if injury is not None:
                injuries.append(injury)
            hit_details.append({
                "location": location,
                "location_ap": location_ap,
                "damage_roll": one_roll,
                "soak": one_soak,
                "damage_dealt": one_damage,
                "critical_gained": int(outcome.get("critical_gained") or 0),
                "critical_damage": defender.critical_damage,
                "critical_injury": injury,
            })
            if defender.wounds <= 0 or defender.dead:
                break
        location_ap = hit_details[0]["location_ap"]
        soak = hit_details[0]["soak"] if len(hit_details) == 1 else soak
    result = {
        "ok": True,
        "attacker_id": attacker.id,
        "defender_id": defender.id,
        "kind": attack_kind,
        "opportunity": opportunity,
        "hit": hit,
        "roll": roll,
        "target": target,
        "damage_roll": damage_roll,
        "damage_dealt": damage_dealt,
        "defender_wounds": defender.wounds,
        "defender_alive": defender.alive,
        "defender_dead": defender.dead,
        "defender_critical_damage": defender.critical_damage,
        "critical_gained": critical_gained,
        "critical_damage": defender.critical_damage,
        "critical_injuries": injuries,
        "cover_ap": cover_ap,
        "soak": soak,
        "armour": location_ap if hit else _armour_for(defender, "body"),
        "hit_location": struck,
        "location_ap": location_ap if hit else 0,
        "toughness_bonus": characteristic_bonus(defender.tgh),
        "range_band": range_band,
        "total_bs_modifier": total_bs_modifier,
        "gang_bonus": gang_bonus,
        "reaction": reaction_result,
        "distance": distance,
        "fire_mode": fire_mode,
        "hits": resolved_hits,
        "hit_locations": hit_locations,
        "hit_details": hit_details,
        "ammo_spent": ammo_spent,
        "jammed": bool(jammed or attacker.jammed),
        "degrees_of_success": degrees_of_success,
        "ammo": attacker.ammo,
        "weapon_clip": attacker.weapon_clip,
    }
    _log(state, {"type": "opportunity_attack" if opportunity else "attack", **{
        key: result[key] for key in (
            "attacker_id", "defender_id", "kind", "hit", "roll", "target",
            "damage_dealt", "defender_wounds", "range_band", "cover_ap", "soak",
            "armour", "hit_location", "location_ap", "toughness_bonus",
            "fire_mode", "hits", "hit_locations", "hit_details", "ammo_spent", "jammed",
            "critical_gained", "critical_damage", "critical_injuries", "defender_dead",
        )
    }, "aim_bonus": aim_used, "ammo": attacker.ammo, "weapon_clip": attacker.weapon_clip,
        "dodged": bool(reaction_result and reaction_result.get("success") and reaction_result.get("reaction") == "dodge"),
        "parried": bool(reaction_result and reaction_result.get("success") and reaction_result.get("reaction") == "parry")})
    return result


def resolve_pending_reaction(state: TacticalEncounterState, choice: str, catalog: dict | None = None) -> dict:
    data = _catalog(catalog)
    pending = state.pending_reaction
    _require(isinstance(pending, dict), "no_pending_reaction", "no reaction is waiting")
    _require(choice in ("dodge", "parry", "take_hit"), "invalid_reaction", "choice must be dodge, parry, or take_hit")
    attacker = state.combatants[pending["attacker_id"]]
    defender = state.combatants[pending["defender_id"]]
    if choice == "parry":
        _require(pending.get("kind") == "melee", "invalid_reaction", "parry is only available against melee attacks")
    rng = LcgRng(state.rng_state, data)
    reaction = None if choice == "take_hit" else choice
    result = _finish_attack(
        state, attacker, defender, rng, data,
        attack_kind=pending["kind"], opportunity=bool(pending.get("opportunity")),
        hit=True, roll=int(pending["roll"]), target=int(pending["target"]),
        cover_ap=int(pending.get("cover_ap") or 0), range_band=pending.get("range_band"),
        total_bs_modifier=int(pending.get("total_bs_modifier") or 0),
        gang_bonus=int(pending.get("gang_bonus") or 0), distance=int(pending.get("distance") or 0),
        reaction=reaction, fire_mode=str(pending.get("fire_mode") or "single"),
        hits=int(pending.get("hits") or 1), ammo_spent=int(pending.get("ammo_spent") or 0),
        degrees_of_success=int(pending.get("degrees_of_success") or 0),
    )
    state.rng_state = rng.state
    state.pending_reaction = None
    result["choice"] = choice
    return result


def _resolve_opportunity_attacks(state: TacticalEncounterState, mover_id: str, dest_x: int, dest_y: int,
                                 rng: LcgRng, catalog: dict, grid: dict) -> list[dict]:
    trigger = disengage_triggers_opportunity_attack(state.board, mover_id, dest_x, dest_y, grid)
    results = []
    if not trigger["triggers"]:
        return results
    for enemy_id in trigger["threatening_enemy_ids"]:
        enemy = state.combatants[enemy_id]
        mover = state.combatants[mover_id]
        if not enemy.alive or not mover.alive or not enemy.reaction_available:
            continue
        if not _can_act(enemy, catalog):
            continue
        enemy.reaction_available = False
        attack = resolve_attack(
            state, enemy_id, mover_id, rng, catalog, grid,
            melee=True, opportunity=True, reaction=None,
        )
        results.append(attack)
        if not mover.alive:
            break
    return results


def _do_move(state: TacticalEncounterState, combatant: Combatant, dest_x: int, dest_y: int,
             mp: int, catalog: dict, grid: dict, rng: LcgRng, action: dict) -> dict:
    _require(_can_move(combatant, catalog), "cannot_move", f"{combatant.id} cannot move")
    unit = state.board.get_unit(combatant.id)
    unit.movement_points = mp
    opportunity = []
    if action.get("triggers_opportunity") and not action.get("avoids_opportunity"):
        opportunity = _resolve_opportunity_attacks(state, combatant.id, dest_x, dest_y, rng, catalog, grid)
        if not combatant.alive:
            return {
                "ok": False,
                "reason": "downed_by_opportunity",
                "opportunity_attacks": opportunity,
                "moved": False,
            }
    try:
        moved = move_unit(state.board, combatant.id, dest_x, dest_y, grid)
    except TacticalGridError as err:
        raise TacticalLoopError(err.code, err.message) from err
    _sync_positions(state)
    return {
        "ok": True,
        "moved": True,
        "path": [{"x": x, "y": y} for x, y in moved["path"]],
        "cost": moved["cost"],
        "x": combatant.x,
        "y": combatant.y,
        "hazards": moved["hazards"],
        "opportunity_attacks": opportunity,
    }


def execute_action(state: TacticalEncounterState, action_id: str, catalog: dict | None = None,
                   grid_catalog: dict | None = None, dest_x: int | None = None, dest_y: int | None = None,
                   target_id: str | None = None, reaction: str | None = None) -> dict:
    data = _catalog(catalog)
    grid = grid_catalog if grid_catalog is not None else load_tactical_maps()
    _require(state.status == "active", "encounter_over", f"encounter status is {state.status}")
    _require(not state.pending_reaction, "pending_reaction", "resolve the waiting reaction first")
    if not state.turn_begun:
        begin_turn(state, data, grid)
        if state.status != "active":
            return {"ok": False, "reason": state.status}
    combatant = current_combatant(state)
    _require(combatant is not None, "no_actor", "no current combatant")
    _require(_can_act(combatant, data), "cannot_act", f"{combatant.id} cannot act")
    action = data["actions"].get(action_id)
    _require(action is not None, "unknown_action", f"unknown action {action_id!r}")
    if action_id in ("standard_attack", "semi_burst", "full_burst") and isinstance(target_id, str) and target_id in state.combatants:
        distance = chebyshev_distance(
            state.board.get_unit(combatant.id).x, state.board.get_unit(combatant.id).y,
            state.board.get_unit(target_id).x, state.board.get_unit(target_id).y,
        )
        ranged_shot = action_id != "standard_attack" or distance > data["combat"]["melee_range"]
        if ranged_shot:
            _ready_weapon(combatant)
            _require(not combatant.jammed, "weapon_jammed",
                     f"{combatant.id} must clear a jam before firing again")
    _spend_actions(combatant, action)
    if action_id not in ("delay", "end_turn"):
        _log(state, {"type": "action", "unit_id": combatant.id, "action_id": action_id, "ok": True})
    rng = LcgRng(state.rng_state, data)
    result: dict = {"ok": True, "action_id": action_id, "unit_id": combatant.id}

    if action_id in ("half_move", "full_move", "disengage"):
        _require(dest_x is not None and dest_y is not None, "missing_destination", f"{action_id} needs dest_x and dest_y")
        dest_x = _as_int(dest_x, "invalid_destination", "dest_x must be an integer")
        dest_y = _as_int(dest_y, "invalid_destination", "dest_y must be an integer")
        if action_id == "disengage":
            engaged = False
            unit = state.board.get_unit(combatant.id)
            for other in state.combatants.values():
                if other.alive and other.faction != combatant.faction:
                    ou = state.board.get_unit(other.id)
                    if chebyshev_distance(unit.x, unit.y, ou.x, ou.y) <= data["combat"]["melee_range"]:
                        engaged = True
                        break
            _require(engaged, "not_engaged", f"{combatant.id} is not engaged")
        multiplier = 1
        if action_id == "full_move":
            multiplier = data["movement"]["full_move_multiplier"]
        mp = _half_move_points(combatant, data) * multiplier
        moved = _do_move(state, combatant, dest_x, dest_y, mp, data, grid, rng, action)
        result.update(moved)
    elif action_id in ("aim_half", "aim_full"):
        combatant.aim_bonus = int(action["aim_bonus"])
        result["aim_bonus"] = combatant.aim_bonus
    elif action_id in ("standard_attack", "semi_burst", "full_burst"):
        _require(isinstance(target_id, str) and target_id, "missing_target", f"{action_id} needs target_id")
        _require(target_id in state.combatants, "unknown_unit", f"unknown target {target_id!r}")
        fire_mode = "single" if action_id == "standard_attack" else str(action.get("fire_mode") or ("semi" if action_id == "semi_burst" else "full"))
        attack = resolve_attack(
            state, combatant.id, target_id, rng, data, grid, reaction=reaction, fire_mode=fire_mode,
        )
        result.update(attack)
    elif action_id == "charge":
        _require(isinstance(target_id, str) and target_id, "missing_target", "charge needs target_id")
        _require(dest_x is not None and dest_y is not None, "missing_destination", "charge needs dest_x and dest_y")
        dest_x = _as_int(dest_x, "invalid_destination", "dest_x must be an integer")
        dest_y = _as_int(dest_y, "invalid_destination", "dest_y must be an integer")
        target = state.combatants.get(target_id)
        _require(target is not None and target.alive, "unknown_unit", f"unknown target {target_id!r}")
        target_unit = state.board.get_unit(target_id)
        _require(chebyshev_distance(dest_x, dest_y, target_unit.x, target_unit.y) == data["combat"]["melee_range"],
                 "invalid_charge", "charge destination must be adjacent to the target")
        mp = _half_move_points(combatant, data) * data["movement"]["charge_multiplier"]
        moved = _do_move(state, combatant, dest_x, dest_y, mp, data, grid, rng, action)
        result.update(moved)
        if combatant.alive and target.alive:
            attack = resolve_attack(
                state, combatant.id, target_id, rng, data, grid,
                melee=True, ws_bonus=int(action["ws_bonus"]), reaction=reaction,
            )
            result["attack"] = attack
    elif action_id == "defensive_stance":
        combatant.defensive_stance = True
        result["defensive_stance"] = True
    elif action_id == "reload":
        _ready_weapon(combatant)
        _require(combatant.weapon_range > 1, "cannot_reload", f"{combatant.id} has no magazine to reload")
        if combatant.weapon_clip > 0:
            combatant.ammo = combatant.weapon_clip
        combatant.weapon_spent = False
        result["weapon_spent"] = False
        result["ammo"] = combatant.ammo
        result["weapon_clip"] = combatant.weapon_clip
        result["jammed"] = combatant.jammed
    elif action_id == "clear_jam":
        _ready_weapon(combatant)
        _require(combatant.weapon_range > 1, "cannot_clear_jam", f"{combatant.id} has no ranged weapon to clear")
        _require(combatant.jammed, "not_jammed", f"{combatant.id} weapon is not jammed")
        combatant.jammed = False
        result["jammed"] = False
        _log(state, {"type": "clear_jam", "unit_id": combatant.id, "jammed": False})
    elif action_id == "use_power":
        _require(isinstance(target_id, str) and target_id, "missing_target", "use_power needs target_id")
        target = state.combatants.get(target_id)
        _require(target is not None and not target.dead, "unknown_unit", f"unknown target {target_id!r}")
        power_target = combatant.wp
        roll = rng.d100()
        test = _resolve_test(roll, power_target)
        damage = 0
        if test["success"]:
            damage = rng.die(int(action["damage_sides"])) + int(action["damage_bonus"])
            outcome = _apply_wounds(state, target, damage, data)
            _resolve_critical_hit(state, combatant, target, "body", outcome, data, damage_type="energy")
        result.update({
            "hit": test["success"],
            "roll": roll,
            "target": power_target,
            "damage_dealt": damage,
            "defender_wounds": target.wounds,
            "target_id": target_id,
        })
        _log(state, {"type": "power", "unit_id": combatant.id, "target_id": target_id,
                     "hit": test["success"], "damage_dealt": damage})
    elif action_id == "delay":
        combatant.delayed = True
        combatant.half_actions_left = 0
        result["delayed"] = True
        state.rng_state = rng.state
        advanced = advance_turn(state, data, grid)
        result["advance"] = advanced
        return result
    elif action_id == "end_turn":
        combatant.half_actions_left = 0
        state.rng_state = rng.state
        advanced = advance_turn(state, data, grid)
        result["advance"] = advanced
        return result
    else:
        raise TacticalLoopError("unknown_action", f"unhandled action {action_id!r}")

    state.rng_state = rng.state
    _sync_positions(state)
    result["half_actions_left"] = combatant.half_actions_left
    result["status"] = state.status
    return result


def _distance_band(distance: int, catalog: dict) -> str:
    bands = catalog["ai"]["distance_bands"]
    for band_id in ("engaged", "short", "medium", "long"):
        band = bands[band_id]
        if band["min"] <= distance <= band["max"]:
            return band_id
    return "long"


def _map_ai_role(role: str, catalog: dict) -> str:
    mapped = catalog["ai"]["bestiary_role_map"].get(role or "", "")
    if mapped:
        return mapped
    if role in catalog["ai"]["roles"]:
        return role
    return "bruiser"


def _nearest_enemy(state: TacticalEncounterState, combatant: Combatant, catalog: dict) -> Combatant | None:
    unit = state.board.get_unit(combatant.id)
    enemies = []
    for other in state.combatants.values():
        if not other.alive or other.faction == combatant.faction:
            continue
        other_unit = state.board.get_unit(other.id)
        dist = chebyshev_distance(unit.x, unit.y, other_unit.x, other_unit.y)
        enemies.append((dist, other.id, other))
    if not enemies:
        return None
    enemies.sort(key=lambda item: (item[0], item[1]))
    return enemies[0][2]


def _choose_intent(state: TacticalEncounterState, combatant: Combatant, enemy: Combatant | None,
                   catalog: dict, bestiary: dict | None = None) -> str:
    if enemy is None:
        return catalog["ai"]["fallback_intent"]
    unit = state.board.get_unit(combatant.id)
    enemy_unit = state.board.get_unit(enemy.id)
    distance = chebyshev_distance(unit.x, unit.y, enemy_unit.x, enemy_unit.y)
    band = _distance_band(distance, catalog)
    allies_alive = sum(
        1 for other in state.combatants.values()
        if other.alive and other.faction == combatant.faction and other.id != combatant.id
    )
    if combatant.template_id:
        try:
            bestiary = bestiary if bestiary is not None else load_bestiary()
            template = get_adversary(combatant.template_id, bestiary)
            instance = spawn_adversary(template, combatant.id)
            instance.current_wounds = combatant.wounds
            instance.max_wounds = combatant.wounds_max
            intent = choose_tactical_intent(instance, band, allies_alive, bestiary)
            return intent
        except Exception:
            pass
    health = 0 if combatant.wounds_max <= 0 else (combatant.wounds * 100) // combatant.wounds_max
    if health <= catalog["ai"]["low_health_percent"]:
        return catalog["ai"]["fallback_intent"]
    role = _map_ai_role(combatant.ai_role, catalog)
    return catalog["ai"]["intents"][role][band]


def _best_step_toward(state: TacticalEncounterState, combatant: Combatant, target_x: int, target_y: int,
                      grid: dict, maximize: bool = False) -> tuple[int, int] | None:
    tiles = reachable_tiles(state.board, combatant.id, grid)
    unit = state.board.get_unit(combatant.id)
    best = None
    best_key = None
    for tile in tiles:
        if tile["x"] == unit.x and tile["y"] == unit.y:
            continue
        dist = chebyshev_distance(tile["x"], tile["y"], target_x, target_y)
        key = ((-dist if maximize else dist), tile["y"], tile["x"])
        if best_key is None or key < best_key:
            best_key = key
            best = (tile["x"], tile["y"])
    return best


def _best_cover_tile(state: TacticalEncounterState, combatant: Combatant, grid: dict, catalog: dict):
    tiles = reachable_tiles(state.board, combatant.id, grid)
    preferred = set(catalog["ai"]["prefer_cover_terrain"])
    unit = state.board.get_unit(combatant.id)
    candidates = []
    for tile in tiles:
        terrain = state.board.tiles[tile["y"]][tile["x"]]
        if terrain in preferred:
            candidates.append((tile["y"], tile["x"], tile))
    if not candidates:
        return None
    candidates.sort()
    pick = candidates[0][2]
    if pick["x"] == unit.x and pick["y"] == unit.y:
        return None
    return pick["x"], pick["y"]


def _adjacent_destination(state: TacticalEncounterState, combatant: Combatant, enemy: Combatant, grid: dict):
    enemy_unit = state.board.get_unit(enemy.id)
    tiles = reachable_tiles(state.board, combatant.id, grid)
    options = []
    for tile in tiles:
        if chebyshev_distance(tile["x"], tile["y"], enemy_unit.x, enemy_unit.y) == 1:
            occupant = state.board.unit_at(tile["x"], tile["y"])
            if occupant is None or occupant.id == combatant.id:
                options.append((tile["y"], tile["x"]))
    if not options:
        return None
    options.sort()
    return options[0][1], options[0][0]


def _shot_blocked(combatant: Combatant) -> bool:
    if combatant.weapon_range <= 1:
        return False
    return bool(combatant.jammed or combatant.weapon_spent)


def _ai_prepare_shot(combatant: Combatant, act) -> None:
    if combatant.weapon_range <= 1 or combatant.half_actions_left < 1:
        return
    if combatant.jammed:
        act("clear_jam")
    if combatant.weapon_spent and combatant.half_actions_left >= 1:
        act("reload")


def run_ai_turn(state: TacticalEncounterState, catalog: dict | None = None,
                grid_catalog: dict | None = None, bestiary: dict | None = None) -> dict:
    data = _catalog(catalog)
    grid = grid_catalog if grid_catalog is not None else load_tactical_maps()
    _require(state.status == "active", "encounter_over", f"encounter status is {state.status}")
    if not state.turn_begun:
        begun = begin_turn(state, data, grid)
        if begun.get("skipped") or state.status != "active":
            return {"ok": True, "skipped": True, "status": state.status, "actions": []}
    combatant = current_combatant(state)
    _require(combatant is not None, "no_actor", "no current combatant")
    _require(not is_player_faction(combatant.faction, data), "not_ai", f"{combatant.id} is player-controlled")
    actions = []
    enemy = _nearest_enemy(state, combatant, data)
    intent = _choose_intent(state, combatant, enemy, data, bestiary)
    role = _map_ai_role(combatant.ai_role, data)

    def act(action_id, **kwargs):
        if state.status != "active" or state.pending_reaction:
            return None
        current = current_combatant(state)
        if current is None or current.id != combatant.id:
            return None
        if combatant.half_actions_left <= 0 and action_id != "end_turn":
            return None
        try:
            outcome = execute_action(state, action_id, data, grid, **kwargs)
        except TacticalLoopError as err:
            actions.append({"action_id": action_id, "ok": False, "reason": err.code})
            return None
        actions.append({"action_id": action_id, "ok": outcome.get("ok", True), "detail": {
            key: outcome[key] for key in outcome if key in (
                "hit", "damage_dealt", "x", "y", "moved", "aim_bonus", "target_id",
            )
        }})
        return outcome

    if intent == "fallback_and_regroup" and enemy is not None:
        cover = _best_cover_tile(state, combatant, grid, data)
        if cover and _can_move(combatant, data):
            unit = state.board.get_unit(combatant.id)
            unit.movement_points = _half_move_points(combatant, data)
            act("half_move", dest_x=cover[0], dest_y=cover[1])
        elif enemy is not None and _can_move(combatant, data):
            enemy_unit = state.board.get_unit(enemy.id)
            step = _best_step_toward(state, combatant, enemy_unit.x, enemy_unit.y, grid, maximize=True)
            if step:
                act("half_move", dest_x=step[0], dest_y=step[1])
        act("defensive_stance") if combatant.half_actions_left >= 2 else None
    elif intent == "channel_unlight" and enemy is not None:
        act("use_power", target_id=enemy.id)
        if combatant.half_actions_left >= 1 and enemy.alive:
            act("use_power", target_id=enemy.id)
    elif intent == "hold_and_suppress" and enemy is not None:
        cover = _best_cover_tile(state, combatant, grid, data)
        unit = state.board.get_unit(combatant.id)
        on_cover = state.board.tiles[unit.y][unit.x] in data["ai"]["prefer_cover_terrain"]
        if cover and not on_cover and _can_move(combatant, data):
            unit.movement_points = _half_move_points(combatant, data)
            act("half_move", dest_x=cover[0], dest_y=cover[1])
        elif combatant.half_actions_left >= 1:
            act("aim_half")
        if enemy.alive and combatant.half_actions_left >= 1:
            distance = chebyshev_distance(
                state.board.get_unit(combatant.id).x, state.board.get_unit(combatant.id).y,
                state.board.get_unit(enemy.id).x, state.board.get_unit(enemy.id).y,
            )
            if distance <= max(combatant.weapon_range, 1):
                _ai_prepare_shot(combatant, act)
                if combatant.half_actions_left >= 1 and not _shot_blocked(combatant):
                    act("standard_attack", target_id=enemy.id)
    elif intent == "flank_or_skirmish" and enemy is not None:
        unit = state.board.get_unit(combatant.id)
        enemy_unit = state.board.get_unit(enemy.id)
        distance = chebyshev_distance(unit.x, unit.y, enemy_unit.x, enemy_unit.y)
        if distance > 1 and _can_move(combatant, data):
            dest = _adjacent_destination(state, combatant, enemy, grid)
            if dest is None:
                step = _best_step_toward(state, combatant, enemy_unit.x, enemy_unit.y, grid)
                dest = step
            if dest:
                unit.movement_points = _half_move_points(combatant, data)
                act("half_move", dest_x=dest[0], dest_y=dest[1])
        if enemy.alive and combatant.half_actions_left >= 1:
            _ai_prepare_shot(combatant, act)
            if combatant.half_actions_left >= 1 and not _shot_blocked(combatant):
                act("standard_attack", target_id=enemy.id)
    else:
        # advance_and_strike and any unmapped intent
        if enemy is not None:
            unit = state.board.get_unit(combatant.id)
            enemy_unit = state.board.get_unit(enemy.id)
            distance = chebyshev_distance(unit.x, unit.y, enemy_unit.x, enemy_unit.y)
            if distance > 1 and _can_move(combatant, data):
                dest = _adjacent_destination(state, combatant, enemy, grid)
                if dest is None:
                    dest = _best_step_toward(state, combatant, enemy_unit.x, enemy_unit.y, grid)
                if dest:
                    if combatant.half_actions_left >= 2 and role == "bruiser":
                        unit.movement_points = _half_move_points(combatant, data) * data["movement"]["full_move_multiplier"]
                        act("full_move", dest_x=dest[0], dest_y=dest[1])
                    else:
                        unit.movement_points = _half_move_points(combatant, data)
                        act("half_move", dest_x=dest[0], dest_y=dest[1])
        if enemy.alive and combatant.half_actions_left >= 1:
            _ai_prepare_shot(combatant, act)
            if combatant.half_actions_left >= 1 and not _shot_blocked(combatant):
                act("standard_attack", target_id=enemy.id)

    if state.pending_reaction:
        return {
            "ok": True,
            "unit_id": combatant.id,
            "intent": intent,
            "role": role,
            "actions": actions,
            "status": state.status,
            "pending_reaction": True,
        }
    if state.status == "active" and current_combatant(state) is not None and current_combatant(state).id == combatant.id:
        act("end_turn")
    return {
        "ok": True,
        "unit_id": combatant.id,
        "intent": intent,
        "role": role,
        "actions": actions,
        "status": state.status,
    }


def _next_living_index(state: TacticalEncounterState, start: int) -> int | None:
    count = len(state.initiative_order)
    if count == 0:
        return None
    for offset in range(count):
        index = (start + offset) % count
        combatant = state.combatants[state.initiative_order[index]]
        if combatant.alive and combatant.wounds > 0:
            return index
    return None


def advance_turn(state: TacticalEncounterState, catalog: dict | None = None,
                 grid_catalog: dict | None = None, skipped_from: str | None = None) -> dict:
    data = _catalog(catalog)
    grid = grid_catalog if grid_catalog is not None else load_tactical_maps()
    refresh_status(state, data)
    if state.status != "active":
        state.turn_begun = False
        _log(state, {"type": "encounter_end", "status": state.status})
        return {"ok": True, "status": state.status, "round_number": state.round_number, "turn_index": state.turn_index}

    current = current_combatant(state)
    wrapped = False
    if current is not None and current.delayed:
        unit_id = current.id
        was_last = state.turn_index >= len(state.initiative_order) - 1
        state.initiative_order = [item for item in state.initiative_order if item != unit_id] + [unit_id]
        current.delayed = False
        if was_last:
            next_index = 0
            wrapped = True
            state.round_number += 1
        else:
            next_index = state.turn_index
    else:
        next_index = state.turn_index + 1
        if next_index >= len(state.initiative_order):
            next_index = 0
            wrapped = True
            state.round_number += 1
            for combatant in state.combatants.values():
                combatant.delayed = False

    living_index = _next_living_index(state, next_index)
    if living_index is None:
        refresh_status(state, data)
        state.turn_begun = False
        return {"ok": True, "status": state.status, "round_number": state.round_number, "turn_index": state.turn_index}

    if living_index < next_index:
        state.round_number += 1
        wrapped = True

    state.turn_index = living_index
    state.turn_begun = False
    _log(state, {
        "type": "advance_turn",
        "turn_index": state.turn_index,
        "round": state.round_number,
        "unit_id": state.initiative_order[state.turn_index],
        "skipped_from": skipped_from,
        "wrapped": wrapped,
    })
    begun = begin_turn(state, data, grid)
    return {
        "ok": True,
        "status": state.status,
        "round_number": state.round_number,
        "turn_index": state.turn_index,
        "unit_id": state.initiative_order[state.turn_index] if state.initiative_order else None,
        "begin": begun,
        "skipped_from": skipped_from,
    }


def retreat_encounter(state: TacticalEncounterState) -> dict:
    state.status = "retreated"
    state.turn_begun = False
    _log(state, {"type": "retreated"})
    return {"ok": True, "status": state.status}
