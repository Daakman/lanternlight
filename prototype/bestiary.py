"""Grimdark bestiary, encounter threat budgets, swarms, and tactical AI intent.

Python is the reference implementation. C# Bestiary.cs must match these
APIs and the fixtures in tests/bestiary_parity_fixtures.json.

This module loads data/bestiary.json on its own so it does not depend on
data_loader.py.
"""
from __future__ import annotations

import json
import pathlib
import re
from dataclasses import dataclass, field

_DAMAGE_RE = re.compile(r"^(\d+)d(\d+)([+-]\d+)?$")


class BestiaryError(ValueError):
    """Structured bestiary, encounter, or swarm failure."""

    def __init__(self, code: str, message: str):
        super().__init__(message)
        self.code = code
        self.message = message


def default_data_dir() -> pathlib.Path:
    return pathlib.Path(__file__).resolve().parents[1] / "data"


def _require(condition, code, message):
    if not condition:
        raise BestiaryError(code, message)


def _as_int(value, code, message):
    if isinstance(value, bool) or not isinstance(value, int):
        raise BestiaryError(code, message)
    return value


def validate_bestiary(payload: dict) -> dict:
    """Raise BestiaryError on the first schema problem."""
    _require(isinstance(payload, dict), "invalid_payload", "bestiary.json must be an object")
    factions = payload.get("factions")
    _require(isinstance(factions, list) and factions, "invalid_factions", "bestiary.json needs factions")
    faction_ids = []
    for faction in factions:
        _require(isinstance(faction, dict) and isinstance(faction.get("id"), str),
                 "invalid_factions", "each faction needs an id")
        faction_ids.append(faction["id"])
    _require(len(faction_ids) == len(set(faction_ids)), "duplicate_faction", "faction ids must be unique")

    tiers = payload.get("threat_tiers")
    roles = payload.get("ai_roles")
    char_ids = payload.get("characteristic_ids")
    locations = payload.get("armour_locations")
    damage_types = payload.get("damage_types")
    range_bands = payload.get("range_bands")
    _require(isinstance(tiers, list) and tiers, "invalid_tiers", "threat_tiers must be a list")
    _require(isinstance(roles, list) and roles, "invalid_roles", "ai_roles must be a list")
    _require(char_ids == ["ws", "bs", "str", "tgh", "agil", "int", "per", "wp", "fel"],
             "invalid_characteristics", "characteristic_ids must list the nine d100 stats")
    _require(locations == ["head", "body", "left_arm", "right_arm", "left_leg", "right_leg"],
             "invalid_locations", "armour_locations must list all six hit locations")
    _require(isinstance(damage_types, list) and damage_types, "invalid_damage_types", "damage_types required")
    _require(isinstance(range_bands, list) and range_bands, "invalid_range_bands", "range_bands required")

    adversaries = payload.get("adversaries")
    _require(isinstance(adversaries, list) and adversaries, "invalid_adversaries", "adversaries must be a list")
    seen = set()
    faction_counts = {fid: 0 for fid in faction_ids}
    for entry in adversaries:
        _require(isinstance(entry, dict), "invalid_entry", "adversary entries must be objects")
        entry_id = entry.get("id")
        _require(isinstance(entry_id, str) and entry_id, "missing_id", "adversary id is required")
        _require(entry_id not in seen, "duplicate_id", f"duplicate adversary id {entry_id!r}")
        seen.add(entry_id)
        _require(isinstance(entry.get("name"), str) and entry["name"].strip(),
                 "missing_name", f"{entry_id}: name is required")
        faction = entry.get("faction")
        _require(faction in faction_ids, "invalid_faction", f"{entry_id}: unknown faction {faction!r}")
        faction_counts[faction] += 1
        _require(entry.get("threat_tier") in tiers, "invalid_tier",
                 f"{entry_id}: unknown threat_tier {entry.get('threat_tier')!r}")
        rating = _as_int(entry.get("threat_rating"), "invalid_threat", f"{entry_id}: threat_rating must be an integer")
        _require(rating > 0, "invalid_threat", f"{entry_id}: threat_rating must be positive")
        wounds = _as_int(entry.get("wounds"), "invalid_wounds", f"{entry_id}: wounds must be an integer")
        _require(wounds > 0, "invalid_wounds", f"{entry_id}: wounds must be positive")
        chars = entry.get("characteristics")
        _require(isinstance(chars, dict) and set(chars) == set(char_ids),
                 "invalid_characteristics", f"{entry_id}: characteristics must include all nine stats")
        for cid in char_ids:
            value = _as_int(chars.get(cid), "invalid_characteristics", f"{entry_id}: {cid} must be an integer")
            _require(value > 0, "invalid_characteristics", f"{entry_id}: {cid} must be positive")
        armour = entry.get("armour_by_location")
        _require(isinstance(armour, dict) and set(armour) == set(locations),
                 "invalid_armour", f"{entry_id}: armour_by_location must include all six locations")
        for loc in locations:
            ap = _as_int(armour.get(loc), "invalid_armour", f"{entry_id}: armour {loc} must be an integer")
            _require(ap >= 0, "invalid_armour", f"{entry_id}: armour {loc} must be >= 0")
        weapons = entry.get("weapons")
        _require(isinstance(weapons, list) and weapons, "invalid_weapons", f"{entry_id}: weapons must be a non-empty list")
        for weapon in weapons:
            _require(isinstance(weapon, dict), "invalid_weapons", f"{entry_id}: weapon must be an object")
            for key in ("name", "damage", "penetration", "damage_type", "range_band", "traits"):
                _require(key in weapon, "invalid_weapons", f"{entry_id}: weapon missing {key}")
            _require(isinstance(weapon["name"], str) and weapon["name"].strip(),
                     "invalid_weapons", f"{entry_id}: weapon name required")
            _require(_DAMAGE_RE.match(str(weapon["damage"])),
                     "invalid_weapons", f"{entry_id}: bad damage expression {weapon['damage']!r}")
            pen = _as_int(weapon["penetration"], "invalid_weapons", f"{entry_id}: penetration must be an integer")
            _require(pen >= 0, "invalid_weapons", f"{entry_id}: penetration must be >= 0")
            _require(weapon["damage_type"] in damage_types, "invalid_weapons",
                     f"{entry_id}: unknown damage_type {weapon['damage_type']!r}")
            _require(weapon["range_band"] in range_bands, "invalid_weapons",
                     f"{entry_id}: unknown range_band {weapon['range_band']!r}")
            _require(isinstance(weapon["traits"], list), "invalid_weapons", f"{entry_id}: weapon traits must be a list")
        fear = _as_int(entry.get("fear_rating"), "invalid_fear", f"{entry_id}: fear_rating must be an integer")
        _require(0 <= fear <= 4, "invalid_fear", f"{entry_id}: fear_rating must be 0-4")
        swarm = entry.get("swarm_magnitude")
        if swarm is not None:
            mag = _as_int(swarm, "invalid_swarm", f"{entry_id}: swarm_magnitude must be an integer or null")
            _require(mag > 0, "invalid_swarm", f"{entry_id}: swarm_magnitude must be positive")
        _require(isinstance(entry.get("traits"), list), "invalid_traits", f"{entry_id}: traits must be a list")
        _require(entry.get("ai_role") in roles, "invalid_role", f"{entry_id}: unknown ai_role {entry.get('ai_role')!r}")
        _require(isinstance(entry.get("loot_tags"), list), "invalid_loot", f"{entry_id}: loot_tags must be a list")
        _require(isinstance(entry.get("description"), str) and entry["description"].strip(),
                 "missing_description", f"{entry_id}: description is required")

    _require(len(adversaries) == 20, "invalid_count", f"expected 20 adversaries, found {len(adversaries)}")
    for fid, count in faction_counts.items():
        _require(count == 5, "invalid_faction_count", f"{fid} must have 5 adversaries, found {count}")

    budget = payload.get("encounter_budget")
    _require(isinstance(budget, dict), "invalid_budget", "encounter_budget is required")
    lcg = payload.get("lcg")
    _require(isinstance(lcg, dict), "invalid_lcg", "lcg constants are required")
    swarm_rules = payload.get("swarm")
    _require(isinstance(swarm_rules, dict), "invalid_swarm_rules", "swarm rules are required")
    ai = payload.get("ai_intent")
    _require(isinstance(ai, dict) and isinstance(ai.get("roles"), dict), "invalid_ai", "ai_intent.roles is required")
    return payload


