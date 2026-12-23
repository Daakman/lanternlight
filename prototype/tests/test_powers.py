"""Lanternlight powers, Hollow Ripples, Perils of the Fall, and parity fixtures."""
import json
import pathlib
import random
import unittest

from prototype.character import Character, character_from_dict, character_to_dict, generate_character
from prototype.data_loader import load_all
from prototype.powers import (can_learn_power, effective_channel_rating, focus_power,
                              learn_power, roll_hollow_ripples, roll_perils_of_the_fall)
from prototype.progression import award_xp, ensure_progression_state

FIXTURE = json.loads((pathlib.Path(__file__).resolve().parents[2]
                      / "tests" / "powers_parity_fixtures.json").read_text(encoding="utf-8"))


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
        max_wounds=spec["max_wounds"], wounds=overrides.get("wounds", spec["wounds"]),
        psychic=spec["psychic"],
        channel_rating=overrides.get("channel_rating", spec["channel_rating"]),
        known_powers=list(overrides.get("known_powers", spec["known_powers"])),
        sustained_powers=list(overrides.get("sustained_powers", spec["sustained_powers"])),
        corruption=overrides.get("corruption", spec["corruption"]),
        insanity=overrides.get("insanity", spec["insanity"]),
    )
    ensure_progression_state(character)
    xp_total = overrides.get("xp_total", spec["xp_total"])
    if xp_total:
        award_xp(character, xp_total)
    return character


class TestPowersData(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_all()

    def test_data_files_load_and_validate(self):
        self.assertIn("powers", self.data)
        self.assertIn("perils", self.data)
        self.assertEqual(len(self.data["powers"]["powers"]), 18)
        self.assertEqual(len(self.data["perils"]["hollow_ripples"]), 12)
        self.assertEqual(len(self.data["perils"]["perils_of_the_fall"]), 12)
        self.assertEqual(
            {d["id"] for d in self.data["powers"]["disciplines"]},
            {"luminance", "resonance", "mending", "veilcraft", "read_the_room"},
        )

    def test_generated_character_has_channeling_defaults(self):
        character = generate_character(self.data, random.Random(2), "Hero", "spire_city", "lanternate_watcher")
        self.assertEqual(character.channel_rating, 0)
        self.assertEqual(character.known_powers, [])
        self.assertEqual(character.sustained_powers, [])

    def test_save_roundtrip_and_legacy_load(self):
        character = generate_character(self.data, random.Random(3), "Hero", "spire_city", "wick_listener")
        character.channel_rating = 2
        character.known_powers = ["wick_spark"]
        character.sustained_powers = ["lantern_veil"]
        loaded = character_from_dict(self.data, character_to_dict(character))
        self.assertEqual(loaded.channel_rating, 2)
        self.assertEqual(loaded.known_powers, ["wick_spark"])
        self.assertEqual(loaded.sustained_powers, ["lantern_veil"])
        legacy = character_to_dict(character)
        for key in ("channel_rating", "known_powers", "sustained_powers"):
            legacy.pop(key)
        restored = character_from_dict(self.data, legacy)
        self.assertEqual(restored.channel_rating, 0)
        self.assertEqual(restored.known_powers, [])
        self.assertEqual(restored.sustained_powers, [])


class TestPowersParity(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_all()

    def test_learn_fixtures(self):
        for case in FIXTURE["learn"]:
            character = _character(case)
            check = can_learn_power(character, case["power_id"], self.data)
            expected = case["expected"]
            self.assertEqual(check["ok"], expected["ok"], case["id"])
            if "cost" in expected:
                self.assertEqual(check["cost"], expected["cost"], case["id"])
            if "reason_contains" in expected:
                self.assertIn(expected["reason_contains"], check["reason"], case["id"])
            if case["buy"]:
                result = learn_power(character, case["power_id"], self.data)
                self.assertTrue(result["ok"], case["id"])
                self.assertEqual(character.known_powers, expected["known_powers"], case["id"])
                self.assertEqual(character.xp_spent, expected["xp_spent"], case["id"])
                self.assertEqual(character.xp_available, expected["xp_available"], case["id"])
            else:
                result = learn_power(character, case["power_id"], self.data)
                self.assertFalse(result["ok"], case["id"])

    def test_effective_rating_fixtures(self):
        for case in FIXTURE["effective_rating"]:
            character = _character(case)
            rating = effective_channel_rating(
                character, case["mode"], self.data, push_bonus=case.get("push_bonus", 0))
            self.assertEqual(rating, case["expected"], case["id"])

    def test_focus_fixtures(self):
        for case in FIXTURE["focus"]:
            character = _character(case)
            result = focus_power(
                QueueRng(case["values"]), character, "wick_spark", self.data,
                mode=case.get("mode", "unfettered"), push_bonus=case.get("push_bonus", 0),
            )
            expected = case["expected"]
            self.assertEqual(result["ok"], expected["ok"], case["id"])
            if "reason_contains" in expected:
                self.assertIn(expected["reason_contains"], result["reason"], case["id"])
                continue
            self.assertEqual(result["success"], expected["success"], case["id"])
            self.assertEqual(result["test"]["roll"], expected["roll"], case["id"])
            if "target" in expected:
                self.assertEqual(result["test"]["target"], expected["target"], case["id"])
            if "degrees_of_success" in expected:
                self.assertEqual(result["degrees_of_success"], expected["degrees_of_success"], case["id"])
            if "effective_rating" in expected:
                self.assertEqual(result["effective_rating"], expected["effective_rating"], case["id"])
            if "damage" in expected:
                self.assertEqual(result["damage"], expected["damage"], case["id"])
            self.assertEqual(result["ripple_triggered"], expected["ripple_triggered"], case["id"])
            self.assertEqual(result["peril_triggered"], expected["peril_triggered"], case["id"])
            if expected.get("ripple_id"):
                self.assertEqual(result["ripple"]["id"], expected["ripple_id"], case["id"])
            if "ripple_roll" in expected:
                self.assertEqual(result["ripple"]["roll"], expected["ripple_roll"], case["id"])
            if "ripple_total" in expected:
                self.assertEqual(result["ripple"]["total"], expected["ripple_total"], case["id"])
            if expected.get("peril_id"):
                self.assertEqual(result["peril"]["id"], expected["peril_id"], case["id"])
            if "corruption_gained" in expected:
                self.assertEqual(result["corruption_gained"], expected["corruption_gained"], case["id"])
            if "corruption" in expected:
                self.assertEqual(character.corruption, expected["corruption"], case["id"])
            if "insanity_gained" in expected:
                self.assertEqual(result["insanity_gained"], expected["insanity_gained"], case["id"])
            if "insanity" in expected:
                self.assertEqual(character.insanity, expected["insanity"], case["id"])

    def test_table_fixtures(self):
        for case in FIXTURE["tables"]:
            rng = QueueRng(case["values"])
            if case["kind"] == "ripple":
                result = roll_hollow_ripples(rng, self.data, bonus=case.get("bonus", 0))
                self.assertEqual(result["escalate_to_perils"], case["expected"]["escalate_to_perils"], case["id"])
            else:
                result = roll_perils_of_the_fall(rng, self.data, bonus=case.get("bonus", 0))
            self.assertEqual(result["roll"], case["expected"]["roll"], case["id"])
            self.assertEqual(result["id"], case["expected"]["id"], case["id"])


if __name__ == "__main__":
    unittest.main()
