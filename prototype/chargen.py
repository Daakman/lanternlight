"""Character creation wizard: homeworlds, backgrounds, careers, omens.

Python is the reference implementation. C# CharGen.cs must match these
APIs and the fixtures in tests/chargen_parity_fixtures.json.

This module loads data/chargen.json on its own so it does not depend on
data_loader.py. Output MemberSnapshot records are compatible with
prototype.party and prototype.save_load.
"""
from __future__ import annotations

import json
import pathlib
from dataclasses import dataclass, field

from .party import MemberSnapshot
from .rng import fnv1a32 as _fnv1a32
from .rng import lcg_next as _lcg_next
from .rng import range_inclusive

CHARACTER_IDS = ("ws", "bs", "str", "tgh", "agil", "int", "per", "wp", "fel")
STAT_MODES = ("rolled", "point_buy")


class CharGenError(ValueError):
    """Structured character-creation failure."""

    def __init__(self, code: str, message: str):
        super().__init__(message)
        self.code = code
        self.message = message


@dataclass
class CharGenSummary:
    """Structured wizard result beside the playable MemberSnapshot."""

    name: str
    homeworld_id: str
    background_id: str
    career_id: str
    stat_mode: str
    talent_choice: str
    skill_choice: str
    wounds_roll: int
    sparks_roll: int
    omen_roll: int
    omen_id: str
    omen_name: str
    starting_seals: int
    starting_xp: int
    rank_1_title: str
    reroll_lowest: bool = False
    rerolled_characteristic: str | None = None
    base_rolls: dict = field(default_factory=dict)
    point_buy_allocations: dict = field(default_factory=dict)
    characteristics: dict = field(default_factory=dict)
    seed: int | None = None

    def to_dict(self) -> dict:
        return {
            "name": self.name,
            "homeworld_id": self.homeworld_id,
            "background_id": self.background_id,
            "career_id": self.career_id,
            "stat_mode": self.stat_mode,
            "talent_choice": self.talent_choice,
            "skill_choice": self.skill_choice,
            "wounds_roll": int(self.wounds_roll),
            "sparks_roll": int(self.sparks_roll),
            "omen_roll": int(self.omen_roll),
            "omen_id": self.omen_id,
            "omen_name": self.omen_name,
            "starting_seals": int(self.starting_seals),
            "starting_xp": int(self.starting_xp),
            "rank_1_title": self.rank_1_title,
            "reroll_lowest": bool(self.reroll_lowest),
            "rerolled_characteristic": self.rerolled_characteristic,
            "base_rolls": dict(self.base_rolls),
            "point_buy_allocations": dict(self.point_buy_allocations),
            "characteristics": dict(self.characteristics),
            "seed": self.seed,
        }


def default_data_dir() -> pathlib.Path:
    return pathlib.Path(__file__).resolve().parents[1] / "data"


def _require(condition, code, message):
    if not condition:
        raise CharGenError(code, message)


def _as_int(value, code, message):
    if isinstance(value, bool) or not isinstance(value, int):
        raise CharGenError(code, message)
    return value


def _as_str(value, code, message):
    _require(isinstance(value, str) and value.strip(), code, message)
    return value


def _as_str_list(value, code, message):
    _require(isinstance(value, list), code, message)
    out = []
    for item in value:
        _require(isinstance(item, str) and item.strip(), code, message)
        out.append(item)
    return out


def _skill_map(value, skill_ids, code, message):
    _require(isinstance(value, dict), code, message)
    out = {}
    for skill_id, bonus in value.items():
        _require(skill_id in skill_ids, "invalid_skill", f"unknown skill {skill_id!r}")
        amount = _as_int(bonus, code, message)
        _require(amount >= 0, "invalid_starting_value", f"{skill_id} bonus must be >= 0")
        out[skill_id] = amount
    return out


def _mod_map(value, char_ids, code, message, allowed=None):
    _require(isinstance(value, dict), code, message)
    out = {}
    for cid, amount in value.items():
        _require(cid in char_ids, "invalid_characteristic", f"unknown characteristic {cid!r}")
        delta = _as_int(amount, code, message)
        if allowed is not None:
            _require(delta in allowed, code, f"{cid} modifier must be one of {sorted(allowed)}")
        out[cid] = delta
    return out


