"""Hollow-Taint and Mental Fracture: data, engines, save/load, and parity fixtures."""
import json
import pathlib
import random
import unittest

from prototype.character import Character, character_from_dict, character_to_dict, generate_character
from prototype.corruption import (cleanse_blight, gain_corruption, get_corruption_stage,
                                  purify_corruption)
from prototype.data_loader import load_all
from prototype.insanity import gain_insanity, get_insanity_stage, resolve_fear_test
from prototype.progression import award_xp, gain_corruption as legacy_gain_corruption

FIXTURE = json.loads((pathlib.Path(__file__).resolve().parents[2]
                      / "tests" / "corruption_insanity_parity_fixtures.json").read_text(encoding="utf-8"))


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
        characteristics=chars, skills=dict(spec["skills"]),
        talents=list(overrides.get("talents", spec["talents"])),
        max_wounds=spec["max_wounds"], wounds=spec["wounds"],
        corruption=overrides.get("corruption", spec["corruption"]),
        insanity=overrides.get("insanity", spec["insanity"]),
        blights=list(overrides.get("blights", [])),
        disorders=[dict(entry) for entry in overrides.get("disorders", [])],
    )
    return character


class TestCorruptionInsanityData(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_all()

    def test_data_files_load_and_validate(self):
        self.assertIn("corruption", self.data)
        self.assertIn("insanity", self.data)
        self.assertEqual(self.data["corruption"]["thresholds"], [30, 60, 90])
        self.assertEqual(self.data["insanity"]["thresholds"], [10, 40, 60, 80])
        self.assertEqual(len(self.data["corruption"]["blights"]), 12)
        self.assertEqual(len(self.data["insanity"]["disorders"]), 12)

    def test_legacy_meter_helpers_still_work(self):
        character = generate_character(self.data, random.Random(1), "Hero", "spire_city", "lanternate_watcher")
        self.assertEqual(legacy_gain_corruption(character, 12), [10])
        self.assertEqual(character.corruption, 12)
        self.assertEqual(character.blights, [])

    def test_generated_character_has_affliction_defaults(self):
        character = generate_character(self.data, random.Random(2), "Hero", "foundry_world", "case_scribe")
        self.assertEqual(character.blights, [])
        self.assertEqual(character.disorders, [])
        self.assertFalse(character.lost_to_hollow)
        self.assertFalse(character.mind_shattered)

    def test_save_roundtrip_and_legacy_load(self):
        character = generate_character(self.data, random.Random(3), "Hero", "spire_city", "lanternate_watcher")
        character.corruption = 33
        character.blights = ["hollow_chill"]
        character.disorders = [{"id": "night_terrors", "severity": "severe"}]
        loaded = character_from_dict(self.data, character_to_dict(character))
        self.assertEqual(loaded.corruption, 33)
        self.assertEqual(loaded.blights, ["hollow_chill"])
        self.assertEqual(loaded.disorders, [{"id": "night_terrors", "severity": "severe"}])
        legacy = {
            "name": character.name, "homeworld_id": character.homeworld_id, "career_id": character.career_id,
            "characteristics": dict(character.characteristics), "skills": dict(character.skills),
            "talents": list(character.talents), "traits": list(character.traits), "gear": list(character.gear),
            "max_wounds": character.max_wounds, "wounds": character.wounds,
            "critical_damage": character.critical_damage, "max_critical_damage": character.max_critical_damage,
            "corruption": 4, "insanity": 2, "fate_points": character.fate_current, "xp": character.xp,
            "armour_rating": character.armour_rating, "psychic": character.psychic,
            "characteristic_advances": {}, "skill_advances": {},
        }
        restored = character_from_dict(self.data, legacy)
        self.assertEqual(restored.corruption, 4)
        self.assertEqual(restored.blights, [])
        self.assertFalse(restored.lost_to_hollow)


class TestCorruptionInsanityParity(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_all()

    def test_corruption_stages(self):
        for case in FIXTURE["corruption_stages"]:
            stage = get_corruption_stage(case["corruption"], self.data)
            self.assertEqual(stage["id"], case["id"], case)
            self.assertEqual(stage["label"], case["label"], case)

    def test_insanity_stages(self):
        for case in FIXTURE["insanity_stages"]:
            stage = get_insanity_stage(case["insanity"], self.data)
            self.assertEqual(stage["id"], case["id"], case)
            self.assertEqual(stage["label"], case["label"], case)

    def test_gain_corruption_fixtures(self):
        for case in FIXTURE["gain_corruption"]:
            character = _character(case)
            result = gain_corruption(QueueRng(case["values"]), character, case["points"], self.data)
            expected = case["expected"]
            self.assertEqual(result["new"], expected["new"], case["id"])
            self.assertEqual(result["thresholds_crossed"], expected["thresholds_crossed"], case["id"])
            self.assertEqual(character.blights, expected["blights"], case["id"])
            self.assertEqual(character.lost_to_hollow, expected.get("lost_to_hollow", False), case["id"])
            if "stage_id" in expected:
                self.assertEqual(result["stage"]["id"], expected["stage_id"], case["id"])
            if result["tests"]:
                test = result["tests"][0]
                if "test_roll" in expected:
                    self.assertEqual(test["roll"], expected["test_roll"], case["id"])
                if "test_target" in expected:
                    self.assertEqual(test["target"], expected["test_target"], case["id"])
                if "test_success" in expected:
                    self.assertEqual(test["success"], expected["test_success"], case["id"])
                if "blight_id" in expected:
                    self.assertEqual(test["blight_id"], expected["blight_id"], case["id"])
                    self.assertEqual(test["blight_roll"], expected["blight_roll"], case["id"])
                    self.assertEqual(test["blight_severity"], expected["blight_severity"], case["id"])

    def test_gain_insanity_fixtures(self):
        for case in FIXTURE["gain_insanity"]:
            character = _character(case)
            result = gain_insanity(QueueRng(case["values"]), character, case["points"], self.data)
            expected = case["expected"]
            self.assertEqual(result["new"], expected["new"], case["id"])
            self.assertEqual(result["thresholds_crossed"], expected["thresholds_crossed"], case["id"])
            self.assertEqual(character.disorders, expected["disorders"], case["id"])
            self.assertEqual(character.mind_shattered, expected.get("mind_shattered", False), case["id"])
            if "stage_id" in expected:
                self.assertEqual(result["stage"]["id"], expected["stage_id"], case["id"])
            if result["events"]:
                event = result["events"][0]
                if "trauma_id" in expected:
                    self.assertEqual(event["trauma"]["id"], expected["trauma_id"], case["id"])
                if "disorder_test_success" in expected:
                    self.assertEqual(event["disorder_test"]["success"], expected["disorder_test_success"], case["id"])
                if "disorder_id" in expected:
                    self.assertEqual(event["disorder"]["id"], expected["disorder_id"], case["id"])
                    self.assertEqual(event["disorder"]["severity"], expected["disorder_severity"], case["id"])
                if expected.get("disorder_escalated"):
                    self.assertTrue(event["disorder"]["escalated"], case["id"])

    def test_fear_fixtures(self):
        for case in FIXTURE["fear"]:
            character = _character(case)
            result = resolve_fear_test(QueueRng(case["values"]), character, case["fear_rating"], self.data)
            expected = case["expected"]
            self.assertEqual(result["target"], expected["target"], case["id"])
            self.assertEqual(result["roll"], expected["roll"], case["id"])
            self.assertEqual(result["success"], expected["success"], case["id"])
            if "rating_modifier" in expected:
                self.assertEqual(result["rating_modifier"], expected["rating_modifier"], case["id"])
            if "talent_bonus" in expected:
                self.assertEqual(result["talent_bonus"], expected["talent_bonus"], case["id"])
            if "degrees_of_failure" in expected:
                self.assertEqual(result["degrees_of_failure"], expected["degrees_of_failure"], case["id"])
            if expected.get("shock_id"):
                self.assertEqual(result["shock"]["id"], expected["shock_id"], case["id"])
                self.assertEqual(result["shock_roll"], expected["shock_roll"], case["id"])
                self.assertEqual(result["shock_total"], expected["shock_total"], case["id"])
                self.assertEqual(result["insanity_awarded"], expected["insanity_awarded"], case["id"])
                self.assertEqual(character.insanity, expected["insanity"], case["id"])
            elif "shock_id" in expected:
                self.assertIsNone(result["shock"], case["id"])
            if "jaded_reduction" in expected:
                self.assertEqual(result["jaded_reduction"], expected["jaded_reduction"], case["id"])


class TestPurification(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_all()

    def test_lanternate_rite_reduces_corruption_blights_persist(self):
        character = _character({"corruption": 33, "blights": ["hollow_chill"]})
        result = purify_corruption(QueueRng([1, 10]), character, self.data, method="lanternate_rite")
        self.assertTrue(result["ok"])
        self.assertEqual(character.corruption, 28)
        self.assertEqual(character.blights, ["hollow_chill"])

    def test_penance_spends_xp(self):
        character = _character({"corruption": 12})
        award_xp(character, 200, self.data)
        result = purify_corruption(QueueRng([]), character, self.data, method="penance_xp", points=2)
        self.assertTrue(result["ok"])
        self.assertEqual(character.corruption, 10)
        self.assertEqual(result["xp_spent"], 100)

    def test_cleanse_blight_on_success(self):
        character = _character({"blights": ["ashen_veins"]})
        award_xp(character, 200, self.data)
        result = cleanse_blight(QueueRng([1, 10]), character, "ashen_veins", self.data)
        self.assertTrue(result["ok"])
        self.assertEqual(character.blights, [])

    def test_lost_character_cannot_be_purified(self):
        character = _character({"corruption": 100})
        character.lost_to_hollow = True
        result = purify_corruption(QueueRng([1, 10]), character, self.data)
        self.assertFalse(result["ok"])
        self.assertEqual(character.corruption, 100)


if __name__ == "__main__":
    unittest.main()