def load_bestiary(path=None) -> dict:
    """Load and validate data/bestiary.json."""
    target = pathlib.Path(path) if path else default_data_dir() / "bestiary.json"
    with open(target, encoding="utf-8") as handle:
        payload = json.load(handle)
    return validate_bestiary(payload)


def _bestiary(bestiary):
    return bestiary if bestiary is not None else load_bestiary()


def get_adversary(adversary_id, bestiary=None) -> dict:
    payload = _bestiary(bestiary)
    for entry in payload["adversaries"]:
        if entry["id"] == adversary_id:
            return entry
    raise BestiaryError("unknown_adversary", f"unknown adversary: {adversary_id!r}")


def filter_adversaries(bestiary=None, faction=None, tier=None, ai_role=None, max_threat=None) -> list:
    payload = _bestiary(bestiary)
    results = []
    for entry in payload["adversaries"]:
        if faction is not None and entry["faction"] != faction:
            continue
        if tier is not None and entry["threat_tier"] != tier:
            continue
        if ai_role is not None and entry["ai_role"] != ai_role:
            continue
        if max_threat is not None and entry["threat_rating"] > max_threat:
            continue
        results.append(entry)
    return results


def calculate_encounter_budget(party_size, average_rank, difficulty, bestiary=None) -> int:
    payload = _bestiary(bestiary)
    rules = payload["encounter_budget"]
    party_size = _as_int(party_size, "invalid_party_size", "party_size must be an integer")
    average_rank = _as_int(average_rank, "invalid_rank", "average_rank must be an integer")
    _require(rules["min_party_size"] <= party_size <= rules["max_party_size"],
             "invalid_party_size", "party_size out of range")
    _require(rules["min_rank"] <= average_rank <= rules["max_rank"],
             "invalid_rank", "average_rank out of range")
    multipliers = rules["difficulty_multipliers_hundredths"]
    _require(difficulty in multipliers, "invalid_difficulty", f"unknown difficulty {difficulty!r}")
    base = party_size * (rules["base_per_member"] + rules["rank_step"] * average_rank)
    return (base * multipliers[difficulty]) // 100