def _by_id(entries, entry_id, kind):
    for entry in entries:
        if entry["id"] == entry_id:
            return entry
    raise CharGenError(f"unknown_{kind}", f"unknown {kind}: {entry_id!r}")


def _payload(data):
    return data if data is not None else load_chargen_data()


def validate_chargen_data(payload: dict) -> dict:
    """Raise CharGenError on the first schema problem."""
    _require(isinstance(payload, dict), "invalid_payload", "chargen.json must be an object")
    char_ids = payload.get("characteristic_ids")
    _require(char_ids == list(CHARACTER_IDS), "invalid_characteristics",
             "characteristic_ids must list the nine d100 stats")
    skill_ids = payload.get("skill_ids")
    talent_ids = payload.get("talent_ids")
    gear_ids = payload.get("gear_ids")
    _require(isinstance(skill_ids, list) and skill_ids, "invalid_skills", "skill_ids must be a list")
    _require(isinstance(talent_ids, list) and talent_ids, "invalid_talents", "talent_ids must be a list")
    _require(isinstance(gear_ids, list) and gear_ids, "invalid_gear", "gear_ids must be a list")
    _require(len(skill_ids) == len(set(skill_ids)), "duplicate_id", "skill ids must be unique")
    _require(len(talent_ids) == len(set(talent_ids)), "duplicate_id", "talent ids must be unique")
    _require(len(gear_ids) == len(set(gear_ids)), "duplicate_id", "gear ids must be unique")
    skill_set, talent_set, gear_set = set(skill_ids), set(talent_ids), set(gear_ids)

    lcg = payload.get("lcg")
    _require(isinstance(lcg, dict), "invalid_lcg", "lcg constants are required")
    for key in ("multiplier", "increment", "modulus_mask", "fnv_offset", "fnv_prime"):
        _as_int(lcg.get(key), "invalid_lcg", f"lcg.{key} must be an integer")

    rules = payload.get("rules")
    _require(isinstance(rules, dict), "invalid_rules", "rules object is required")
    for key in (
        "rolled_base", "rolled_dice_count", "rolled_die_sides", "point_buy_base",
        "point_buy_free_points", "point_buy_max_per_stat", "wounds_die_sides",
        "sparks_die_sides", "omen_die_sides", "skill_choice_bonus", "starting_xp",
        "starting_rank", "starting_influence", "characteristic_min", "characteristic_max",
        "wounds_min",
    ):
        value = _as_int(rules.get(key), "invalid_rules", f"rules.{key} must be an integer")
        _require(value >= 0, "invalid_starting_value", f"rules.{key} must be >= 0")

    homeworlds = payload.get("homeworlds")
    _require(isinstance(homeworlds, list) and len(homeworlds) == 6, "invalid_homeworlds",
             "chargen.json needs exactly 6 homeworlds")
    seen = set()
    for entry in homeworlds:
        _require(isinstance(entry, dict), "invalid_homeworlds", "homeworld entries must be objects")
        entry_id = _as_str(entry.get("id"), "missing_id", "homeworld id is required")
        _require(entry_id not in seen, "duplicate_id", f"duplicate homeworld id {entry_id!r}")
        seen.add(entry_id)
        _as_str(entry.get("name"), "missing_name", f"{entry_id}: name is required")
        _as_str(entry.get("description"), "missing_description", f"{entry_id}: description is required")
        mods = _mod_map(entry.get("characteristic_modifiers"), char_ids, "invalid_characteristic",
                        f"{entry_id}: characteristic_modifiers must be an object", allowed={-5, 5})
        _require(sorted(mods.values()) == [-5, 5], "invalid_characteristic",
                 f"{entry_id}: homeworld must grant exactly one +5 and one -5")
        for key in ("wounds_base", "sparks_base", "sparks_threshold"):
            value = _as_int(entry.get(key), "invalid_starting_value", f"{entry_id}: {key} must be an integer")
            _require(value >= 0, "invalid_starting_value", f"{entry_id}: {key} must be >= 0")
        _require(1 <= entry["sparks_threshold"] <= 10, "invalid_starting_value",
                 f"{entry_id}: sparks_threshold must be 1-10")
        _skill_map(entry.get("starting_skills"), skill_set, "invalid_skills",
                   f"{entry_id}: starting_skills must be an object")
        _as_str_list(entry.get("traits"), "invalid_traits", f"{entry_id}: traits must be a list")
        gear = _as_str_list(entry.get("starting_gear") or [], "invalid_gear",
                            f"{entry_id}: starting_gear must be a list")
        for item in gear:
            _require(item in gear_set, "invalid_gear", f"{entry_id}: unknown gear {item!r}")

    backgrounds = payload.get("backgrounds")
    _require(isinstance(backgrounds, list) and len(backgrounds) == 6, "invalid_backgrounds",
             "chargen.json needs exactly 6 backgrounds")
    seen = set()
    for entry in backgrounds:
        _require(isinstance(entry, dict), "invalid_backgrounds", "background entries must be objects")
        entry_id = _as_str(entry.get("id"), "missing_id", "background id is required")
        _require(entry_id not in seen, "duplicate_id", f"duplicate background id {entry_id!r}")
        seen.add(entry_id)
        _as_str(entry.get("name"), "missing_name", f"{entry_id}: name is required")
        _as_str(entry.get("description"), "missing_description", f"{entry_id}: description is required")
        _skill_map(entry.get("starting_skills"), skill_set, "invalid_skills",
                   f"{entry_id}: starting_skills must be an object")
        skill_options = _as_str_list(entry.get("skill_options"), "invalid_skills",
                                     f"{entry_id}: skill_options must be a list")
        _require(len(skill_options) >= 2, "invalid_skills", f"{entry_id}: skill_options needs at least two choices")
        for skill_id in skill_options:
            _require(skill_id in skill_set, "invalid_skill", f"{entry_id}: unknown skill option {skill_id!r}")
        talent_options = _as_str_list(entry.get("talent_options"), "invalid_talents",
                                      f"{entry_id}: talent_options must be a list")
        _require(len(talent_options) >= 2, "invalid_talents", f"{entry_id}: talent_options needs at least two choices")
        for talent_id in talent_options:
            _require(talent_id in talent_set, "invalid_talent", f"{entry_id}: unknown talent option {talent_id!r}")
        gear = _as_str_list(entry.get("starting_gear"), "invalid_gear", f"{entry_id}: starting_gear must be a list")
        for item in gear:
            _require(item in gear_set, "invalid_gear", f"{entry_id}: unknown gear {item!r}")
        seals = _as_int(entry.get("starting_seals"), "invalid_starting_value",
                        f"{entry_id}: starting_seals must be an integer")
        _require(seals >= 0, "invalid_starting_value", f"{entry_id}: starting_seals must be >= 0")

    careers = payload.get("careers")
    _require(isinstance(careers, list) and len(careers) == 6, "invalid_careers",
             "chargen.json needs exactly 6 careers")
    seen = set()
    for entry in careers:
        _require(isinstance(entry, dict), "invalid_careers", "career entries must be objects")
        entry_id = _as_str(entry.get("id"), "missing_id", "career id is required")
        _require(entry_id not in seen, "duplicate_id", f"duplicate career id {entry_id!r}")
        seen.add(entry_id)
        _as_str(entry.get("name"), "missing_name", f"{entry_id}: name is required")
        _as_str(entry.get("description"), "missing_description", f"{entry_id}: description is required")
        _require(isinstance(entry.get("psychic"), bool), "invalid_careers", f"{entry_id}: psychic must be a bool")
        rating = _as_int(entry.get("channel_rating"), "invalid_starting_value",
                         f"{entry_id}: channel_rating must be an integer")
        _require(rating >= 0, "invalid_starting_value", f"{entry_id}: channel_rating must be >= 0")
        aptitudes = _as_str_list(entry.get("aptitudes"), "invalid_characteristic",
                                 f"{entry_id}: aptitudes must be a list")
        _require(len(aptitudes) == 3, "invalid_characteristic", f"{entry_id}: aptitudes must list three stats")
        for cid in aptitudes:
            _require(cid in char_ids, "invalid_characteristic", f"{entry_id}: unknown aptitude {cid!r}")
        xp = _as_int(entry.get("starting_xp"), "invalid_starting_value", f"{entry_id}: starting_xp must be an integer")
        _require(xp >= 0, "invalid_starting_value", f"{entry_id}: starting_xp must be >= 0")
        _skill_map(entry.get("starting_skills"), skill_set, "invalid_skills",
                   f"{entry_id}: starting_skills must be an object")
        talents = _as_str_list(entry.get("starting_talents"), "invalid_talents",
                               f"{entry_id}: starting_talents must be a list")
        for talent_id in talents:
            _require(talent_id in talent_set, "invalid_talent", f"{entry_id}: unknown talent {talent_id!r}")
        _as_str(entry.get("rank_1_title"), "missing_name", f"{entry_id}: rank_1_title is required")
        gear = _as_str_list(entry.get("starting_gear") or [], "invalid_gear",
                            f"{entry_id}: starting_gear must be a list")
        for item in gear:
            _require(item in gear_set, "invalid_gear", f"{entry_id}: unknown gear {item!r}")

    omens = payload.get("omens")
    _require(isinstance(omens, list) and len(omens) == 10, "invalid_omens",
             "chargen.json needs exactly 10 omen bands")
    seen = set()
    covered = []
    for entry in omens:
        _require(isinstance(entry, dict), "invalid_omens", "omen entries must be objects")
        entry_id = _as_str(entry.get("id"), "missing_id", "omen id is required")
        _require(entry_id not in seen, "duplicate_id", f"duplicate omen id {entry_id!r}")
        seen.add(entry_id)
        _as_str(entry.get("name"), "missing_name", f"{entry_id}: name is required")
        _as_str(entry.get("description"), "missing_description", f"{entry_id}: description is required")
        low = _as_int(entry.get("min"), "invalid_omen_ranges", f"{entry_id}: min must be an integer")
        high = _as_int(entry.get("max"), "invalid_omen_ranges", f"{entry_id}: max must be an integer")
        _require(1 <= low <= high <= 100, "invalid_omen_ranges", f"{entry_id}: omen range must sit in 1-100")
        covered.append((low, high, entry_id))
        _mod_map(entry.get("characteristic_modifiers") or {}, char_ids, "invalid_characteristic",
                 f"{entry_id}: characteristic_modifiers must be an object")
        for key in ("wounds_delta", "sparks_delta", "corruption", "insanity"):
            _as_int(entry.get(key, 0), "invalid_starting_value", f"{entry_id}: {key} must be an integer")
        _require(entry.get("corruption", 0) >= 0 and entry.get("insanity", 0) >= 0,
                 "invalid_starting_value", f"{entry_id}: corruption and insanity must be >= 0")
        _as_str_list(entry.get("traits") or [], "invalid_traits", f"{entry_id}: traits must be a list")
    covered.sort()
    _require(covered[0][0] == 1 and covered[-1][1] == 100, "invalid_omen_ranges",
             "omen bands must cover 1-100")
    cursor = 1
    for low, high, entry_id in covered:
        _require(low == cursor, "invalid_omen_ranges", f"{entry_id}: omen bands must be contiguous")
        cursor = high + 1
    _require(cursor == 101, "invalid_omen_ranges", "omen bands must cover 1-100")
    return payload


