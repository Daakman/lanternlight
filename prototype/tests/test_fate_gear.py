"""Lantern-Sparks, Conditions, Fatigue, armour, and gear: data, engines, and parity fixtures."""
import json
import pathlib
import random
import unittest

from prototype.character import Character, character_from_dict, character_to_dict, generate_character
from prototype.conditions import (add_fatigue, apply_condition, get_condition_test_modifier,
                                  rest_fatigue, tick_conditions)
from prototype.data_loader import load_all
from prototype.equipment import (compute_encumbrance, compute_location_armour, equip_armour,
                                 unequip_armour, use_consumable_gear)
from prototype.fate import burn_fate_to_survive, refresh_fate, spend_fate

FIXTURE = json.loads((pathlib.Path(__file__).resolve().parents[2]
                      / "tests" / "fate_gear_parity_fixtures.json").read_text(encoding="utf-8"))


class QueueRng:
    def __init__(self, values):
        self.values = list(values)

    def randint(self, a, b):
        if not self.values:
            raise AssertionError("rng exhausted")
        v = self.values.pop(0)
        assert a <= v <= b, f"stub value {v} outside [{a}, {b}]"
        return v


def _character(overrides=None):
    spec = dict(FIXTURE["base_character"])
    overrides = overrides or {}
    chars = dict(spec["characteristics"])
    chars.update(overrides.get("characteristics", {}))
    character = Character(
        name=spec["name"], homeworld_id=spec["homeworld_id"], career_id=spec["career_id"],
        characteristics=chars, skills={},
        max_wounds=overrides.get("max_wounds", spec["max_wounds"]),
        wounds=overrides.get("wounds", spec["wounds"]),
        critical_damage=overrides.get("critical_damage", 0),
        fate_max=overrides.get("fate_max", spec["fate_max"]),
        fate_current=overrides.get("fate_current", spec["fate_current"]),
        fatigue=overrides.get("fatigue", 0),
        conditions=dict(overrides.get("conditions", {})),
        inventory=list(overrides.get("inventory", [])),
        equipped_armour=list(overrides.get("equipped_armour", [])),
        equipped_gear=list(overrides.get("equipped_gear", [])),
        crowns=overrides.get("crowns", 0),
    )
    return character