def _difficulty_band(ratio_milli, rules) -> str:
    for band in rules["difficulty_bands"]:
        if ratio_milli <= band["max_ratio_milli"]:
            return band["id"]
    return rules["difficulty_bands"][-1]["id"]


def evaluate_encounter(bestiary, adversary_ids, party_size, average_rank) -> dict:
    payload = _bestiary(bestiary)
    _require(isinstance(adversary_ids, list), "invalid_roster", "adversary_ids must be a list")
    total = 0
    max_fear = 0
    has_swarm = False
    role_counts = {role: 0 for role in payload["ai_roles"]}
    for adversary_id in adversary_ids:
        entry = get_adversary(adversary_id, payload)
        total += entry["threat_rating"]
        max_fear = max(max_fear, entry["fear_rating"])
        has_swarm = has_swarm or entry.get("swarm_magnitude") is not None
        role_counts[entry["ai_role"]] = role_counts.get(entry["ai_role"], 0) + 1
    rules = payload["encounter_budget"]
    standard = calculate_encounter_budget(party_size, average_rank, rules["evaluation_difficulty"], payload)
    scale = rules["ratio_scale"]
    ratio_milli = 0 if standard <= 0 else (total * scale) // standard
    return {
        "total_threat": total,
        "budget_ratio": ratio_milli / scale,
        "budget_ratio_milli": ratio_milli,
        "difficulty_band": _difficulty_band(ratio_milli, rules),
        "max_fear_rating": max_fear,
        "role_counts": role_counts,
        "has_swarm": has_swarm,
        "standard_budget": standard,
    }