def load_chargen_data(path=None) -> dict:
    """Load and validate data/chargen.json."""
    target = pathlib.Path(path) if path else default_data_dir() / "chargen.json"
    with open(target, encoding="utf-8") as handle:
        payload = json.load(handle)
    return validate_chargen_data(payload)


def fnv1a_32(text: str, data=None) -> int:
    _payload(data)
    return _fnv1a32(text)


def lcg_next(state: int, data=None) -> int:
    _payload(data)
    return _lcg_next(state)


def _seed_state(seed, name, data) -> int:
    mask = data["lcg"]["modulus_mask"]
    mixed = (int(seed) & mask) ^ fnv1a_32(name, data)
    return mixed & mask


def _d10(state, data):
    state = lcg_next(state, data)
    return state, range_inclusive(state, 1, data["rules"]["rolled_die_sides"])


def _die(state, sides, data):
    state = lcg_next(state, data)
    return state, range_inclusive(state, 1, sides)


def _clamp_char(value, rules) -> int:
    return max(rules["characteristic_min"], min(rules["characteristic_max"], int(value)))


def _apply_homeworld(chars, homeworld, rules) -> dict:
    out = dict(chars)
    for cid, delta in homeworld.get("characteristic_modifiers", {}).items():
        out[cid] = _clamp_char(out[cid] + delta, rules)
    return out