class TestFateGearData(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_all()

    def test_data_files_load_and_validate(self):
        self.assertEqual(self.data["fate"]["starting_fate_max"], 2)
        self.assertEqual(len(self.data["fate"]["uses"]), 5)
        self.assertEqual(len(self.data["conditions"]["conditions"]), 8)
        self.assertEqual(len(self.data["armour"]["armour"]), 12)
        self.assertEqual(len(self.data["gear"]["gear"]), 14)

    def test_generated_character_has_survival_defaults(self):
        character = generate_character(self.data, random.Random(2), "Hero", "foundry_world", "case_scribe")
        self.assertEqual(character.fate_max, 2)
        self.assertEqual(character.fate_current, 2)
        self.assertEqual(character.fatigue, 0)
        self.assertEqual(character.conditions, {})
        self.assertEqual(character.inventory, [])
        self.assertEqual(character.equipped_armour, [])
        self.assertEqual(character.fate_points, 3)

    def test_save_roundtrip_and_legacy_load(self):
        character = generate_character(self.data, random.Random(3), "Hero", "spire_city", "lanternate_watcher")
        character.fate_current = 1
        character.fatigue = 2
        character.conditions = {"bleeding": 0}
        character.inventory = ["hooded_lantern"]
        character.crowns = 15
        loaded = character_from_dict(self.data, character_to_dict(character))
        self.assertEqual(loaded.fate_current, 1)
        self.assertEqual(loaded.fatigue, 2)
        self.assertEqual(loaded.conditions, {"bleeding": 0})
        self.assertEqual(loaded.inventory, ["hooded_lantern"])
        self.assertEqual(loaded.crowns, 15)
        legacy = {
            "name": character.name, "homeworld_id": character.homeworld_id, "career_id": character.career_id,
            "characteristics": dict(character.characteristics), "skills": dict(character.skills),
            "talents": list(character.talents), "traits": list(character.traits), "gear": list(character.gear),
            "max_wounds": character.max_wounds, "wounds": character.wounds,
            "critical_damage": character.critical_damage, "max_critical_damage": character.max_critical_damage,
            "corruption": 4, "insanity": 2, "fate_points": character.fate_points, "xp": character.xp,
            "armour_rating": character.armour_rating, "psychic": character.psychic,
            "characteristic_advances": {}, "skill_advances": {},
        }
        restored = character_from_dict(self.data, legacy)
        self.assertEqual(restored.fate_max, 2)
        self.assertEqual(restored.fate_current, 2)
        self.assertEqual(restored.fatigue, 0)
        self.assertEqual(restored.conditions, {})
        self.assertEqual(restored.inventory, [])


class TestFateGearParity(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_all()

    def test_spend_fate_fixtures(self):
        for case in FIXTURE["spend_fate"]:
            character = _character(case)
            result = spend_fate(QueueRng(case.get("values", [])), character, case["use_id"], self.data)
            expected = case["expected"]
            self.assertEqual(result["ok"], expected["ok"], case["id"])
            self.assertEqual(character.fate_current, expected["fate_current"], case["id"])
            if "reason" in expected:
                self.assertEqual(result["reason"], expected["reason"], case["id"])
            if "wounds" in expected:
                self.assertEqual(character.wounds, expected["wounds"], case["id"])
            if "heal_roll" in expected:
                self.assertEqual(result["heal_roll"], expected["heal_roll"], case["id"])
            if "healed" in expected:
                self.assertEqual(result["healed"], expected["healed"], case["id"])
            if "fatigue" in expected:
                self.assertEqual(character.fatigue, expected["fatigue"], case["id"])
            if "conditions" in expected:
                self.assertEqual(character.conditions, expected["conditions"], case["id"])
            if "reroll" in expected:
                self.assertEqual(result["reroll"], expected["reroll"], case["id"])
            if "bonus_dos" in expected:
                self.assertEqual(result["bonus_dos"], expected["bonus_dos"], case["id"])
            if "auto_win_initiative" in expected:
                self.assertEqual(result["auto_win_initiative"], expected["auto_win_initiative"], case["id"])

    def test_burn_and_refresh_fixtures(self):
        for case in FIXTURE["burn_fate"]:
            character = _character(case)
            result = burn_fate_to_survive(character, self.data)
            expected = case["expected"]
            self.assertEqual(result["ok"], expected["ok"], case["id"])
            self.assertEqual(character.fate_max, expected["fate_max"], case["id"])
            self.assertEqual(character.wounds, expected["wounds"], case["id"])
            if "reason" in expected:
                self.assertEqual(result["reason"], expected["reason"], case["id"])
            if "fate_current" in expected:
                self.assertEqual(character.fate_current, expected["fate_current"], case["id"])
            if "critical_damage" in expected:
                self.assertEqual(character.critical_damage, expected["critical_damage"], case["id"])
            if "dead" in expected:
                self.assertEqual(character.dead, expected["dead"], case["id"])
            if "conditions" in expected:
                self.assertEqual(character.conditions, expected["conditions"], case["id"])
            if "survived" in expected:
                self.assertEqual(result["survived"], expected["survived"], case["id"])
        for case in FIXTURE["refresh_fate"]:
            character = _character(case)
            result = refresh_fate(character, self.data)
            self.assertEqual(result["fate_current"], case["expected"]["fate_current"], case["id"])
            self.assertEqual(character.fate_current, case["expected"]["fate_current"], case["id"])

    def test_fatigue_fixtures(self):
        for case in FIXTURE["fatigue"]:
            character = _character(case)
            if "add" in case:
                result = add_fatigue(character, case["add"], self.data)
            else:
                result = rest_fatigue(character, self.data, case.get("rest"))
            expected = case["expected"]
            self.assertEqual(result["fatigue"], expected["fatigue"], case["id"])
            self.assertEqual(result["unconscious"], expected["unconscious"], case["id"])
            self.assertEqual(result["test_modifier"], expected["test_modifier"], case["id"])
            if "threshold" in expected:
                self.assertEqual(result["threshold"], expected["threshold"], case["id"])
            if "conditions" in expected:
                self.assertEqual(character.conditions, expected["conditions"], case["id"])

    def test_condition_fixtures(self):
        for case in FIXTURE["conditions"]:
            character = _character(case)
            for entry in case.get("apply", []):
                apply_condition(character, entry["id"], self.data, entry.get("rounds"))
            last = None
            expired = []
            for tick in case.get("ticks", []):
                last = tick_conditions(QueueRng(tick.get("values", [])), character, self.data)
                expired.extend(last["expired"])
            expected = case["expected"]
            if "wounds" in expected:
                self.assertEqual(character.wounds, expected["wounds"], case["id"])
            if "damage" in expected:
                self.assertEqual(last["damage"], expected["damage"], case["id"])
            if "conditions" in expected:
                self.assertEqual(character.conditions, expected["conditions"], case["id"])
            if "expired" in expected:
                self.assertEqual(expired, expected["expired"], case["id"])
            if "test_modifier" in expected:
                self.assertEqual(get_condition_test_modifier(character, self.data), expected["test_modifier"], case["id"])

    def test_armour_fixtures(self):
        for case in FIXTURE["armour"]:
            character = _character(case)
            last = None
            for armour_id in case.get("equip", []):
                last = equip_armour(character, armour_id, self.data)
                self.assertTrue(last["ok"], case["id"])
            for armour_id in case.get("unequip", []):
                last = unequip_armour(character, armour_id, self.data)
                self.assertTrue(last["ok"], case["id"])
            if "equip_fail" in case:
                last = equip_armour(character, case["equip_fail"], self.data)
            expected = case["expected"]
            if "ok" in expected:
                self.assertEqual(last["ok"], expected["ok"], case["id"])
            if "reason" in expected:
                self.assertEqual(last["reason"], expected["reason"], case["id"])
            if "location" in expected:
                self.assertEqual(last["location"], expected["location"], case["id"])
            self.assertEqual(compute_location_armour(character, self.data), expected["location_armour"], case["id"])

    def test_encumbrance_and_consumable_fixtures(self):
        for case in FIXTURE["encumbrance"]:
            character = _character(case)
            result = compute_encumbrance(character, self.data)
            expected = case["expected"]
            self.assertEqual(result["total_weight_kg"], expected["total_weight_kg"], case["id"])
            self.assertEqual(result["carry_limit_kg"], expected["carry_limit_kg"], case["id"])
            self.assertEqual(result["overencumbered"], expected["overencumbered"], case["id"])
            self.assertEqual(result["agility_penalty"], expected["agility_penalty"], case["id"])
            self.assertEqual(result["movement_penalty"], expected["movement_penalty"], case["id"])
        for case in FIXTURE["consumables"]:
            character = _character(case)
            for gear_id in character.inventory:
                spec = next(item for item in self.data["gear"]["gear"] if item["id"] == gear_id)
                if spec.get("consumable"):
                    character.consumable_uses[gear_id] = spec.get("uses") or 1
            result = use_consumable_gear(QueueRng(case.get("values", [])), character, case["gear_id"], self.data)
            expected = case["expected"]
            self.assertEqual(result["ok"], expected["ok"], case["id"])
            self.assertEqual(result["uses"], expected["uses"], case["id"])
            if "healed" in expected:
                self.assertEqual(result["healed"], expected["healed"], case["id"])
            if "wounds" in expected:
                self.assertEqual(character.wounds, expected["wounds"], case["id"])
            if "fatigue" in expected:
                self.assertEqual(character.fatigue, expected["fatigue"], case["id"])
            if "conditions" in expected:
                self.assertEqual(character.conditions, expected["conditions"], case["id"])


if __name__ == "__main__":
    unittest.main()