def fnv1a_32(text: str, bestiary=None) -> int:
    payload = _bestiary(bestiary)
    lcg = payload["lcg"]
    value = lcg["fnv_offset"] & lcg["modulus_mask"]
    prime = lcg["fnv_prime"]
    mask = lcg["modulus_mask"]
    for char in str(text):
        value ^= ord(char)
        value = (value * prime) & mask
    return value


def lcg_next(state: int, bestiary=None) -> int:
    payload = _bestiary(bestiary)
    lcg = payload["lcg"]
    mask = lcg["modulus_mask"]
    return (lcg["multiplier"] * (state & mask) + lcg["increment"]) & mask


def _encounter_seed(faction, budget, seed, payload) -> int:
    lcg = payload["lcg"]
    mask = lcg["modulus_mask"]
    mixed = (int(seed) & mask) ^ fnv1a_32(faction, payload)
    mixed ^= ((int(budget) & mask) * lcg["budget_mix"]) & mask
    return mixed & mask


def build_encounter(bestiary, faction, budget, seed) -> dict:
    payload = _bestiary(bestiary)
    faction_ids = {entry["id"] for entry in payload["factions"]}
    _require(faction in faction_ids, "invalid_faction", f"unknown faction {faction!r}")
    budget = _as_int(budget, "invalid_budget", "budget must be an integer")
    _require(budget >= 0, "invalid_budget", "budget must be >= 0")
    seed = _as_int(seed, "invalid_seed", "seed must be an integer")
    pool = sorted(filter_adversaries(payload, faction=faction), key=lambda entry: entry["id"])
    remaining = budget
    roster = []
    state = _encounter_seed(faction, budget, seed, payload)
    guard = 0
    while pool and remaining > 0 and guard < 64:
        eligible = [entry for entry in pool if entry["threat_rating"] <= remaining]
        if not eligible:
            break
        state = lcg_next(state, payload)
        pick = eligible[state % len(eligible)]
        roster.append(pick["id"])
        remaining -= pick["threat_rating"]
        guard += 1
    total = budget - remaining
    return {
        "faction": faction,
        "budget": budget,
        "seed": seed,
        "adversary_ids": roster,
        "total_threat": total,
        "remaining_budget": remaining,
    }


@dataclass
class AdversaryInstance:
    instance_id: str
    template_id: str
    name: str
    faction: str
    threat_tier: str
    threat_rating: int
    characteristics: dict
    max_wounds: int
    current_wounds: int
    armour_by_location: dict
    weapons: list
    fear_rating: int
    starting_magnitude: int | None
    current_magnitude: int | None
    fatigue: int = 0
    broken: bool = False
    ai_role: str = ""
    traits: list = field(default_factory=list)
    loot_tags: list = field(default_factory=list)

    def to_dict(self) -> dict:
        return {
            "instance_id": self.instance_id,
            "template_id": self.template_id,
            "name": self.name,
            "faction": self.faction,
            "threat_tier": self.threat_tier,
            "threat_rating": self.threat_rating,
            "characteristics": dict(self.characteristics),
            "max_wounds": self.max_wounds,
            "current_wounds": self.current_wounds,
            "armour_by_location": dict(self.armour_by_location),
            "weapons": [dict(weapon) for weapon in self.weapons],
            "fear_rating": self.fear_rating,
            "starting_magnitude": self.starting_magnitude,
            "current_magnitude": self.current_magnitude,
            "fatigue": self.fatigue,
            "broken": self.broken,
            "ai_role": self.ai_role,
            "traits": list(self.traits),
            "loot_tags": list(self.loot_tags),
        }


def spawn_adversary(template, instance_id) -> AdversaryInstance:
    _require(isinstance(template, dict) and template.get("id"), "invalid_template", "template is required")
    _require(isinstance(instance_id, str) and instance_id, "invalid_instance", "instance_id is required")
    magnitude = template.get("swarm_magnitude")
    return AdversaryInstance(
        instance_id=instance_id,
        template_id=template["id"],
        name=template["name"],
        faction=template["faction"],
        threat_tier=template["threat_tier"],
        threat_rating=template["threat_rating"],
        characteristics=dict(template["characteristics"]),
        max_wounds=int(template["wounds"]),
        current_wounds=int(template["wounds"]),
        armour_by_location=dict(template["armour_by_location"]),
        weapons=[dict(weapon) for weapon in template["weapons"]],
        fear_rating=int(template["fear_rating"]),
        starting_magnitude=None if magnitude is None else int(magnitude),
        current_magnitude=None if magnitude is None else int(magnitude),
        fatigue=0,
        broken=False,
        ai_role=template["ai_role"],
        traits=list(template.get("traits") or []),
        loot_tags=list(template.get("loot_tags") or []),
    )