def _sorted_ids(entries):
    return sorted(entries, key=lambda entry: entry["id"])


def lookup_omen(omen_roll, data=None) -> dict:
    payload = _payload(data)
    roll = _as_int(omen_roll, "invalid_roll", "omen_roll must be an integer")
    _require(1 <= roll <= 100, "invalid_roll", "omen_roll must be 1-100")
    for entry in payload["omens"]:
        if entry["min"] <= roll <= entry["max"]:
            return entry
    raise CharGenError("invalid_omen_ranges", f"no omen band covers {roll}")


def roll_characteristics(data, homeworld_id, *, seed=None, dice=None, reroll_lowest=False,
                         reroll_dice=None) -> dict:
    """Roll 20+2d10 per characteristic, optionally reroll the lowest base total."""
    payload = _payload(data)
    rules = payload["rules"]
    homeworld = _by_id(payload["homeworlds"], homeworld_id, "homeworld")
    char_ids = list(payload["characteristic_ids"])
    needed = rules["rolled_dice_count"] * len(char_ids)
    faces = []
    if dice is not None:
        _require(isinstance(dice, (list, tuple)), "invalid_dice", "dice must be a list of d10 faces")
        _require(len(dice) == needed, "invalid_dice", f"rolled stats need {needed} d10 faces")
        for face in dice:
            value = _as_int(face, "invalid_dice", "each die face must be an integer")
            _require(1 <= value <= rules["rolled_die_sides"], "invalid_dice", "d10 faces must be 1-10")
            faces.append(value)
    else:
        _require(seed is not None, "invalid_seed", "roll_characteristics needs seed or dice")
        seed = _as_int(seed, "invalid_seed", "seed must be an integer")
        state = int(seed) & payload["lcg"]["modulus_mask"]
        for _ in range(needed):
            state, face = _d10(state, payload)
            faces.append(face)

    base_rolls = {}
    cursor = 0
    for cid in char_ids:
        total = 0
        for _ in range(rules["rolled_dice_count"]):
            total += faces[cursor]
            cursor += 1
        base_rolls[cid] = total

    rerolled = None
    reroll_total = None
    used_reroll_dice = []
    if reroll_lowest:
        lowest = min(base_rolls[cid] for cid in char_ids)
        rerolled = next(cid for cid in char_ids if base_rolls[cid] == lowest)
        if reroll_dice is not None:
            _require(isinstance(reroll_dice, (list, tuple)) and len(reroll_dice) == rules["rolled_dice_count"],
                     "invalid_dice", "reroll_dice must be two d10 faces")
            for face in reroll_dice:
                value = _as_int(face, "invalid_dice", "each die face must be an integer")
                _require(1 <= value <= rules["rolled_die_sides"], "invalid_dice", "d10 faces must be 1-10")
                used_reroll_dice.append(value)
        elif dice is None and seed is not None:
            state = int(seed) & payload["lcg"]["modulus_mask"]
            for _ in range(needed):
                state, _face = _d10(state, payload)
            for _ in range(rules["rolled_dice_count"]):
                state, face = _d10(state, payload)
                used_reroll_dice.append(face)
        else:
            raise CharGenError("invalid_dice", "reroll_lowest needs reroll_dice or a seed")
        reroll_total = sum(used_reroll_dice)
        base_rolls[rerolled] = reroll_total

    characteristics = {
        cid: _clamp_char(rules["rolled_base"] + base_rolls[cid], rules) for cid in char_ids
    }
    characteristics = _apply_homeworld(characteristics, homeworld, rules)
    return {
        "homeworld_id": homeworld_id,
        "dice": faces,
        "reroll_dice": used_reroll_dice,
        "base_rolls": base_rolls,
        "reroll_lowest": bool(reroll_lowest),
        "rerolled_characteristic": rerolled,
        "reroll_total": reroll_total,
        "characteristics": characteristics,
    }


def allocate_point_buy(data, allocations, homeworld_id=None) -> dict:
    """Spend 60 free points on a base of 25, then apply optional homeworld modifiers."""
    payload = _payload(data)
    rules = payload["rules"]
    char_ids = list(payload["characteristic_ids"])
    _require(isinstance(allocations, dict), "invalid_allocation", "allocations must be an object")
    extra = set(allocations) - set(char_ids)
    _require(not extra, "invalid_characteristic", f"unknown characteristic keys: {sorted(extra)}")
    missing = [cid for cid in char_ids if cid not in allocations]
    _require(not missing, "invalid_allocation", f"missing characteristic keys: {missing}")
    spent = 0
    cleaned = {}
    for cid in char_ids:
        points = _as_int(allocations[cid], "invalid_allocation", f"{cid} points must be an integer")
        _require(points >= 0, "invalid_allocation", f"{cid} points must be >= 0")
        _require(points <= rules["point_buy_max_per_stat"], "invalid_allocation",
                 f"{cid} points must be <= {rules['point_buy_max_per_stat']}")
        cleaned[cid] = points
        spent += points
    _require(spent == rules["point_buy_free_points"], "invalid_points",
             f"point-buy must spend exactly {rules['point_buy_free_points']} points")
    characteristics = {
        cid: _clamp_char(rules["point_buy_base"] + cleaned[cid], rules) for cid in char_ids
    }
    if homeworld_id is not None:
        homeworld = _by_id(payload["homeworlds"], homeworld_id, "homeworld")
        characteristics = _apply_homeworld(characteristics, homeworld, rules)
    return {
        "homeworld_id": homeworld_id,
        "allocations": cleaned,
        "points_spent": spent,
        "characteristics": characteristics,
    }