def _swarm_size(magnitude, starting, rules) -> tuple[str, int, int]:
    if starting <= 0:
        return "dispersed", 0, 0
    percent = 0 if magnitude <= 0 else (magnitude * 100) // starting
    if magnitude <= 0:
        percent = 0
    for band in rules["size_tiers"]:
        if band["min_percent"] <= percent <= band["max_percent"]:
            return band["id"], band["bonus_damage"], percent
    return rules["size_tiers"][-1]["id"], rules["size_tiers"][-1]["bonus_damage"], percent


def apply_swarm_damage(instance, raw_damage, is_blast_or_flame=False, bestiary=None) -> dict:
    payload = _bestiary(bestiary)
    rules = payload["swarm"]
    _require(isinstance(instance, AdversaryInstance), "invalid_instance", "instance must be an AdversaryInstance")
    _require(instance.starting_magnitude is not None and instance.current_magnitude is not None,
             "not_swarm", "apply_swarm_damage requires a swarm instance")
    raw_damage = _as_int(raw_damage, "invalid_damage", "raw_damage must be an integer")
    _require(raw_damage >= 0, "invalid_damage", "raw_damage must be >= 0")
    loss = raw_damage
    if is_blast_or_flame and rules.get("blast_extra_half", True):
        loss = raw_damage + (raw_damage // 2)
        if raw_damage > 0 and loss == raw_damage:
            loss = raw_damage + 1
    before = instance.current_magnitude
    instance.current_magnitude = max(0, before - loss)
    size_tier, bonus, percent = _swarm_size(instance.current_magnitude, instance.starting_magnitude, rules)
    threshold = (instance.starting_magnitude * rules["broken_percent"]) // 100
    instance.broken = instance.current_magnitude <= threshold
    dispersed = instance.current_magnitude <= 0
    if dispersed:
        instance.broken = True
        instance.current_wounds = 0
    return {
        "magnitude": instance.current_magnitude,
        "magnitude_lost": before - instance.current_magnitude,
        "size_tier": size_tier,
        "bonus_damage": bonus,
        "health_percent": percent,
        "broken": instance.broken,
        "dispersed": dispersed,
    }


def _health_percent(instance: AdversaryInstance) -> int:
    if instance.starting_magnitude:
        current = 0 if instance.current_magnitude is None else instance.current_magnitude
        return (current * 100) // instance.starting_magnitude
    if instance.max_wounds <= 0:
        return 0
    return (max(0, instance.current_wounds) * 100) // instance.max_wounds


def choose_tactical_intent(instance, distance_band, allies_alive, bestiary=None) -> str:
    payload = _bestiary(bestiary)
    rules = payload["ai_intent"]
    _require(isinstance(instance, AdversaryInstance), "invalid_instance", "instance must be an AdversaryInstance")
    _require(distance_band in payload["distance_bands"], "invalid_distance", f"unknown distance_band {distance_band!r}")
    allies_alive = _as_int(allies_alive, "invalid_allies", "allies_alive must be an integer")
    _require(allies_alive >= 0, "invalid_allies", "allies_alive must be >= 0")
    if instance.current_wounds <= 0 or (instance.starting_magnitude is not None and (instance.current_magnitude or 0) <= 0):
        return rules["fallback_intent"]
    if instance.broken or _health_percent(instance) <= rules["low_health_percent"]:
        return rules["fallback_intent"]
    role_table = rules["roles"].get(instance.ai_role)
    _require(isinstance(role_table, dict), "invalid_role", f"unknown ai_role {instance.ai_role!r}")
    intent = role_table[distance_band]
    if instance.ai_role == "controller" and allies_alive <= 0:
        return rules["controller_no_allies"]
    return intent