def _merge_skills(*maps) -> dict:
    skills = {}
    for mapping in maps:
        for skill_id, bonus in (mapping or {}).items():
            skills[skill_id] = skills.get(skill_id, 0) + int(bonus)
    return skills


def _unique(items) -> list:
    seen = []
    for item in items:
        if item not in seen:
            seen.append(item)
    return seen


def build_character(data, name, homeworld_id, background_id, career_id, stat_mode, *,
                    allocations=None, dice=None, seed=None, reroll_lowest=False,
                    reroll_dice=None, talent_choice=None, skill_choice=None,
                    wounds_roll=None, sparks_roll=None, omen_roll=None, loadout_id=None) -> dict:
    """Validate wizard selections and emit a MemberSnapshot plus CharGenSummary."""
    payload = _payload(data)
    rules = payload["rules"]
    name = _as_str(name, "invalid_name", "name is required")
    homeworld = _by_id(payload["homeworlds"], homeworld_id, "homeworld")
    background = _by_id(payload["backgrounds"], background_id, "background")
    career = _by_id(payload["careers"], career_id, "career")
    _require(stat_mode in STAT_MODES, "invalid_stat_mode", "stat_mode must be rolled or point_buy")
    talent_choice = _as_str(talent_choice, "invalid_talent_choice", "talent_choice is required")
    skill_choice = _as_str(skill_choice, "invalid_skill_choice", "skill_choice is required")
    _require(talent_choice in background["talent_options"], "invalid_talent_choice",
             f"talent_choice must be one of {background['talent_options']}")
    _require(skill_choice in background["skill_options"], "invalid_skill_choice",
             f"skill_choice must be one of {background['skill_options']}")
    wounds_roll = _as_int(wounds_roll, "invalid_roll", "wounds_roll must be an integer")
    sparks_roll = _as_int(sparks_roll, "invalid_roll", "sparks_roll must be an integer")
    omen_roll = _as_int(omen_roll, "invalid_roll", "omen_roll must be an integer")
    _require(1 <= wounds_roll <= rules["wounds_die_sides"], "invalid_roll", "wounds_roll must be 1-5")
    _require(1 <= sparks_roll <= rules["sparks_die_sides"], "invalid_roll", "sparks_roll must be 1-10")
    _require(1 <= omen_roll <= rules["omen_die_sides"], "invalid_roll", "omen_roll must be 1-100")

    rolled = None
    bought = None
    if stat_mode == "rolled":
        rolled = roll_characteristics(
            payload, homeworld_id, seed=seed, dice=dice,
            reroll_lowest=reroll_lowest, reroll_dice=reroll_dice,
        )
        characteristics = dict(rolled["characteristics"])
    else:
        _require(allocations is not None, "invalid_allocation", "point_buy needs allocations")
        bought = allocate_point_buy(payload, allocations, homeworld_id=homeworld_id)
        characteristics = dict(bought["characteristics"])

    omen = lookup_omen(omen_roll, payload)
    for cid, delta in (omen.get("characteristic_modifiers") or {}).items():
        characteristics[cid] = _clamp_char(characteristics[cid] + delta, rules)

    skills = _merge_skills(
        homeworld.get("starting_skills"),
        background.get("starting_skills"),
        career.get("starting_skills"),
        {skill_choice: rules["skill_choice_bonus"]},
    )
    talents = _unique(list(career.get("starting_talents") or []) + [talent_choice])
    traits = _unique(
        list(homeworld.get("traits") or [])
        + [background["name"]]
        + list(omen.get("traits") or [])
    )
    gear = _unique(
        list(homeworld.get("starting_gear") or [])
        + list(background.get("starting_gear") or [])
        + list(career.get("starting_gear") or [])
    )
    issue = payload.get("field_issue") or {}
    if loadout_id:
        loadouts = {entry["id"]: entry for entry in payload.get("starting_loadouts") or []}
        _require(loadout_id in loadouts, "invalid_loadout", f"unknown starting loadout {loadout_id!r}")
        issue = loadouts[loadout_id]
    for item in list(issue.get("weapons") or []) + list(issue.get("armour") or []) + list(issue.get("gear") or []):
        if item not in gear:
            gear.append(item)
    equipped_weapon = str(issue.get("equipped_weapon") or "")
    equipped_armour = list(issue.get("equipped_armour") or issue.get("armour") or [])
    armour_body = int(issue.get("armour_body") or rules.get("starting_armour_body") or 0)
    consumable_uses = {}
    if "field_apothecary_kit" in gear:
        consumable_uses["field_apothecary_kit"] = 3
    if "field_dressing" in gear:
        consumable_uses["field_dressing"] = 1

    wounds = homeworld["wounds_base"] + wounds_roll + int(omen.get("wounds_delta") or 0)
    wounds = max(rules["wounds_min"], wounds)
    sparks = homeworld["sparks_base"] + (1 if sparks_roll >= homeworld["sparks_threshold"] else 0)
    sparks += int(omen.get("sparks_delta") or 0)
    sparks = max(0, sparks)

    snapshot = MemberSnapshot(
        name=name,
        homeworld_id=homeworld_id,
        career_id=career_id,
        characteristics=characteristics,
        skills=skills,
        talents=talents,
        traits=traits,
        gear=gear,
        max_wounds=wounds,
        wounds=wounds,
        corruption=int(omen.get("corruption") or 0),
        insanity=int(omen.get("insanity") or 0),
        xp=int(career["starting_xp"]),
        psychic=bool(career.get("psychic")),
        xp_total=int(career["starting_xp"]),
        xp_spent=0,
        career_rank=int(rules["starting_rank"]),
        career_rank_title=career["rank_1_title"],
        channel_rating=int(career.get("channel_rating") or 0),
        fate_max=sparks,
        fate_current=sparks,
        inventory=list(gear),
        equipped_gear=list(gear),
        equipped_armour=list(equipped_armour),
        equipped_weapon=equipped_weapon,
        consumable_uses=consumable_uses,
        armour_rating=armour_body,
        armour_by_location={"body": armour_body} if armour_body else {},
        influence=int(rules["starting_influence"]),
    )
    summary = CharGenSummary(
        name=name,
        homeworld_id=homeworld_id,
        background_id=background_id,
        career_id=career_id,
        stat_mode=stat_mode,
        talent_choice=talent_choice,
        skill_choice=skill_choice,
        wounds_roll=wounds_roll,
        sparks_roll=sparks_roll,
        omen_roll=omen_roll,
        omen_id=omen["id"],
        omen_name=omen["name"],
        starting_seals=int(background["starting_seals"]),
        starting_xp=int(career["starting_xp"]),
        rank_1_title=career["rank_1_title"],
        reroll_lowest=bool(reroll_lowest) if stat_mode == "rolled" else False,
        rerolled_characteristic=(rolled or {}).get("rerolled_characteristic"),
        base_rolls=dict((rolled or {}).get("base_rolls") or {}),
        point_buy_allocations=dict((bought or {}).get("allocations") or {}),
        characteristics=dict(characteristics),
        seed=seed,
    )
    return {"member": snapshot.to_dict(), "summary": summary.to_dict()}


def generate_random_acolyte(data, name, seed) -> dict:
    """Deterministic end-to-end character creation from a single seed."""
    payload = _payload(data)
    name = _as_str(name, "invalid_name", "name is required")
    seed = _as_int(seed, "invalid_seed", "seed must be an integer")
    rules = payload["rules"]
    state = _seed_state(seed, name, payload)

    homeworlds = _sorted_ids(payload["homeworlds"])
    backgrounds = _sorted_ids(payload["backgrounds"])
    careers = _sorted_ids(payload["careers"])
    state = lcg_next(state, payload)
    homeworld = homeworlds[range_inclusive(state, 0, len(homeworlds) - 1)]
    state = lcg_next(state, payload)
    background = backgrounds[range_inclusive(state, 0, len(backgrounds) - 1)]
    state = lcg_next(state, payload)
    career = careers[range_inclusive(state, 0, len(careers) - 1)]

    dice = []
    for _ in range(rules["rolled_dice_count"] * len(payload["characteristic_ids"])):
        state, face = _d10(state, payload)
        dice.append(face)

    talent_options = list(background["talent_options"])
    skill_options = list(background["skill_options"])
    state = lcg_next(state, payload)
    talent_choice = talent_options[range_inclusive(state, 0, len(talent_options) - 1)]
    state = lcg_next(state, payload)
    skill_choice = skill_options[range_inclusive(state, 0, len(skill_options) - 1)]
    state, wounds_roll = _die(state, rules["wounds_die_sides"], payload)
    state, sparks_roll = _die(state, rules["sparks_die_sides"], payload)
    state, omen_roll = _die(state, rules["omen_die_sides"], payload)

    result = build_character(
        payload, name, homeworld["id"], background["id"], career["id"], "rolled",
        dice=dice, talent_choice=talent_choice, skill_choice=skill_choice,
        wounds_roll=wounds_roll, sparks_roll=sparks_roll, omen_roll=omen_roll,
    )
    result["summary"]["seed"] = seed
    result["summary"]["dice"] = dice
    return result


class OmenPackageDraft:
    """Wizard lock for Wounds, Lantern-Sparks, and omen.

    Each of those three values is rolled once. A second roll is rejected
    until the draft is reset for a fresh character.
    Characteristic rolls keep their own optional single-reroll rule.
    """

    def __init__(self):
        self.wounds_roll = None
        self.sparks_roll = None
        self.omen_roll = None
        self.locked = False

    def reset(self):
        self.wounds_roll = None
        self.sparks_roll = None
        self.omen_roll = None
        self.locked = False

    def roll(self, data=None, *, seed=None, wounds_roll=None, sparks_roll=None, omen_roll=None):
        if self.locked:
            raise CharGenError("omen_locked", "Wounds, Lantern-Sparks, and omen can each be rolled only once.")
        payload = data if data is not None else load_chargen_data()
        rules = payload["rules"]
        if wounds_roll is None or sparks_roll is None or omen_roll is None:
            if seed is None:
                raise CharGenError("invalid_roll", "omen package needs a seed or explicit rolls")
            state = int(seed) & 0xFFFFFFFF
            if wounds_roll is None:
                state, wounds_roll = _die(state, rules["wounds_die_sides"], payload)
            if sparks_roll is None:
                state, sparks_roll = _die(state, rules["sparks_die_sides"], payload)
            if omen_roll is None:
                state, omen_roll = _die(state, rules["omen_die_sides"], payload)
        wounds_roll = _as_int(wounds_roll, "invalid_roll", "wounds_roll must be an integer")
        sparks_roll = _as_int(sparks_roll, "invalid_roll", "sparks_roll must be an integer")
        omen_roll = _as_int(omen_roll, "invalid_roll", "omen_roll must be an integer")
        _require(1 <= wounds_roll <= rules["wounds_die_sides"], "invalid_roll", "wounds_roll must be 1-5")
        _require(1 <= sparks_roll <= rules["sparks_die_sides"], "invalid_roll", "sparks_roll must be 1-10")
        _require(1 <= omen_roll <= rules["omen_die_sides"], "invalid_roll", "omen_roll must be 1-100")
        self.wounds_roll = wounds_roll
        self.sparks_roll = sparks_roll
        self.omen_roll = omen_roll
        self.locked = True
        return {
            "wounds_roll": wounds_roll,
            "sparks_roll": sparks_roll,
            "omen_roll": omen_roll,
        }
